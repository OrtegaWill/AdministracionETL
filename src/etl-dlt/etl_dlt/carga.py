"""Carga genérica con dlt guiada por UNA fila de control.etl_configuracion.

    from etl_dlt import cargar
    r = cargar("postgresql://.../etl_control", id_configuracion=12)

Qué hace, en orden:
  1. Lee la configuración, sus conexiones y el último checkpoint (control.etl_checkpoint manda, no el estado de dlt).
  2. Arma el SELECT: query_origen libre (con :LAST_DELTA y demás marcadores) u objeto_origen; en DELTA sin marcador
     envuelve la consulta con "WHERE expresion_delta > checkpoint" (misma regla que el motor actual).
  3. Abre el cursor de origen y lee el primer lote para fijar los tipos (columnas sin tipo -> texto).
  4. num_columnas_resta = N: las N últimas columnas de la consulta no se cargan (el delta sí puede salir de ellas).
  5. dlt crea la tabla destino si no existe, agrega columnas nuevas y carga (replace si pre_truncate, si no append).
  6. Guarda el nuevo checkpoint solo si la carga terminó bien y deja la traza en control.* y etl_dlt.carga.
"""
from __future__ import annotations

import datetime as dt
import decimal
import logging
import re
import shutil
import tempfile
import time
import uuid
from dataclasses import dataclass, field
from typing import Any, Iterator

import pyarrow as pa
import sqlalchemy as sa

from . import conexiones
from .errores import Contexto, ErrorCarga, diagnosticar
from .metadatos import Control

log = logging.getLogger("etl_dlt")

TIPOS_DELTA = {"DELTA", "INCREMENTAL"}
_MARCADOR = re.compile(r"(?<![:\w]):(LAST_DELTA|ID_EJECUCION|ID_CONFIGURACION|FECHA_EJECUCION)\b", re.I)


@dataclass
class Opciones:
    usuario: str = "etl_dlt"
    delta_inicial: str = "1900-01-01"
    columnas_dlt: bool = False             # True: agrega _dlt_load_id y _dlt_id a cada tabla destino
    estrategia_replace: str = "truncate-and-insert"   # o "insert-from-staging" (atómico, crea <esquema>_staging)
    directorio: str | None = None          # dónde deja dlt sus paquetes; None = temporal y se borra al terminar
    formato: str | None = None             # forzar formato de carga (csv, insert_values, parquet...)


@dataclass
class Resultado:
    id_configuracion: int
    clave_entidad: str
    estado: str = "PENDIENTE"
    filas_leidas: int = 0
    filas_cargadas: int = 0
    tabla_destino: str = ""
    disposicion: str = ""
    load_id: str | None = None
    delta_anterior: str | None = None
    delta_nuevo: str | None = None
    columnas_omitidas: list[str] = field(default_factory=list)
    advertencias: list[str] = field(default_factory=list)
    segundos: float = 0.0
    id_ejecucion: int | None = None
    error: dict | None = None
    sql_origen: str = ""


# ------------------------------------------------------------------------------------------------ utilidades
def literal(v: Any) -> str:
    if isinstance(v, (int, float, decimal.Decimal)) and not isinstance(v, bool):
        return str(v)
    return "'" + str(v).replace("'", "''") + "'"


def sustituir(sql: str, valores: dict[str, Any]) -> str:
    def rep(m):
        v = valores.get(m.group(1).upper())
        if v is None:
            raise ErrorCarga("PREPARACION", "CFG_MARCADOR", f"La consulta usa :{m.group(1)} y no hay valor para él.",
                             "Revisa query_origen o registra un checkpoint inicial.")
        return str(v) if isinstance(v, int) else literal(v)
    return _MARCADOR.sub(rep, sql)


def formatear_delta(v: Any) -> str:
    if isinstance(v, dt.datetime):
        return v.isoformat(sep=" ", timespec="microseconds" if v.microsecond else "seconds")
    if isinstance(v, dt.date):
        return v.isoformat()
    if isinstance(v, decimal.Decimal):
        return format(v, "f")
    return str(v)


