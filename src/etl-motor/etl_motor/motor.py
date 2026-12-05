"""Motor de cargas origen -> destino guiado por control.etl_configuracion.

Flujo de un proceso (clave_proceso):
  1. Advisory lock del proceso (evita dos corridas simultáneas sin crear objetos).
  2. etl_ejecucion EN_PROCESO.
  3. Configuraciones activas agrupadas por orden_ejecucion; las del mismo orden
     corren en paralelo (max_paralelo) y un grupo espera al anterior.
  4. Por configuración: carga (EXTRACCION / SQL_TRANSFORM) con reintentos, luego
     sus procedimientos (etl_configuracion_procedure) y, al final, el checkpoint.
  5. etl_ejecucion OK / ERROR y notificación en cola (etl_notificacion) si aplica.
"""
from __future__ import annotations

import datetime as dt
import decimal
import logging
import re
import time
import traceback
import uuid
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass, field
from itertools import groupby
from typing import Any

from . import dialectos, estructura
from .diagnostico import Contexto, Diagnostico, ErrorDiagnosticado, diagnosticar
from .bloqueos import MonitorBloqueos
from .configuracion import Configuracion, programacion_de
from .control import Conexion, Control
from .errores import ErrorConfiguracion, ErrorMotor, ProcesoEnEjecucion

log = logging.getLogger("etl_motor.motor")

TIPOS_DELTA = {"DELTA", "INCREMENTAL"}
_DML = re.compile(r"^\s*(INSERT|UPDATE|DELETE|MERGE|CALL|EXEC|EXECUTE|BEGIN|DO|TRUNCATE|CREATE|DROP|ALTER)\b", re.I)
_PLACEHOLDER = re.compile(r"(?<![:\w]):(LAST_DELTA|ID_EJECUCION|ID_CORRIDA|ID_CONFIGURACION|FECHA_EJECUCION)\b", re.I)


@dataclass
class ResultadoPaso:
    id_configuracion: int
    clave_entidad: str
    estado: str = "PENDIENTE"
    leidos: int = 0
    insertados: int = 0
    afectadas: int | None = None
    intentos: int = 0
    nuevo_delta: str | None = None
    mensaje: str = ""
    advertencias: list[str] = field(default_factory=list)
    diagnostico: dict | None = None


@dataclass
class Resultado:
    clave_proceso: str
    id_ejecucion: int | None = None
    id_corrida: str | None = None
    estado: str = "PENDIENTE"
    pasos: list[ResultadoPaso] = field(default_factory=list)
    mensaje: str = ""

    def como_dict(self) -> dict:
        return {"clave_proceso": self.clave_proceso, "id_ejecucion": self.id_ejecucion, "id_corrida": self.id_corrida,
                "estado": self.estado, "mensaje": self.mensaje,
                "pasos": [p.__dict__ for p in self.pasos]}


def formatear_delta(v: Any) -> str:
    if isinstance(v, dt.datetime):
        return v.isoformat(sep=" ", timespec="microseconds" if v.microsecond else "seconds")
    if isinstance(v, dt.date):
        return v.isoformat()
    if isinstance(v, decimal.Decimal):
        return format(v, "f")
    return str(v)


def sustituir(sql: str, valores: dict[str, Any]) -> str:
    """Reemplaza :LAST_DELTA, :ID_EJECUCION, ... por literales SQL. Respeta casts ::tipo de PostgreSQL."""
    def rep(m):
        clave = m.group(1).upper()
        v = valores.get(clave)
        if v is None:
            raise ErrorConfiguracion(f"La consulta usa :{clave} pero no hay valor disponible.", codigo="CFG_MARCADOR")
        return str(v) if isinstance(v, int) else dialectos.literal(v)
    return _PLACEHOLDER.sub(rep, sql)


def columnas_a_cargar(columnas: list[str], num_columnas_resta: int | None, paso: ResultadoPaso | None = None) -> list[str]:
    """num_columnas_resta = N: las N últimas columnas de la consulta de origen no pasan al destino."""
    n = int(num_columnas_resta or 0)
    if n < 0:
        raise ErrorConfiguracion(f"num_columnas_resta = {n} no puede ser negativo.", codigo="CFG_COLUMNAS_RESTA")
    if n == 0:
        return list(columnas)
    if n >= len(columnas):
        raise ErrorConfiguracion(f"num_columnas_resta = {n} deja sin columnas una consulta de {len(columnas)} columnas.",
                                 codigo="CFG_COLUMNAS_RESTA")
    if paso is not None:
        paso.advertencias.append(f"se omiten las {n} columnas finales del origen: {', '.join(columnas[-n:])}")
    return list(columnas[:-n])


