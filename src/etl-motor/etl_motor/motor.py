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

from . import dialectos
from .bloqueos import MonitorBloqueos
from .configuracion import Configuracion
from .control import Conexion, Control
from .errores import ErrorConfiguracion, ErrorMotor, ProcesoEnEjecucion, codigo_de, es_transitorio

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
            raise ErrorMotor(f"{paso.clave_entidad}: {paso.mensaje}")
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
        try:
            # Fase 1: carga, con reintentos sobre errores transitorios.
            self._con_reintentos(paso, lambda intento: self._fase_carga(cfg_row, id_ejecucion, str(corrida), ctx, paso, intento))
            # Fase 2: procedimientos asociados (hooks), cada uno con sus reintentos.
            if cfg_row["ejecuta_procedure"]:
                procs = self.control.procedimientos(cfg_row["id_configuracion"])
                if not procs:
                    paso.advertencias.append("ejecuta_procedure = true pero no hay procedimientos activos")
                for p in procs:
                    self._con_reintentos(paso, lambda intento, p=p: self._fase_procedimiento(cfg_row, p, id_ejecucion, ctx, intento), contar=False)
            # Fase 3: checkpoint solo cuando todo el paso terminó bien (si un hook falla, al reanudar se recarga el mismo delta).
            if paso.nuevo_delta is not None:
                self.control.guardar_checkpoint(cfg_row["id_configuracion"], id_ejecucion, paso.nuevo_delta)
            paso.estado = "OK"
        except Exception as e:
            paso.estado = "ERROR"
            paso.mensaje = str(e)[:2000]
            log.error("Paso %s falló: %s", cfg_row["clave_entidad"], e)
        return paso

    def _con_reintentos(self, paso: ResultadoPaso, fn, contar: bool = True):
        intento = 0
        while True:
            intento += 1
            if contar:
                paso.intentos += 1
            try:
                return fn(intento)
            except Exception as e:
                if intento > self.m.reintentos_tarea or not es_transitorio(e):
                    raise
                espera = self.m.espera_reintento_seg * (self.m.factor_espera ** (intento - 1))
                log.warning("%s: error transitorio (%s). Reintento %s/%s en %.0fs", paso.clave_entidad, codigo_de(e),
                            intento, self.m.reintentos_tarea, espera)
                time.sleep(espera)

    # ------------------------------------------------------------------ fase carga
    def _fase_carga(self, c: dict, id_ejecucion: int, corrida: str, ctx: dict, paso: ResultadoPaso, intento: int):
        tipo_detalle = "SQL_TRANSFORM" if c["tipo_tarea"] == "SQL_TRANSFORM" else "EXTRACCION"
        id_det = self.control.iniciar_detalle(id_ejecucion, c["id_configuracion"], tipo_detalle,
                                              f"Intento {intento}" if intento > 1 else None)
        try:
            origen = self._conexion_valida(c["id_conexion_origen"], paso)
            destino = self._conexion_valida(c["id_conexion_destino"], paso)
            if c["tipo_tarea"] == "SQL_TRANSFORM" and c["query_origen"] and _DML.match(c["query_origen"]):
                m = self._transform_dml(c, destino, ctx)
            elif c["tipo_tarea"] == "SQL_TRANSFORM" and origen.id_conexion == destino.id_conexion:
                m = self._transform_en_bd(c, destino, ctx, paso)
            else:
                m = self._mover(c, origen, destino, ctx, corrida, paso)
            mensaje = "; ".join([m.pop("mensaje", "Carga completada")] + paso.advertencias)
            self.control.finalizar_detalle(id_det, "OK", mensaje=mensaje[:4000], **m)
            paso.leidos, paso.insertados, paso.afectadas = m.get("leidos", 0), m.get("insertados", 0), m.get("afectadas")
        except Exception as e:
            self._registrar_fallo(id_det, "CARGA" if not isinstance(e, ErrorConfiguracion) else e.origen, e)
            raise

    def _registrar_fallo(self, id_det: int, origen: str, e: BaseException):
        codigo = codigo_de(e)
        self.control.finalizar_detalle(id_det, "ERROR", error=1, codigo_error=codigo, mensaje=str(e)[:4000])
        self.control.registrar_error(id_det, origen, codigo, str(e)[:4000], traceback.format_exc()[-8000:])

    def _conexion_valida(self, id_conexion: int, paso: ResultadoPaso) -> Conexion:
        cx = self.control.conexion(id_conexion)
        if not cx.activo:
            raise ErrorConfiguracion(f"La conexión {cx.clave_conexion} está inactiva.", codigo="CNX_INACTIVA")
        if cx.duplicadas:
            aviso = f"{cx.clave_conexion} tiene propiedades duplicadas ({', '.join(sorted(set(cx.duplicadas)))}); se usó la última"
            if aviso not in paso.advertencias:
                paso.advertencias.append(aviso)
        return cx

    def _abrir(self, cx: Conexion, rol: str):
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
    def _mover(self, c: dict, origen: Conexion, destino: Conexion, ctx: dict, corrida: str, paso: ResultadoPaso) -> dict:
        do, conn_o = self._abrir(origen, "origen")
        try:
            dd, conn_d = self._abrir(destino, "destino")
        except Exception:
            conn_o.close()
            raise
        lote = int(c["batch_size"] or 50000)
        sql, es_delta = self._select_origen(c, do, ctx, paso)
        tabla = dd.tabla(c["esquema_destino"], c["objeto_destino"])
        leidos = insertados = 0
        max_delta = None
        log.info("%s: %s -> %s (%s, lote %s)", c["clave_entidad"], origen.clave_conexion, destino.clave_conexion, c["tipo_carga"], lote)
        log.debug("%s SQL origen: %s", c["clave_entidad"], sql)
        monitor_ctx = (MonitorBloqueos(lambda: dd.conectar(destino.propiedades, destino.clave_conexion, "etl-motor:monitor"),
                                       dd.pid(conn_d), self.control, corrida, tabla, self.m.intervalo_monitor_bloqueos_seg)
                       if isinstance(dd, dialectos.PostgreSQL) else _Nulo())
        try:
            with monitor_ctx as monitor:
                cur = do.cursor_lectura(conn_o, lote)
                cur.execute(sql)
                todas = [col[0] for col in cur.description]
                # El delta se busca en TODAS las columnas: la columna del delta puede ser una de las que se restan.
                idx_delta = self._indice_delta(c["expresion_delta"], todas) if es_delta else None
                columnas = columnas_a_cargar(todas, c.get("num_columnas_resta"), paso)
                primer = cur.fetchmany(lote)

                cols_dest = dd.columnas_tabla(conn_d, c["esquema_destino"], c["objeto_destino"])
                if cols_dest is None:
                    if not c["auto_crear_destino"]:
                        raise ErrorConfiguracion(f"La tabla destino {tabla} no existe y auto_crear_destino = false.",
                                                 codigo="DESTINO_NO_EXISTE")
                    monitor.operacion = "CREATE"
                    ddl = dd.crear_tabla(conn_d, tabla, columnas, [f[:len(columnas)] for f in primer])
                    paso.advertencias.append("tabla destino creada (auto_crear_destino)")
                    log.info("%s: %s", c["clave_entidad"], ddl)
                    cols_dest = list(columnas)
                mapa = {dd.normalizar(x).lower(): x for x in cols_dest}
                indices = [i for i, col in enumerate(columnas) if dd.normalizar(col).lower() in mapa]
                if not indices:
                    raise ErrorConfiguracion(f"Ninguna columna del origen coincide con {tabla}.", codigo="COLUMNAS_SIN_COINCIDENCIA")
                cols_escribir = [mapa[dd.normalizar(columnas[i]).lower()] for i in indices]
                sobrantes = [columnas[i] for i in range(len(columnas)) if i not in indices]
                if sobrantes:
                    paso.advertencias.append(f"columnas del origen sin destino: {', '.join(sobrantes[:10])}")

                if c["pre_truncate"]:
                    monitor.operacion = "TRUNCATE"
                    dd.truncar(conn_d, tabla)
                elif c["tipo_carga"] in ("FULL", "COMPLETA"):
                    paso.advertencias.append("carga FULL sin pre_truncate: el destino puede duplicar filas")

                monitor.operacion = "INSERT"
                filas = primer
                while filas:
                    leidos += len(filas)
                    if idx_delta is not None:
                        vals = [f[idx_delta] for f in filas if f[idx_delta] is not None]
                        if vals:
                            m = max(vals)
                            max_delta = m if max_delta is None or m > max_delta else max_delta
                    insertados += dd.insertar_lote(conn_d, tabla, cols_escribir, [[f[i] for i in indices] for f in filas])
                    if self.m.commit_por_lote:
                        conn_d.commit()
                    log.info("%s: %s filas cargadas", c["clave_entidad"], insertados)
                    filas = cur.fetchmany(lote)
                cur.close()
                conn_d.commit()
            if es_delta and c["expresion_delta"] and idx_delta is None and leidos:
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
    def _transform_dml(self, c: dict, destino: Conexion, ctx: dict) -> dict:
        dd, conn = self._abrir(destino, "destino")
        try:
            sql = sustituir(c["query_origen"].strip().rstrip(";"), {**ctx, "LAST_DELTA": self.control.ultimo_checkpoint(c["id_configuracion"]) or self.m.delta_inicial})
            if c["pre_truncate"]:
                dd.truncar(conn, dd.tabla(c["esquema_destino"], c["objeto_destino"]))
            afectadas = dd.ejecutar(conn, sql)
            conn.commit()
            return dict(afectadas=afectadas, insertados=max(afectadas, 0), mensaje=f"SQL ejecutado en {destino.clave_conexion}; {afectadas} filas afectadas")
        except Exception:
            _rollback(conn)
            raise
        finally:
            _cerrar(conn)

    def _transform_en_bd(self, c: dict, destino: Conexion, ctx: dict, paso: ResultadoPaso) -> dict:
        """Origen y destino en la misma conexión: INSERT ... SELECT sin sacar los datos de la BD."""
        dd, conn = self._abrir(destino, "destino")
        try:
            select, es_delta = self._select_origen(c, dd, ctx, paso)
            tabla = dd.tabla(c["esquema_destino"], c["objeto_destino"])
            with conn.cursor() as cur:
                cur.execute(dd.sin_filas(select))
                columnas = columnas_a_cargar([col[0] for col in cur.description], c.get("num_columnas_resta"), paso)
            cols_dest = dd.columnas_tabla(conn, c["esquema_destino"], c["objeto_destino"])
            if cols_dest is None:
                if not c["auto_crear_destino"]:
                    raise ErrorConfiguracion(f"La tabla destino {tabla} no existe y auto_crear_destino = false.", codigo="DESTINO_NO_EXISTE")
                cols_sel = ", ".join(_ident_origen(dd, x) for x in columnas)
                dd.crear_tabla_como(conn, tabla, f"SELECT {cols_sel} FROM {dd.subconsulta(select)}")
                paso.advertencias.append("tabla destino creada (auto_crear_destino)")
                cols_dest = columnas
            mapa = {dd.normalizar(x).lower(): x for x in cols_dest}
            comunes = [col for col in columnas if dd.normalizar(col).lower() in mapa]
            if not comunes:
                raise ErrorConfiguracion(f"Ninguna columna del SELECT coincide con {tabla}.", codigo="COLUMNAS_SIN_COINCIDENCIA")
            nuevo = None
            if es_delta and c["expresion_delta"]:
                with conn.cursor() as cur:
                    cur.execute(f"SELECT MAX({c['expresion_delta']}) FROM {dd.subconsulta(select)}")
                    nuevo = cur.fetchone()[0]
            if c["pre_truncate"]:
                dd.truncar(conn, tabla)
            lista_dest = ", ".join(dd.ident(mapa[dd.normalizar(x).lower()]) for x in comunes)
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
    def _fase_procedimiento(self, c: dict, p: dict, id_ejecucion: int, ctx: dict, intento: int):
        cx = self.control.conexion(p["id_conexion"])
        objeto = p["objeto_ejecucion"]
        params = {k: (sustituir(v, {**ctx, "LAST_DELTA": self.m.delta_inicial}) if isinstance(v, str) and v.startswith(":") else v)
                  for k, v in (p["parametros_ejecucion"] or {}).items()}
        inyectables = {"p_id_ejecucion": id_ejecucion, "p_id_configuracion": c["id_configuracion"], "p_id_corrida": ctx["ID_CORRIDA"]}
        antes = self.control.max_detalle(id_ejecucion)
        inicio = self.control.ahora()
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
            id_det = self.control.iniciar_detalle(id_ejecucion, c["id_configuracion"], "SINCRONIZACION", inicio=inicio)
            self._registrar_fallo(id_det, "PROCEDURE", e)
            raise
        nuevos = self.control.detalles_desde(id_ejecucion, c["id_configuracion"], antes)
        fallidos = [n for n in nuevos if n["estado"] != "OK"]
        if fallidos:
            # sp_sync_tabla captura sus excepciones y solo marca el detalle en ERROR: lo convertimos en error del paso.
            f = fallidos[-1]
            self.control.registrar_error(f["id_ejecucion_detalle"], "PROCEDURE", f["codigo_error"], f["mensaje"] or "Error en procedimiento",
                                         f"{objeto} con {params}")
            raise ErrorMotor(f"{objeto} terminó con error: {f['codigo_error']} {f['mensaje']}", codigo=f["codigo_error"], origen="PROCEDURE")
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
                cx = self.control.conexion(c["id_conexion_destino"])
                try:
                    d = dialectos.para_tipo(cx.tipo_conexion)
                    conn = d.conectar(cx.propiedades, cx.clave_conexion, "etl-motor:validar")
                    try:
                        if d.columnas_tabla(conn, c["esquema_destino"], c["objeto_destino"]) is None and not c["auto_crear_destino"]:
                            h("ERROR", ent, f"No existe el destino {c['esquema_destino']}.{c['objeto_destino']} y auto_crear_destino = false")
                    finally:
                        _cerrar(conn)
                except Exception as e:
                    h("ADVERTENCIA", ent, f"No se pudo revisar el destino: {e}")
        if not hallazgos:
            h("OK", clave_proceso, "Sin hallazgos")
        return hallazgos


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