def columnas_a_cargar(columnas: list[str], n: int | None) -> list[str]:
    n = int(n or 0)
    if n < 0:
        raise ErrorCarga("PREPARACION", "CFG_COLUMNAS_RESTA", f"num_columnas_resta = {n} no puede ser negativo.",
                         "Usa 0 o NULL para cargar todas las columnas.")
    if n and n >= len(columnas):
        raise ErrorCarga("PREPARACION", "CFG_COLUMNAS_RESTA",
                         f"num_columnas_resta = {n} deja sin columnas una consulta de {len(columnas)} columnas ({', '.join(columnas)}).",
                         "Reduce num_columnas_resta o agrega columnas a query_origen.")
    return columnas[:-n] if n else list(columnas)


def indice_delta(expresion: str | None, columnas: list[str]) -> int | None:
    if not expresion:
        return None
    nombre = expresion.strip().split(".")[-1].strip('"[]`').lower()
    return next((i for i, c in enumerate(columnas) if c.lower() == nombre), None)


# ------------------------------------------------------------------------------------------------ tipos
def _escala(v: decimal.Decimal) -> int:
    e = v.as_tuple().exponent
    return -e if isinstance(e, int) and e < 0 else 0


def inferir_tipos(columnas: list[str], filas: list[tuple], descripcion) -> tuple[list[pa.DataType], dict]:
    """Tipo arrow + hint dlt por columna a partir del primer lote. Columna sin valores -> texto (varchar)."""
    tipos, hints = [], {}
    for i, nombre in enumerate(columnas):
        muestra = [f[i] for f in filas if f[i] is not None]
        v = muestra[0] if muestra else None
        if v is None:
            t, h = pa.string(), {"data_type": "text"}
        elif isinstance(v, bool):
            t, h = pa.bool_(), {"data_type": "bool"}
        elif isinstance(v, int):
            t, h = pa.int64(), {"data_type": "bigint"}
        elif isinstance(v, float):
            t, h = pa.float64(), {"data_type": "double"}
        elif isinstance(v, decimal.Decimal) and _entero_por_descripcion(descripcion, i):
            # NUMBER(p,0) de Oracle / numeric(p,0) con p <= 18 llega como Decimal: se carga como entero.
            t, h = pa.int64(), {"data_type": "bigint"}
        elif isinstance(v, decimal.Decimal):
            esc = None
            if descripcion and len(descripcion[i]) > 5 and isinstance(descripcion[i][5], int) and 0 <= descripcion[i][5] <= 30:
                esc = descripcion[i][5]
            esc = max(esc if esc is not None else 10, max(_escala(x) for x in muestra if isinstance(x, decimal.Decimal)))
            t, h = pa.decimal128(38, esc), {"data_type": "decimal", "precision": 38, "scale": esc}
        elif isinstance(v, dt.datetime):
            con_zona = v.tzinfo is not None
            t = pa.timestamp("us", tz="UTC" if con_zona else None)
            h = {"data_type": "timestamp", "timezone": con_zona, "precision": 6}
        elif isinstance(v, dt.date):
            t, h = pa.date32(), {"data_type": "date"}
        elif isinstance(v, dt.time):
            t, h = pa.time64("us"), {"data_type": "time"}
        elif isinstance(v, (bytes, bytearray, memoryview)):
            t, h = pa.binary(), {"data_type": "binary"}
        else:  # str, uuid, dict, list, otros: texto
            t, h = pa.string(), {"data_type": "text"}
        h["nullable"] = True
        tipos.append(t)
        hints[nombre] = h
    return tipos, hints


def _entero_por_descripcion(descripcion, i: int) -> bool:
    if not descripcion or len(descripcion[i]) < 6:
        return False
    precision, escala = descripcion[i][4], descripcion[i][5]
    return isinstance(precision, int) and isinstance(escala, int) and escala == 0 and 0 < precision <= 18