class Motor:
    def __init__(self, cfg: Configuracion, control: Control | None = None):
        self.cfg = cfg
        self.m = cfg.motor
        self.control = control or Control(cfg.control)

    def close(self):
        self.control.close()

    # ================================================================== proceso completo
    def ejecutar_proceso(self, clave_proceso: str, entidades: list[str] | None = None,
                         reanudar: int | None = None, observaciones: str | None = None) -> Resultado:
        res = Resultado(clave_proceso)
        proceso = self.control.proceso(clave_proceso)
        if not proceso["activo"]:
            raise ErrorConfiguracion(f"El proceso {clave_proceso} está inactivo.", codigo="PRC_INACTIVO")
        if not self.control.intentar_bloqueo_proceso(clave_proceso):
            raise ProcesoEnEjecucion(f"El proceso {clave_proceso} ya se está ejecutando en otra sesión.")
        try:
            if self.m.cerrar_huerfanas:
                n = self.control.cerrar_huerfanas(proceso["id_proceso"], self.m.usuario_ejecucion)
                if n:
                    log.warning("Se cerraron %s ejecuciones huérfanas de %s", n, clave_proceso)
            configs = self.control.configuraciones(proceso["id_proceso"], entidades)
            if entidades:
                faltan = set(entidades) - {c["clave_entidad"] for c in configs}
                if faltan:
                    raise ErrorConfiguracion(f"Entidades inexistentes o inactivas en {clave_proceso}: {sorted(faltan)}")
            omitidas: set[int] = set()
            if reanudar:
                previa = self.control.ejecucion(reanudar)
                if previa["id_proceso"] != proceso["id_proceso"]:
                    raise ErrorConfiguracion(f"La ejecución {reanudar} no pertenece a {clave_proceso}.")
                omitidas = self.control.configuraciones_completadas(reanudar)
                observaciones = (observaciones + " | " if observaciones else "") + \
                    f"Reanuda la ejecución {reanudar} (corrida {previa['id_corrida']}); omite {len(omitidas)} pasos ya OK"
            if not configs:
                raise ErrorConfiguracion(f"El proceso {clave_proceso} no tiene configuraciones activas.", codigo="PRC_SIN_CONFIG")

            res.id_ejecucion, corrida = self.control.iniciar_ejecucion(proceso["id_proceso"], self.m.usuario_ejecucion, observaciones)
            res.id_corrida = str(corrida)
            log.info("Inicia %s ejecución=%s corrida=%s pasos=%s", clave_proceso, res.id_ejecucion, corrida, len(configs))
            try:
                hubo_error = False
                for orden, grupo in groupby(configs, key=lambda c: c["orden_ejecucion"]):
                    grupo = [c for c in grupo if c["id_configuracion"] not in omitidas]
                    if not grupo:
                        continue
                    if hubo_error and not self.m.continuar_en_error:
                        for c in grupo:
                            res.pasos.append(ResultadoPaso(c["id_configuracion"], c["clave_entidad"], "NO_EJECUTADO",
                                                           mensaje="Omitido porque un paso anterior falló"))
                        continue
                    with ThreadPoolExecutor(max_workers=max(1, min(self.m.max_paralelo, len(grupo)))) as pool:
                        pasos = list(pool.map(lambda c: self.ejecutar_paso(c, res.id_ejecucion, corrida), grupo))
                    res.pasos.extend(pasos)
                    hubo_error = hubo_error or any(p.estado != "OK" for p in pasos)
                res.estado = "ERROR" if hubo_error else "OK"
                no_ejec = sum(p.estado == "NO_EJECUTADO" for p in res.pasos)
                res.mensaje = (f"{sum(p.estado == 'OK' for p in res.pasos)} pasos OK, "
                               f"{sum(p.estado == 'ERROR' for p in res.pasos)} con error, {no_ejec} no ejecutados")
            except BaseException as e:  # incluye KeyboardInterrupt / SIGTERM del orquestador
                res.estado, res.mensaje = "ERROR", f"Ejecución interrumpida: {e!r}"
                raise
            finally:
                self.control.finalizar_ejecucion(res.id_ejecucion, res.estado, res.mensaje)
                self._notificar(proceso, res)
                log.info("Termina %s ejecución=%s estado=%s (%s)", clave_proceso, res.id_ejecucion, res.estado, res.mensaje)
            return res
        finally:
            self.control.liberar_bloqueo_proceso(clave_proceso)

    # ================================================================== API granular (Airflow u otro orquestador externo)
    def iniciar_corrida(self, clave_proceso: str, observaciones: str | None = None) -> dict:
        """Crea la etl_ejecucion. Con un orquestador externo la exclusión mutua la da el orquestador (max_active_runs=1)."""
        p = self.control.proceso(clave_proceso)
        if not p["activo"]:
            raise ErrorConfiguracion(f"El proceso {clave_proceso} está inactivo.", codigo="PRC_INACTIVO")
        id_e, corrida = self.control.iniciar_ejecucion(p["id_proceso"], self.m.usuario_ejecucion, observaciones)
        return {"id_ejecucion": id_e, "id_corrida": str(corrida), "clave_proceso": clave_proceso}

    def ejecutar_configuracion(self, id_ejecucion: int, id_corrida: str, id_configuracion: int) -> ResultadoPaso:
        """Ejecuta un paso y lanza excepción si falla, para que el orquestador externo aplique sus reintentos."""
        paso = self.ejecutar_paso(self.control.configuracion(id_configuracion), id_ejecucion, id_corrida)
        if paso.estado != "OK":
            e = ErrorMotor(f"{paso.clave_entidad}: {paso.mensaje}")
            e.reintentable = bool((paso.diagnostico or {}).get("reintentable"))
            e.diagnostico_dict = paso.diagnostico
            raise e
        return paso

    def finalizar_corrida(self, id_ejecucion: int, esperadas: list[int]) -> Resultado:
        """Cierra la etl_ejecucion: OK solo si cada configuración esperada tiene su último detalle en OK."""
        e = self.control.ejecucion(id_ejecucion)
        p = self.control._uno("SELECT * FROM control.etl_proceso WHERE id_proceso = %s", (e["id_proceso"],))
        ultimo: dict[int, str] = {}
        for d in self.control.resumen_ejecucion(id_ejecucion):
            ultimo[d["id_configuracion"]] = d["estado"]
        faltan = [i for i in esperadas if i not in ultimo]
        malos = [i for i, est in ultimo.items() if est != "OK"]
        res = Resultado(p["clave_proceso"], id_ejecucion, str(e["id_corrida"]), "ERROR" if faltan or malos else "OK",
                        mensaje=f"{len(esperadas) - len(faltan) - len(malos)} pasos OK, {len(malos)} con error, {len(faltan)} no ejecutados")
        self.control.finalizar_ejecucion(id_ejecucion, res.estado, res.mensaje)
        self._notificar(p, res)
        return res

    # ================================================================== un paso (configuración)
    def ejecutar_paso(self, cfg_row: dict, id_ejecucion: int, corrida: uuid.UUID | str) -> ResultadoPaso:
        paso = ResultadoPaso(cfg_row["id_configuracion"], cfg_row["clave_entidad"])
        ctx = {"ID_EJECUCION": id_ejecucion, "ID_CORRIDA": str(corrida), "ID_CONFIGURACION": cfg_row["id_configuracion"],
               "FECHA_EJECUCION": dt.datetime.now().strftime("%Y-%m-%d %H:%M:%S")}
        dx = Contexto(clave_entidad=cfg_row["clave_entidad"], clave_proceso=self.control.clave_proceso(cfg_row["id_proceso"]),
                      id_ejecucion=id_ejecucion)
        try:
            # Fase 1: carga, con reintentos sobre errores transitorios (red, timeout, bloqueos).
            self._con_reintentos(paso, dx, lambda intento: self._fase_carga(cfg_row, id_ejecucion, str(corrida), ctx, paso, intento, dx))
            # Fase 2: procedimientos asociados (hooks), cada uno con sus reintentos.
            if cfg_row["ejecuta_procedure"]:
                procs = self.control.procedimientos(cfg_row["id_configuracion"])
                if not procs:
                    paso.advertencias.append("ejecuta_procedure = true pero no hay procedimientos activos")
                for p in procs:
                    self._con_reintentos(paso, dx, lambda intento, p=p: self._fase_procedimiento(cfg_row, p, id_ejecucion, ctx, intento, dx),
                                         contar=False)
            # Fase 3: checkpoint solo cuando todo el paso terminó bien (si un hook falla, al reanudar se recarga el mismo delta).
            if paso.nuevo_delta is not None:
                self.control.guardar_checkpoint(cfg_row["id_configuracion"], id_ejecucion, paso.nuevo_delta)
            paso.estado = "OK"
        except Exception as e:
            diag = _diag(e, dx)
            paso.estado = "ERROR"
            paso.mensaje = diag.causa[:2000]
            paso.diagnostico = diag.como_dict()
            log.error("Paso %s falló: %s", cfg_row["clave_entidad"], diag.texto())
        return paso

    def _con_reintentos(self, paso: ResultadoPaso, dx: Contexto, fn, contar: bool = True):
        intento = 0
        while True:
            intento += 1
            if contar:
                paso.intentos += 1
            try:
                return fn(intento)
            except Exception as e:
                diag = _diag(e, dx)
                if intento > self.m.reintentos_tarea or not diag.reintentable:
                    raise
                dx.reintentos_hechos = intento
                espera = self.m.espera_reintento_seg * (self.m.factor_espera ** (intento - 1))
                log.warning("%s: %s Reintento %s/%s en %.0fs", paso.clave_entidad, diag.causa, intento, self.m.reintentos_tarea, espera)
                time.sleep(espera)

    # ------------------------------------------------------------------ fase carga
    def _fase_carga(self, c: dict, id_ejecucion: int, corrida: str, ctx: dict, paso: ResultadoPaso, intento: int, dx: Contexto):
        dx.etapa, dx.lote, dx.filas_previas, dx.columnas_destino = "PREPARACION", [], 0, None
        tipo_detalle = "SQL_TRANSFORM" if c["tipo_tarea"] == "SQL_TRANSFORM" else "EXTRACCION"
        id_det = self.control.iniciar_detalle(id_ejecucion, c["id_configuracion"], tipo_detalle,
                                              f"Intento {intento}" if intento > 1 else None)
        try:
            origen = self._conexion_valida(c["id_conexion_origen"], paso)
            destino = self._conexion_valida(c["id_conexion_destino"], paso)
            dx.conexion_origen, dx.servidor_origen = origen.clave_conexion, _servidor(origen)
            dx.conexion_destino, dx.servidor_destino = destino.clave_conexion, _servidor(destino)
            dx.usuario_destino = dialectos.propiedad(destino.propiedades, "user", False) or ""
            if c["tipo_tarea"] == "SQL_TRANSFORM" and c["query_origen"] and _DML.match(c["query_origen"]):
                m = self._transform_dml(c, destino, ctx, dx)
            elif c["tipo_tarea"] == "SQL_TRANSFORM" and origen.id_conexion == destino.id_conexion:
                m = self._transform_en_bd(c, destino, ctx, paso, dx)
            else:
                m = self._mover(c, origen, destino, ctx, corrida, paso, dx)
            mensaje = "; ".join([m.pop("mensaje", "Carga completada")] + paso.advertencias)
            self.control.finalizar_detalle(id_det, "OK", mensaje=mensaje[:4000], **m)
            paso.leidos, paso.insertados, paso.afectadas = m.get("leidos", 0), m.get("insertados", 0), m.get("afectadas")
        except Exception as e:
            self._registrar_fallo(id_det, _diag(e, dx))
            raise

    def _registrar_fallo(self, id_det: int, diag: Diagnostico):
        """etl_ejecucion_detalle.mensaje = causa; etl_error = etapa/categoría, causa, y en el detalle qué hacer + SQL + traza."""
        self.control.finalizar_detalle(id_det, "ERROR", error=1, codigo_error=diag.codigo, mensaje=diag.causa[:4000])
        self.control.registrar_error(id_det, f"{diag.etapa}/{diag.categoria}"[:30], diag.codigo, diag.causa[:4000],
                                     (diag.texto() + "\n\nTraza:\n" + traceback.format_exc()[-6000:])[:16000])

    def _conexion_valida(self, id_conexion: int, paso: ResultadoPaso) -> Conexion:
        cx = self.control.conexion(id_conexion)
        if not cx.activo:
            raise ErrorConfiguracion(f"La conexión {cx.clave_conexion} está inactiva.", codigo="CNX_INACTIVA")
        if cx.duplicadas:
            aviso = f"{cx.clave_conexion} tiene propiedades duplicadas ({', '.join(sorted(set(cx.duplicadas)))}); se usó la última"
            if aviso not in paso.advertencias:
                paso.advertencias.append(aviso)
        return cx

    def _abrir(self, cx: Conexion, rol: str, dx: Contexto | None = None):
        if dx is not None:
            dx.etapa = "CONEXION_ORIGEN" if rol == "origen" else "CONEXION_DESTINO"
        d = dialectos.para_tipo(cx.tipo_conexion, cx.clave_conexion)
        conn = d.conectar(cx.propiedades, cx.clave_conexion, f"etl-motor:{rol}")
        if rol == "destino":
            d.preparar_sesion(conn, self.m.lock_timeout_seg, self.m.statement_timeout_seg)
        return d, conn

    # ------------------------------------------------------------------ consultas
    def _select_origen(self, c: dict, d: dialectos.Dialecto, ctx: dict, paso: ResultadoPaso) -> tuple[str, bool]:
        """Devuelve (sql, es_delta)."""
        es_delta = c["tipo_carga"] in TIPOS_DELTA
        checkpoint = self.control.ultimo_checkpoint(c["id_configuracion"]) if es_delta or (
            c["query_origen"] and ":LAST_DELTA" in c["query_origen"].upper()) else None
        valor = checkpoint or self.m.deltas_iniciales.get(c["clave_entidad"]) or self.m.delta_inicial
        ctx = {**ctx, "LAST_DELTA": valor}
        if c["query_origen"] and c["query_origen"].strip():
            sql = c["query_origen"].strip().rstrip(";")
            tiene_marcador = ":LAST_DELTA" in sql.upper()
            sql = sustituir(sql, ctx)
            if es_delta and not tiene_marcador and c["expresion_delta"] and checkpoint:
                sql = f"SELECT * FROM {d.subconsulta(sql)} WHERE {c['expresion_delta']} > {dialectos.literal(checkpoint)}"
        else:
            if not c["objeto_origen"]:
                raise ErrorConfiguracion("La configuración no tiene query_origen ni objeto_origen.", codigo="CFG_SIN_ORIGEN")
            sql = f"SELECT * FROM {d.tabla(c['esquema_origen'], c['objeto_origen'])}"
            if es_delta and c["expresion_delta"] and checkpoint:
                sql += f" WHERE {c['expresion_delta']} > {dialectos.literal(checkpoint)}"
        if es_delta and not c["expresion_delta"] and ":LAST_DELTA" not in (c["query_origen"] or "").upper():
            paso.advertencias.append(f"tipo_carga {c['tipo_carga']} sin expresion_delta: se cargó completo")
        if es_delta and not checkpoint:
            paso.advertencias.append(f"sin checkpoint previo: delta inicial {valor}")
        return sql, es_delta

    # ------------------------------------------------------------------ mover datos entre conexiones
    def _mover(self, c: dict, origen: Conexion, destino: Conexion, ctx: dict, corrida: str, paso: ResultadoPaso,
               dx: Contexto) -> dict:
        do, conn_o = self._abrir(origen, "origen", dx)
        try:
            dd, conn_d = self._abrir(destino, "destino", dx)
        except Exception:
            conn_o.close()
            raise
        lote = int(c["batch_size"] or 50000)
        dx.etapa = "PREPARACION"
        sql, es_delta = self._select_origen(c, do, ctx, paso)
        tabla = dd.tabla(c["esquema_destino"], c["objeto_destino"])
        dx.destino, dx.tabla_destino = dd, tabla
        dx.tabla_origen = do.tabla(c["esquema_origen"], c["objeto_origen"]) if c["objeto_origen"] else "query_origen"
        leidos = insertados = 0
        max_delta = None
        log.info("%s: %s -> %s (%s, lote %s)", c["clave_entidad"], origen.clave_conexion, destino.clave_conexion, c["tipo_carga"], lote)
        log.debug("%s SQL origen: %s", c["clave_entidad"], sql)
        monitor_ctx = (MonitorBloqueos(lambda: dd.conectar(destino.propiedades, destino.clave_conexion, "etl-motor:monitor"),
                                       dd.pid(conn_d), self.control, corrida, tabla, self.m.intervalo_monitor_bloqueos_seg)
                       if isinstance(dd, dialectos.PostgreSQL) else _Nulo())
        try:
            with monitor_ctx as monitor:
                dx.etapa = "LECTURA_ORIGEN"
                cur = do.cursor_lectura(conn_o, lote)
                cur.execute(sql)
                todas = [col[0] for col in cur.description]
                # El delta se busca en TODAS las columnas: la columna del delta puede ser una de las que se restan.
                idx_delta = self._indice_delta(c["expresion_delta"], todas) if es_delta else None
                columnas = columnas_a_cargar(todas, c.get("num_columnas_resta"), paso)
                descripcion = list(cur.description)
                primer = cur.fetchmany(lote)
                cols_origen = estructura.tipos_origen(do, descripcion, primer)[:len(columnas)]

                monitor.operacion = "ESTRUCTURA"
                indices, cols_escribir = self._asegurar_estructura(dd, conn_d, c, tabla, cols_origen, paso, dx)

                if c["pre_truncate"]:
                    dx.etapa, monitor.operacion = "LIMPIEZA_DESTINO", "TRUNCATE"
                    dd.truncar(conn_d, tabla)
                elif c["tipo_carga"] in ("FULL", "COMPLETA"):
                    paso.advertencias.append("carga FULL sin pre_truncate: el destino puede duplicar filas")

                monitor.operacion = "INSERT"
                dx.columnas_escritas = cols_escribir
                filas = primer
                while filas:
                    leidos += len(filas)
                    if idx_delta is not None:
                        vals = [f[idx_delta] for f in filas if f[idx_delta] is not None]
                        if vals:
                            m = max(vals)
                            max_delta = m if max_delta is None or m > max_delta else max_delta
                    dx.etapa, dx.filas_previas = "ESCRITURA_DESTINO", insertados
                    dx.lote = [[f[i] for i in indices] for f in filas]
                    insertados += dd.insertar_lote(conn_d, tabla, cols_escribir, dx.lote)
                    if self.m.commit_por_lote:
                        conn_d.commit()
                    log.info("%s: %s filas cargadas", c["clave_entidad"], insertados)
                    dx.etapa = "LECTURA_ORIGEN"
                    filas = cur.fetchmany(lote)
                cur.close()
                dx.etapa = "ESCRITURA_DESTINO"
                conn_d.commit()
                dx.lote = []
            if es_delta and c["expresion_delta"] and idx_delta is None and leidos:
                dx.etapa = "LECTURA_ORIGEN"
                max_delta = self._max_en_origen(do, conn_o, sql, c["expresion_delta"])
            if es_delta and max_delta is not None:
                paso.nuevo_delta = formatear_delta(max_delta)
            extra = f"; bloqueos detectados: {monitor.detectados}" if getattr(monitor, "detectados", 0) else ""
            return dict(leidos=leidos, insertados=insertados, afectadas=insertados, omitidos=leidos - insertados,
                        mensaje=f"{leidos} leídos, {insertados} insertados en {tabla}"
                                + (f"; nuevo delta {paso.nuevo_delta}" if paso.nuevo_delta else "") + extra)
        except Exception:
            _rollback(conn_d)
            raise
        finally:
            _cerrar(conn_o)
            _cerrar(conn_d)

    # ------------------------------------------------------------------ estructura del destino
    def _asegurar_estructura(self, dd: dialectos.Dialecto, conn, c: dict, tabla: str, cols_origen: list,
                             paso: ResultadoPaso, dx: Contexto, crear_como: str | None = None) -> tuple[list[int], list[str]]:
        """Crea el destino si no existe; si existe, compara campos y agrega (o sugiere) los faltantes.
        Devuelve (índices de columnas del origen a escribir, nombres en el destino)."""
        dx.etapa, dx.columnas_origen = "ESTRUCTURA", cols_origen
        dest = dd.columnas_detalle(conn, c["esquema_destino"], c["objeto_destino"])
        dx.columnas_destino = dest
        if dest is None:
            ddl = estructura.sql_crear(dd, tabla, cols_origen)
            if not (c["auto_crear_destino"] or self.m.crear_destino_si_no_existe):
                raise ErrorDiagnosticado(Diagnostico(
                    "OBJETO_NO_EXISTE", f"La tabla destino {tabla} no existe en {dx.conexion_destino} y auto_crear_destino = false.",
                    "Créala con el SQL sugerido, activa auto_crear_destino en la configuración o crear_destino_si_no_existe en motor.yaml.",
                    [ddl], etapa="ESTRUCTURA", codigo="DESTINO_NO_EXISTE"))
            if crear_como:
                ddl = dd.crear_tabla_como(conn, tabla, crear_como)
            else:
                with conn.cursor() as cur:
                    cur.execute(ddl)
            conn.commit()
            paso.advertencias.append(f"tabla destino creada: {ddl}")
            log.info("%s: %s", c["clave_entidad"], ddl)
            dest = dd.columnas_detalle(conn, c["esquema_destino"], c["objeto_destino"]) or []
            dx.columnas_destino = dest
        else:
            comp = estructura.comparar(dd, cols_origen, dest)
            if comp.faltantes:
                sqls = estructura.sql_agregar(dd, tabla, comp.faltantes)
                lista = ", ".join(f"{x.nombre} ({estructura.tipo_sql(dd, x.tipo)})" for x in comp.faltantes)
                if self.m.columnas_faltantes == "agregar":
                    try:
                        with conn.cursor() as cur:
                            for q in sqls:
                                cur.execute(q)
                        conn.commit()
                    except Exception as e:
                        _rollback(conn)
                        base = _diag(e, dx)
                        if base.reintentable:
                            raise
                        raise ErrorDiagnosticado(Diagnostico(
                            "ESTRUCTURA" if base.categoria not in ("PERMISOS",) else "PERMISOS",
                            f"El destino {tabla} no tiene los campos {lista} que trae el origen, y no se pudieron agregar: {base.causa}",
                            "Ejecuta el SQL sugerido con un usuario que tenga permiso de ALTER, o pide los permisos indicados.",
                            sqls + base.sql_sugerido, etapa="ESTRUCTURA", codigo=base.codigo,
                            error_original=base.error_original)) from e
                    paso.advertencias.append(f"campos agregados al destino: {lista}")
                    log.warning("%s: %s", c["clave_entidad"], "; ".join(sqls))
                    dest = dd.columnas_detalle(conn, c["esquema_destino"], c["objeto_destino"]) or dest
                    dx.columnas_destino = dest
                elif self.m.columnas_faltantes == "sugerir":
                    raise ErrorDiagnosticado(Diagnostico(
                        "ESTRUCTURA", f"La estructura de {tabla} es distinta a la del origen: le faltan {len(comp.faltantes)} campo(s): {lista}.",
                        "Ejecuta el SQL sugerido en el destino y vuelve a lanzar la carga (o usa columnas_faltantes: agregar en motor.yaml).",
                        sqls, etapa="ESTRUCTURA", codigo="ESTRUCTURA_DISTINTA"))
                else:
                    paso.advertencias.append(f"campos del origen que no existen en el destino y no se cargan: {lista}. "
                                             f"SQL para agregarlos: {'; '.join(sqls)}")
            for o, d in comp.tipos_distintos:
                paso.advertencias.append(
                    f"tipo distinto en {o.nombre}: origen {o.tipo.describir()}, destino {d.tipo_sql}. Para alinearlo: "
                    f"{estructura.sql_cambiar_tipo(dd, tabla, d.nombre, estructura.tipo_sql(dd, o.tipo))}")
            for d in comp.obligatorias_sin_origen:
                paso.advertencias.append(f"{d.nombre} es NOT NULL en el destino y no viene del origen")
        mapa = {dd.normalizar(x.nombre).lower(): x.nombre for x in dest}
        indices = [i for i, col in enumerate(cols_origen) if dd.normalizar(col.nombre).lower() in mapa]
        if not indices:
            raise ErrorDiagnosticado(Diagnostico(
                "ESTRUCTURA", f"Ninguna columna del origen coincide por nombre con {tabla}.",
                "Revisa que esquema_destino/objeto_destino apunten a la tabla correcta o usa alias en query_origen.",
                etapa="ESTRUCTURA", codigo="COLUMNAS_SIN_COINCIDENCIA"))
        return indices, [mapa[dd.normalizar(cols_origen[i].nombre).lower()] for i in indices]

    @staticmethod
    def _indice_delta(expresion: str | None, columnas: list[str]) -> int | None:
        if not expresion:
            return None
        nombre = expresion.strip().split(".")[-1].strip('"[]`').lower()
        for i, col in enumerate(columnas):
            if col.lower() == nombre:
                return i
        return None

    @staticmethod
    def _max_en_origen(d: dialectos.Dialecto, conn, sql: str, expresion: str):
        _rollback(conn)
        with conn.cursor() as cur:
            cur.execute(f"SELECT MAX({expresion}) FROM {d.subconsulta(sql)}")
            return cur.fetchone()[0]

    # ------------------------------------------------------------------ SQL_TRANSFORM
    def _transform_dml(self, c: dict, destino: Conexion, ctx: dict, dx: Contexto) -> dict:
        dd, conn = self._abrir(destino, "destino", dx)
        try:
            dx.destino, dx.tabla_destino = dd, dd.tabla(c["esquema_destino"], c["objeto_destino"])
            sql = sustituir(c["query_origen"].strip().rstrip(";"), {**ctx, "LAST_DELTA": self.control.ultimo_checkpoint(c["id_configuracion"]) or self.m.delta_inicial})
            if c["pre_truncate"]:
                dx.etapa = "LIMPIEZA_DESTINO"
                dd.truncar(conn, dx.tabla_destino)
            dx.etapa = "TRANSFORMACION"
            afectadas = dd.ejecutar(conn, sql)
            conn.commit()
            return dict(afectadas=afectadas, insertados=max(afectadas, 0), mensaje=f"SQL ejecutado en {destino.clave_conexion}; {afectadas} filas afectadas")
        except Exception:
            _rollback(conn)
            raise
        finally:
            _cerrar(conn)

    def _transform_en_bd(self, c: dict, destino: Conexion, ctx: dict, paso: ResultadoPaso, dx: Contexto) -> dict:
        """Origen y destino en la misma conexión: INSERT ... SELECT sin sacar los datos de la BD."""
        dd, conn = self._abrir(destino, "destino", dx)
        try:
            select, es_delta = self._select_origen(c, dd, ctx, paso)
            tabla = dd.tabla(c["esquema_destino"], c["objeto_destino"])
            dx.destino, dx.tabla_destino, dx.etapa = dd, tabla, "LECTURA_ORIGEN"
            with conn.cursor() as cur:
                cur.execute(dd.sin_filas(select))
                descripcion = list(cur.description)
            todas = [col[0] for col in descripcion]
            columnas = columnas_a_cargar(todas, c.get("num_columnas_resta"), paso)
            cols_origen = estructura.tipos_origen(dd, descripcion, [])[:len(columnas)]
            cols_sel = ", ".join(_ident_origen(dd, x) for x in columnas)
            indices, cols_dest = self._asegurar_estructura(dd, conn, c, tabla, cols_origen, paso, dx,
                                                           crear_como=f"SELECT {cols_sel} FROM {dd.subconsulta(select)}")
            comunes = [columnas[i] for i in indices]
            nuevo = None
            if es_delta and c["expresion_delta"]:
                dx.etapa = "LECTURA_ORIGEN"
                with conn.cursor() as cur:
                    cur.execute(f"SELECT MAX({c['expresion_delta']}) FROM {dd.subconsulta(select)}")
                    nuevo = cur.fetchone()[0]
            if c["pre_truncate"]:
                dx.etapa = "LIMPIEZA_DESTINO"
                dd.truncar(conn, tabla)
            dx.etapa, dx.columnas_escritas = "TRANSFORMACION", cols_dest
            lista_dest = ", ".join(dd.ident(x) for x in cols_dest)
            lista_src = ", ".join(_ident_origen(dd, x) for x in comunes)
            n = dd.ejecutar(conn, f"INSERT INTO {tabla} ({lista_dest}) SELECT {lista_src} FROM {dd.subconsulta(select)}")
            conn.commit()
            if nuevo is not None:
                paso.nuevo_delta = formatear_delta(nuevo)
            return dict(leidos=n, insertados=n, afectadas=n, mensaje=f"INSERT ... SELECT en {tabla}: {n} filas")
        except Exception:
            _rollback(conn)
            raise
        finally:
            _cerrar(conn)

    # ------------------------------------------------------------------ procedimientos (hooks)
    def _fase_procedimiento(self, c: dict, p: dict, id_ejecucion: int, ctx: dict, intento: int, dx: Contexto):
        cx = self.control.conexion(p["id_conexion"])
        objeto = p["objeto_ejecucion"]
        params = {k: (sustituir(v, {**ctx, "LAST_DELTA": self.m.delta_inicial}) if isinstance(v, str) and v.startswith(":") else v)
                  for k, v in (p["parametros_ejecucion"] or {}).items()}
        inyectables = {"p_id_ejecucion": id_ejecucion, "p_id_configuracion": c["id_configuracion"], "p_id_corrida": ctx["ID_CORRIDA"]}
        antes = self.control.max_detalle(id_ejecucion)
        inicio = self.control.ahora()
        dx.etapa, dx.lote = "PROCEDIMIENTO", []
        dx.conexion_destino, dx.servidor_destino = cx.clave_conexion, _servidor(cx)
        log.info("%s: ejecuta %s en %s (orden %s)", c["clave_entidad"], objeto, cx.clave_conexion, p["orden_ejecucion"])
        try:
            if not cx.activo:
                raise ErrorConfiguracion(f"La conexión {cx.clave_conexion} del procedimiento está inactiva.", codigo="CNX_INACTIVA")
            d, conn = self._abrir(cx, "destino")
            try:
                d.ejecutar_rutina(conn, objeto, params, inyectables)
                conn.commit()
            except Exception:
                _rollback(conn)
                raise
            finally:
                _cerrar(conn)
        except Exception as e:
            dx.etapa = "PROCEDIMIENTO"
            diag = _diag(e, dx)
            if objeto not in diag.causa:
                diag.causa = f"Procedimiento {objeto}: {diag.causa}"
            id_det = self.control.iniciar_detalle(id_ejecucion, c["id_configuracion"], "SINCRONIZACION", inicio=inicio)
            self._registrar_fallo(id_det, diag)
            raise
        nuevos = self.control.detalles_desde(id_ejecucion, c["id_configuracion"], antes)
        fallidos = [n for n in nuevos if n["estado"] != "OK"]
        if fallidos:
            # sp_sync_tabla captura sus excepciones y solo marca el detalle en ERROR: lo convertimos en error del paso,
            # diagnosticado igual que un error propio (el SQLSTATE que guardó indica la categoría).
            f = fallidos[-1]
            interno = ErrorMotor(f["mensaje"] or "Error en procedimiento", codigo=f["codigo_error"], origen="PROCEDURE")
            diag = diagnosticar(interno, dx)
            diag.causa = f"Procedimiento {objeto} (parámetros {params}) terminó con error: {diag.causa}"
            self.control.registrar_error(f["id_ejecucion_detalle"], f"PROCEDIMIENTO/{diag.categoria}"[:30], f["codigo_error"],
                                         diag.causa[:4000], diag.texto()[:16000])
            raise ErrorDiagnosticado(diag)
        if not nuevos:
            id_det = self.control.iniciar_detalle(id_ejecucion, c["id_configuracion"], "SINCRONIZACION", inicio=inicio)
            self.control.finalizar_detalle(id_det, "OK", mensaje=f"Procedimiento {objeto} ejecutado")

    # ------------------------------------------------------------------ notificación
    def _notificar(self, proceso: dict, res: Resultado):
        try:
            if not proceso["enviar_correo"] or res.estado not in self.m.notificar_en or not res.id_ejecucion:
                return
            correos = self.control.correos(proceso["id_proceso"])
            if not correos:
                log.warning("%s tiene enviar_correo = true pero ningún correo activo: no se encola notificación", proceso["clave_proceso"])
                return
            destinatarios = "; ".join(f"{c['tipo']}:{c['correo']}" for c in correos)
            asunto = f"[ETL] {proceso['clave_proceso']} - {res.estado} - ejecución {res.id_ejecucion}"
            self.control.encolar_notificacion(res.id_ejecucion, destinatarios, asunto)
        except Exception as e:
            log.error("No se pudo encolar la notificación: %s", e)

    # ================================================================== utilidades sin escritura
    def plan(self, clave_proceso: str) -> list[dict]:
        p = self.control.proceso(clave_proceso)
        salida = []
        for c in self.control.configuraciones(p["id_proceso"], incluir_inactivas=True):
            o, d = self.control.conexion(c["id_conexion_origen"]), self.control.conexion(c["id_conexion_destino"])
            salida.append({"orden": c["orden_ejecucion"], "entidad": c["clave_entidad"], "activo": c["activo"],
                           "tarea": c["tipo_tarea"], "carga": c["tipo_carga"],
                           "origen": f"{o.clave_conexion} ({o.tipo_conexion}) {c['esquema_origen'] or ''}.{c['objeto_origen'] or '(query)'}",
                           "destino": f"{d.clave_conexion} ({d.tipo_conexion}) {c['esquema_destino'] or ''}.{c['objeto_destino']}",
                           "checkpoint": self.control.ultimo_checkpoint(c["id_configuracion"]),
                           "procedimientos": [x["objeto_ejecucion"] for x in self.control.procedimientos(c["id_configuracion"])]
                           if c["ejecuta_procedure"] else []})
        return salida

    def validar(self, clave_proceso: str, probar_conexiones: bool = True) -> list[dict]:
        """Revisión previa (no escribe nada): metadatos, drivers, conectividad y existencia de objetos."""
        p = self.control.proceso(clave_proceso)
        hallazgos: list[dict] = []

        def h(nivel, entidad, texto):
            hallazgos.append({"nivel": nivel, "entidad": entidad, "detalle": texto})

        if not p["activo"]:
            h("ERROR", clave_proceso, "Proceso inactivo")
        try:
            prog = programacion_de(p, self.cfg.orquestador.procesos)
            for dep in prog.depende_de:
                try:
                    if not self.control.proceso(dep)["activo"]:
                        h("ADVERTENCIA", clave_proceso, f"depende_de: el proceso {dep} está inactivo; este proceso no se disparará")
                except ErrorConfiguracion:
                    h("ERROR", clave_proceso, f"depende_de: no existe el proceso {dep}")
            if not prog.cron and not prog.depende_de:
                h("INFO", clave_proceso, "Sin programacion_cron ni depende_de: solo correrá al dispararlo a mano")
        except ErrorConfiguracion as e:
            h("ERROR", clave_proceso, str(e))
        configs = self.control.configuraciones(p["id_proceso"])
        if not configs:
            h("ERROR", clave_proceso, "Sin configuraciones activas")
        if p["enviar_correo"] and not self.control.correos(p["id_proceso"]):
            h("ADVERTENCIA", clave_proceso, "enviar_correo = true sin correos activos")
        probadas: dict[int, str | None] = {}
        for c in configs:
            ent = c["clave_entidad"]
            ids = [c["id_conexion_origen"], c["id_conexion_destino"]]
            ids += [x["id_conexion"] for x in self.control.procedimientos(c["id_configuracion"])] if c["ejecuta_procedure"] else []
            for idc in ids:
                cx = self.control.conexion(idc)
                if not cx.activo:
                    h("ERROR", ent, f"Conexión {cx.clave_conexion} inactiva")
                try:
                    d = dialectos.para_tipo(cx.tipo_conexion, cx.clave_conexion)
                except ErrorConfiguracion as e:
                    h("ERROR", ent, str(e))
                    continue
                if probar_conexiones and idc not in probadas:
                    try:
                        _cerrar(d.conectar(cx.propiedades, cx.clave_conexion, "etl-motor:validar"))
                        probadas[idc] = None
                    except Exception as e:
                        probadas[idc] = f"{type(e).__name__}: {e}"
                if probadas.get(idc):
                    h("ERROR", ent, f"No conecta a {cx.clave_conexion}: {probadas[idc]}")
            if c["tipo_carga"] in TIPOS_DELTA and not c["expresion_delta"] and ":LAST_DELTA" not in (c["query_origen"] or "").upper():
                h("ADVERTENCIA", ent, "Carga delta sin expresion_delta ni :LAST_DELTA: se cargará completo")
            if not c["query_origen"] and not c["objeto_origen"]:
                h("ERROR", ent, "Sin query_origen ni objeto_origen")
            if c["ejecuta_procedure"] and not self.control.procedimientos(c["id_configuracion"]):
                h("ADVERTENCIA", ent, "ejecuta_procedure = true sin procedimientos activos")
            if probar_conexiones and not probadas.get(c["id_conexion_destino"]) and c["id_conexion_destino"] in probadas:
                try:
                    for nivel, texto in self._revisar_estructura(c, probadas):
                        h(nivel, ent, texto)
                except Exception as e:
                    dx = Contexto(clave_entidad=ent, clave_proceso=clave_proceso, etapa="ESTRUCTURA")
                    diag = diagnosticar(e, dx)
                    h("ADVERTENCIA", ent, f"No se pudo revisar la estructura: {diag.causa}")
        if not hallazgos:
            h("OK", clave_proceso, "Sin hallazgos")
        return hallazgos


    def _revisar_estructura(self, c: dict, probadas: dict) -> list[tuple[str, str]]:
        """Compara (sin escribir) las columnas que devuelve el origen con las del destino y sugiere el SQL."""
        destino = self.control.conexion(c["id_conexion_destino"])
        dd = dialectos.para_tipo(destino.tipo_conexion, destino.clave_conexion)
        tabla = dd.tabla(c["esquema_destino"], c["objeto_destino"])
        if c["tipo_tarea"] == "SQL_TRANSFORM" and (_DML.match(c["query_origen"] or "") or c["id_conexion_origen"] == c["id_conexion_destino"]):
            conn = dd.conectar(destino.propiedades, destino.clave_conexion, "etl-motor:validar")
            try:
                existe = dd.columnas_detalle(conn, c["esquema_destino"], c["objeto_destino"]) is not None
            finally:
                _cerrar(conn)
            if not existe and not _DML.match(c["query_origen"] or "") and not (c["auto_crear_destino"] or self.m.crear_destino_si_no_existe):
                return [("ERROR", f"No existe el destino {tabla} y auto_crear_destino = false")]
            return []
        if probadas.get(c["id_conexion_origen"]):
            return []
        origen = self.control.conexion(c["id_conexion_origen"])
        do = dialectos.para_tipo(origen.tipo_conexion, origen.clave_conexion)
        paso = ResultadoPaso(c["id_configuracion"], c["clave_entidad"])
        ctx = {"ID_EJECUCION": 0, "ID_CORRIDA": "", "ID_CONFIGURACION": c["id_configuracion"],
               "FECHA_EJECUCION": dt.datetime.now().strftime("%Y-%m-%d %H:%M:%S")}
        sql, _ = self._select_origen(c, do, ctx, paso)
        conn_o = do.conectar(origen.propiedades, origen.clave_conexion, "etl-motor:validar")
        try:
            cur = conn_o.cursor()
            # SQL Server no informa tamaños en la descripción: se toma una muestra pequeña para inferir tipos.
            cur.execute(f"SELECT TOP 100 * FROM {do.subconsulta(sql)}" if isinstance(do, dialectos.SQLServer) else do.sin_filas(sql))
            descripcion = list(cur.description)
            muestra = cur.fetchall() if isinstance(do, dialectos.SQLServer) else []
            cur.close()
        finally:
            _cerrar(conn_o)
        todas = [x[0] for x in descripcion]
        cols = estructura.tipos_origen(do, descripcion, muestra)[:len(columnas_a_cargar(todas, c.get("num_columnas_resta")))]
        conn_d = dd.conectar(destino.propiedades, destino.clave_conexion, "etl-motor:validar")
        try:
            dest = dd.columnas_detalle(conn_d, c["esquema_destino"], c["objeto_destino"])
        finally:
            _cerrar(conn_d)
        salida: list[tuple[str, str]] = []
        if dest is None:
            ddl = estructura.sql_crear(dd, tabla, cols)
            if c["auto_crear_destino"] or self.m.crear_destino_si_no_existe:
                salida.append(("INFO", f"El destino {tabla} no existe; se creará en la primera carga con: {ddl}"))
            else:
                salida.append(("ERROR", f"No existe el destino {tabla} y auto_crear_destino = false. SQL para crearlo: {ddl}"))
            return salida
        comp = estructura.comparar(dd, cols, dest)
        if comp.faltantes:
            lista = ", ".join(f"{x.nombre} ({estructura.tipo_sql(dd, x.tipo)})" for x in comp.faltantes)
            sqls = estructura.sql_agregar(dd, tabla, comp.faltantes)
            nivel = {"agregar": "INFO", "sugerir": "ERROR", "omitir": "ADVERTENCIA"}[self.m.columnas_faltantes]
            accion = {"agregar": "se agregarán solos en la carga", "sugerir": "la carga fallará hasta agregarlos",
                      "omitir": "no se cargarán"}[self.m.columnas_faltantes]
            salida.append((nivel, f"Faltan en {tabla} {len(comp.faltantes)} campo(s) del origen: {lista}; {accion}. SQL: {_sql_txt(sqls)}"))
        for o, d in comp.tipos_distintos:
            salida.append(("ADVERTENCIA", f"Tipo distinto en {o.nombre}: origen {o.tipo.describir()}, destino {d.tipo_sql}. "
                                          f"SQL para alinearlo: {estructura.sql_cambiar_tipo(dd, tabla, d.nombre, estructura.tipo_sql(dd, o.tipo))};"))
        for d in comp.obligatorias_sin_origen:
            salida.append(("ERROR", f"{d.nombre} es NOT NULL en {tabla} y no viene del origen: la carga fallará"))
        return salida