def a_arrow(columnas: list[str], tipos: list[pa.DataType], filas: list[tuple], indices: list[int]) -> pa.Table:
    arrays = []
    for pos, i in enumerate(indices):
        t = tipos[pos]
        valores = [f[i] for f in filas]
        if pa.types.is_string(t):
            valores = [None if x is None else (x if isinstance(x, str) else
                       (bytes(x).hex() if isinstance(x, (bytes, bytearray, memoryview)) else str(x))) for x in valores]
        elif pa.types.is_integer(t):
            valores = [int(x) if isinstance(x, decimal.Decimal) else x for x in valores]
        elif pa.types.is_timestamp(t) and t.tz:
            valores = [x.astimezone(dt.timezone.utc) if isinstance(x, dt.datetime) and x.tzinfo else x for x in valores]
        try:
            arrays.append(pa.array(valores, type=t))
        except (pa.ArrowInvalid, pa.ArrowTypeError, TypeError, OverflowError) as e:
            malo = next((x for x in valores if x is not None and not _cabe(x, t)), None)
            raise ErrorCarga("NORMALIZACION", "TIPO_CAMBIANTE",
                             f"La columna {columnas[pos]} empezó como {t} y luego trae {type(malo).__name__} ({malo!r}).",
                             f"Castea la columna en query_origen (p. ej. CAST({columnas[pos]} AS VARCHAR)) o revisa los datos.",
                             original=str(e)) from e
    return pa.Table.from_arrays(arrays, names=columnas)


def _cabe(x, t) -> bool:
    try:
        pa.array([x], type=t)
        return True
    except Exception:
        return False


# ------------------------------------------------------------------------------------------------ carga
def _configurar_dlt(op: Opciones) -> None:
    import dlt
    dlt.config["schema.naming"] = "etl_dlt.nombres"
    dlt.config["restore_from_destination"] = False      # el checkpoint vive en control.etl_checkpoint
    dlt.config["normalize.parquet_normalizer.add_dlt_load_id"] = op.columnas_dlt
    dlt.config["normalize.parquet_normalizer.add_dlt_id"] = op.columnas_dlt
    dlt.config["destination.replace_strategy"] = op.estrategia_replace
    dlt.config["runtime.log_level"] = "WARNING"
    # Los archivos intermedios de dlt van comprimidos con gzip por omisión: con 1 M de filas eran ~45 % del tiempo.
    dlt.config["data_writer.disable_compression"] = True


def _sesion_oracle(engine: sa.Engine):
    @sa.event.listens_for(engine, "connect")
    def _nls(dbapi_conn, _):
        cur = dbapi_conn.cursor()
        cur.execute("ALTER SESSION SET NLS_DATE_FORMAT = 'YYYY-MM-DD HH24:MI:SS'")
        cur.execute("ALTER SESSION SET NLS_TIMESTAMP_FORMAT = 'YYYY-MM-DD HH24:MI:SS.FF6'")
        cur.execute("ALTER SESSION SET NLS_NUMERIC_CHARACTERS = '.,'")
        cur.close()


def _esquema_destino(cfg: dict, tipo: str, cx) -> str:
    if cfg["esquema_destino"]:
        return cfg["esquema_destino"]
    return {"POSTGRESQL": "public", "SQLSERVER": "dbo"}.get(tipo) or cx.prop("user")