def _sql_txt(sqls: list[str]) -> str:
    return "; ".join(sqls) + ";"


def _diag(e: BaseException, dx: Contexto) -> Diagnostico:
    """Diagnóstico de la excepción (se calcula una sola vez y viaja con ella)."""
    d = getattr(e, "diagnostico", None)
    if isinstance(d, Diagnostico):
        return d
    d = diagnosticar(e, dx)
    try:
        e.diagnostico = d
    except Exception:
        pass
    return d


def _servidor(cx: Conexion) -> str:
    host = dialectos.propiedad(cx.propiedades, "host", False) or "?"
    port = dialectos.propiedad(cx.propiedades, "port", False)
    return f"{host}:{port}" if port else host


def _ident_origen(dd: dialectos.Dialecto, nombre: str) -> str:
    """Columna tal como la devolvió el SELECT (en PostgreSQL se respeta el nombre exacto)."""
    return '"' + nombre.replace('"', '""') + '"' if isinstance(dd, dialectos.PostgreSQL) else dd.ident(nombre)


class _Nulo:
    operacion = ""
    detectados = 0

    def __enter__(self):
        return self

    def __exit__(self, *a):
        return False


def _rollback(conn):
    try:
        conn.rollback()
    except Exception:
        pass


def _cerrar(conn):
    try:
        conn.close()
    except Exception:
        pass