def _select_origen(cfg: dict, tipo_origen: str, checkpoint: str | None, op: Opciones, ctx_vals: dict,
                   res: Resultado) -> str:
    es_delta = cfg["tipo_carga"].upper() in TIPOS_DELTA
    valor = checkpoint or op.delta_inicial
    vals = {**ctx_vals, "LAST_DELTA": valor}
    q = (cfg["query_origen"] or "").strip().rstrip(";")
    if q:
        tiene = ":LAST_DELTA" in q.upper()
        sql = sustituir(q, vals)
        if es_delta and not tiene and cfg["expresion_delta"] and checkpoint:
            sql = f"SELECT * FROM ({sql}) t WHERE {cfg['expresion_delta']} > {literal(checkpoint)}"
    else:
        if not cfg["objeto_origen"]:
            raise ErrorCarga("PREPARACION", "CFG_SIN_ORIGEN", "La configuración no tiene query_origen ni objeto_origen.",
                             "Captura una consulta o el objeto de origen.")
        sql = f"SELECT * FROM {cfg['esquema_origen'] + '.' if cfg['esquema_origen'] else ''}{cfg['objeto_origen']}"
        if es_delta and cfg["expresion_delta"] and checkpoint:
            sql += f" WHERE {cfg['expresion_delta']} > {literal(checkpoint)}"
    if es_delta and not cfg["expresion_delta"] and ":LAST_DELTA" not in q.upper():
        res.advertencias.append(f"tipo_carga {cfg['tipo_carga']} sin expresion_delta: se cargó completo")
    if es_delta and not checkpoint:
        res.advertencias.append(f"sin checkpoint previo: delta inicial {valor}")
    return sql


def cargar(control_dsn: str, id_configuracion: int | None = None, clave_entidad: str | None = None,
           opciones: Opciones | None = None) -> Resultado:
    import dlt

    op = opciones or Opciones()
    _configurar_dlt(op)
    control = Control(control_dsn)
    t0 = time.perf_counter()
    cfg = control.configuracion(id_configuracion, clave_entidad)
    res = Resultado(cfg["id_configuracion"], cfg["clave_entidad"])
    ctx = Contexto(clave_entidad=cfg["clave_entidad"])
    pipeline_name = f"etl_cfg_{cfg['id_configuracion']}"
    id_e, id_d, id_k = control.iniciar(cfg, pipeline_name, op.usuario)
    res.id_ejecucion = id_e
    directorio = op.directorio or tempfile.mkdtemp(prefix="etl_dlt_")
    motor_o = conn_o = t_d = None
    estado = {"max": None, "leidas": 0}
    try:
        # ---------------------------------------------------------------- 1. metadatos
        if cfg["tipo_tarea"] != "EXTRACCION":
            raise ErrorCarga("PREPARACION", "TAREA_NO_SOPORTADA",
                             f"tipo_tarea {cfg['tipo_tarea']} no aplica a dlt: dlt mueve datos entre conexiones; un SQL_TRANSFORM "
                             "se ejecuta dentro de la BD.", "Ejecuta esta configuración con el motor actual (etl-motor).")
        origen = control.conexion(cfg["id_conexion_origen"])
        destino_cx = control.conexion(cfg["id_conexion_destino"])
        ctx.conexion_origen, ctx.conexion_destino = origen.clave, destino_cx.clave
        for cx in (origen, destino_cx):
            if not cx.activo:
                raise ErrorCarga("PREPARACION", "CNX_INACTIVA", f"La conexión {cx.clave} está inactiva.",
                                 "Actívala en etl_conexion o cambia la conexión de la configuración.")
        t_o, t_d = conexiones.tipo(origen), conexiones.tipo(destino_cx)
        es_delta = cfg["tipo_carga"].upper() in TIPOS_DELTA
        checkpoint = control.ultimo_checkpoint(cfg["id_configuracion"]) if es_delta or ":LAST_DELTA" in (cfg["query_origen"] or "").upper() else None
        res.delta_anterior = checkpoint
        sql = _select_origen(cfg, t_o, checkpoint, op, {"ID_EJECUCION": id_e, "ID_CONFIGURACION": cfg["id_configuracion"],
                                                        "FECHA_EJECUCION": dt.datetime.now().strftime("%Y-%m-%d %H:%M:%S")}, res)
        res.sql_origen = sql
        esquema = _esquema_destino(cfg, t_d, destino_cx)
        res.disposicion = "replace" if cfg["pre_truncate"] else "append"
        if cfg["tipo_carga"].upper() in ("FULL", "COMPLETA") and not cfg["pre_truncate"]:
            res.advertencias.append("carga FULL sin pre_truncate: se agrega (append) y el destino puede duplicar filas")

        # ---------------------------------------------------------------- 2. destino: ¿existe? (auto_crear_destino)
        ctx.etapa = "CONEXION_DESTINO"
        dlt_destino, formato = conexiones.destino(destino_cx)
        formato = op.formato or formato
        motor_d = conexiones.crear_motor(destino_cx)
        try:
            insp = sa.inspect(motor_d)
            nombre_tabla = _nombre_en_bd(cfg["objeto_destino"], t_d)
            existe = insp.has_table(nombre_tabla, schema=_nombre_en_bd(esquema, t_d))
            _olvidar_esquema_guardado(motor_d, insp, _nombre_en_bd(esquema, t_d), pipeline_name)
        finally:
            motor_d.dispose()
        res.tabla_destino = f"{esquema}.{cfg['objeto_destino']}"
        ctx.tabla_destino = res.tabla_destino
        if not existe:
            if not cfg["auto_crear_destino"]:
                raise ErrorCarga("ESTRUCTURA", "DESTINO_NO_EXISTE",
                                 f"La tabla destino {res.tabla_destino} no existe en {destino_cx.clave} y auto_crear_destino = false.",
                                 "Activa auto_crear_destino en la configuración (dlt la crea con los tipos del origen) o créala a mano.")

        # ---------------------------------------------------------------- 3. origen: primer lote y tipos
        ctx.etapa = "CONEXION_ORIGEN"
        motor_o = conexiones.motor_origen(origen)
        if t_o == "ORACLE":
            _sesion_oracle(motor_o)
        conn_o = motor_o.connect()
        ctx.etapa = "LECTURA_ORIGEN"
        lote = int(cfg["batch_size"] or 50000)
        cur = conn_o.execution_options(stream_results=True, yield_per=lote).exec_driver_sql(sql)
        todas = list(cur.keys())
        descripcion = cur.cursor.description if cur.cursor is not None else None
        cargar_cols = columnas_a_cargar(todas, cfg["num_columnas_resta"])
        res.columnas_omitidas = todas[len(cargar_cols):]
        if res.columnas_omitidas:
            res.advertencias.append(f"num_columnas_resta={cfg['num_columnas_resta']}: no se cargan {', '.join(res.columnas_omitidas)}")
        idx_delta = indice_delta(cfg["expresion_delta"], todas) if es_delta else None
        indices = list(range(len(cargar_cols)))
        primer = cur.fetchmany(lote)
        if not primer:
            # Sin filas nuevas: no se invoca dlt (no hay tipos que inferir ni nada que crear); el checkpoint no se mueve.
            res.advertencias.append("el origen no devolvió filas: no hubo carga")
            if res.disposicion == "replace":
                res.advertencias.append("pre_truncate no se aplicó porque no hubo filas (el destino conserva sus datos)")
            res.estado = "OK"
            return res
        tipos, hints = inferir_tipos(cargar_cols, primer, descripcion)
        sin_tipo = [c for c, h in hints.items() if h["data_type"] == "text" and not any(f[cargar_cols.index(c)] is not None for f in primer)]
        if sin_tipo:
            res.advertencias.append(f"columnas sin valores en el primer lote, creadas como texto: {', '.join(sin_tipo)}")

        def filas() -> Iterator[pa.Table]:
            bloque = primer
            while bloque:
                estado["leidas"] += len(bloque)
                if idx_delta is not None:
                    vals = [f[idx_delta] for f in bloque if f[idx_delta] is not None]
                    if vals:
                        m = max(vals)
                        estado["max"] = m if estado["max"] is None or m > estado["max"] else estado["max"]
                ctx.etapa = "NORMALIZACION"
                yield a_arrow(cargar_cols, tipos, bloque, indices)
                ctx.etapa = "LECTURA_ORIGEN"
                bloque = cur.fetchmany(lote)

        recurso = dlt.resource(filas, name=cfg["objeto_destino"], write_disposition=res.disposicion, columns=hints,
                               schema_contract={"tables": "evolve", "columns": "evolve", "data_type": "evolve"})

        # ---------------------------------------------------------------- 4. dlt: extract -> normalize -> load
        pipeline = dlt.pipeline(pipeline_name=pipeline_name, destination=dlt_destino, dataset_name=_nombre_en_bd(esquema, t_d),
                                pipelines_dir=directorio, progress=None)
        info = pipeline.run(recurso, loader_file_format=formato)
        cur.close()
        res.filas_leidas = estado["leidas"]
        tabla_dlt = pipeline.default_schema.naming.normalize_table_identifier(cfg["objeto_destino"])
        res.filas_cargadas = int(pipeline.last_trace.last_normalize_info.row_counts.get(tabla_dlt, 0)) if res.filas_leidas else 0
        res.load_id = info.loads_ids[0] if info.loads_ids else None
        if not existe:
            res.advertencias.append(f"tabla destino {res.tabla_destino} creada por dlt")

        # ---------------------------------------------------------------- 5. checkpoint
        if es_delta and cfg["expresion_delta"]:
            nuevo = estado["max"]
            if idx_delta is None and res.filas_leidas:
                conn_o.rollback()
                nuevo = conn_o.exec_driver_sql(f"SELECT MAX({cfg['expresion_delta']}) FROM ({sql}) t").scalar()
            if nuevo is not None:
                res.delta_nuevo = formatear_delta(nuevo)
        res.estado = "OK"
    except BaseException as e:  # noqa: BLE001 - también KeyboardInterrupt: la traza debe cerrarse
        err = diagnosticar(e, ctx, tipo_destino=t_d)
        res.estado, res.error = "ERROR", err.como_dict()
        res.filas_leidas = estado["leidas"]
        log.error(err.texto())
        if not isinstance(e, Exception):
            raise
    finally:
        if conn_o is not None:
            conn_o.close()
        if motor_o is not None:
            motor_o.dispose()
        if not op.directorio:
            shutil.rmtree(directorio, ignore_errors=True)
        res.segundos = round(time.perf_counter() - t0, 3)
        ok = res.estado == "OK"
        mensaje = (f"{res.filas_leidas} leídas, {res.filas_cargadas} cargadas en {res.tabla_destino} ({res.disposicion})"
                   + (f"; nuevo delta {res.delta_nuevo}" if res.delta_nuevo else "")) if ok else res.error["causa"]
        mensaje = "; ".join([mensaje] + res.advertencias)
        control.terminar(id_e, id_d, id_k, ok=ok, leidas=res.filas_leidas, cargadas=res.filas_cargadas, mensaje=mensaje,
                         codigo_error=None if ok else res.error["codigo"], etapa_error=None if ok else res.error["etapa"],
                         diagnostico=res.error, load_id=res.load_id, disposicion=res.disposicion, tabla=res.tabla_destino,
                         omitidas=res.columnas_omitidas, delta_anterior=res.delta_anterior, delta_nuevo=res.delta_nuevo,
                         advertencias=res.advertencias, sql_origen=res.sql_origen, id_configuracion=cfg["id_configuracion"])
        control.close()
    return res


def _olvidar_esquema_guardado(motor: sa.Engine, insp, dataset: str, schema_name: str) -> None:
    """dlt guarda su esquema en <dataset>._dlt_version y, si el hash no cambió, NO vuelve a mirar el destino: si un DBA
    borró la tabla o una columna, la carga falla (p. ej. "DELETE FROM fin.volumen: ORA-00942"). Al borrar el esquema
    guardado de esta configuración, dlt compara contra INFORMATION_SCHEMA en cada corrida y recrea lo que falte."""
    if not insp.has_table("_dlt_version", schema=dataset):
        return
    t = sa.Table("_dlt_version", sa.MetaData(), sa.Column("schema_name", sa.String(200)), schema=dataset)
    with motor.begin() as cn:
        cn.execute(sa.delete(t).where(t.c.schema_name == schema_name))


def _nombre_en_bd(nombre: str, tipo: str) -> str:
    """Cómo pregunta SQLAlchemy por el nombre (minúsculas = insensible a mayúsculas en Oracle)."""
    from .nombres import NamingConvention
    return NamingConvention().normalize_identifier(nombre)
