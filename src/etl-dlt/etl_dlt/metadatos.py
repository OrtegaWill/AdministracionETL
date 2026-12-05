"""Lectura de metadatos (esquema control) y escritura de trazabilidad.

La verdad del checkpoint es control.etl_checkpoint (la pantalla lo edita, decisión D5); dlt no guarda el delta.
Se registra en las tablas de control existentes (etl_ejecucion, etl_ejecucion_detalle, etl_error, etl_checkpoint)
para que el monitoreo actual vea estas cargas, y además en etl_dlt.carga con el detalle propio de dlt.
"""
from __future__ import annotations

import json
import socket
import uuid
from dataclasses import dataclass, field

import psycopg
from psycopg.rows import dict_row

from .errores import ErrorCarga

# Alias de propiedades aceptados en etl_conexion_propiedad (los mismos que usa el motor actual).
ALIAS = {
    "host": ["host", "server", "servidor", "hostname"],
    "port": ["port", "puerto"],
    "database": ["database", "db_name", "dbname", "base_datos", "catalog"],
    "user": ["user", "username", "usuario", "uid"],
    "password": ["password", "pwd", "contrasena", "clave"],
    "service_name": ["service_name", "servicio", "service"],
    "sid": ["sid"],
    "instance": ["instance", "instancia"],
}


@dataclass
class Conexion:
    id_conexion: int
    clave: str
    tipo: str
    activo: bool
    propiedades: dict[str, str] = field(default_factory=dict)

    def prop(self, nombre: str, requerida: bool = True) -> str | None:
        for alias in ALIAS.get(nombre, [nombre]):
            v = self.propiedades.get(alias)
            if v not in (None, ""):
                return v
        if requerida:
            raise ErrorCarga(
                "CONEXION", "CNX_PROPIEDAD",
                f"La conexión {self.clave} ({self.tipo}) no tiene la propiedad '{nombre}'.",
                f"Agrega en etl_conexion_propiedad alguna de: {', '.join(ALIAS.get(nombre, [nombre]))}.")
        return None


class Control:
    def __init__(self, dsn: str):
        self.dsn = dsn
        self.cn = psycopg.connect(dsn, autocommit=True, row_factory=dict_row, application_name="etl-dlt")

    def close(self):
        self.cn.close()

    def _uno(self, sql, params=()):
        return self.cn.execute(sql, params).fetchone()

    # ---------------------------------------------------------------- lectura
    def configuracion(self, id_configuracion: int | None = None, clave_entidad: str | None = None) -> dict:
        if id_configuracion is not None:
            r = self._uno("SELECT * FROM control.etl_configuracion WHERE id_configuracion = %s", (id_configuracion,))
        else:
            r = self._uno("SELECT * FROM control.etl_configuracion WHERE clave_entidad = %s ORDER BY id_configuracion LIMIT 1",
                          (clave_entidad,))
        if not r:
            raise ErrorCarga("PREPARACION", "CFG_NO_EXISTE",
                             f"No existe la configuración {id_configuracion or clave_entidad} en control.etl_configuracion.",
                             "Revisa el id_configuracion o la clave_entidad.")
        return r

    def conexion(self, id_conexion: int) -> Conexion:
        c = self._uno("SELECT * FROM control.etl_conexion WHERE id_conexion = %s", (id_conexion,))
        if not c:
            raise ErrorCarga("PREPARACION", "CNX_NO_EXISTE", f"No existe la conexión {id_conexion}.",
                             "Corrige id_conexion_origen / id_conexion_destino en la configuración.")
        props: dict[str, str] = {}
        for r in self.cn.execute("""SELECT nombre_propiedad, valor_propiedad FROM control.etl_conexion_propiedad
                                    WHERE id_conexion = %s ORDER BY id_propiedad""", (id_conexion,)):
            props[r["nombre_propiedad"].strip().lower()] = r["valor_propiedad"]
        return Conexion(c["id_conexion"], c["clave_conexion"], c["tipo_conexion"].upper(), c["activo"], props)

    def ultimo_checkpoint(self, id_configuracion: int) -> str | None:
        r = self._uno("""SELECT valor_delta FROM control.etl_checkpoint WHERE id_configuracion = %s
                         ORDER BY fecha_actualizacion DESC, id_checkpoint DESC LIMIT 1""", (id_configuracion,))
        return r["valor_delta"] if r else None

    # ---------------------------------------------------------------- trazabilidad
    def iniciar(self, cfg: dict, pipeline: str, usuario: str) -> tuple[int, int, int]:
        """Crea etl_ejecucion + etl_ejecucion_detalle + etl_dlt.carga. Devuelve (id_ejecucion, id_detalle, id_carga)."""
        e = self._uno("""INSERT INTO control.etl_ejecucion (id_corrida, id_proceso, fecha_inicio, estado, usuario_ejecucion,
                                                           host_ejecucion, observaciones)
                         VALUES (%s, %s, clock_timestamp()::timestamp, 'EN_PROCESO', %s, %s, %s) RETURNING id_ejecucion""",
                      (uuid.uuid4(), cfg["id_proceso"], usuario, socket.gethostname()[:100],
                       f"etl-dlt: {cfg['clave_entidad']}"))["id_ejecucion"]
        d = self._uno("""INSERT INTO control.etl_ejecucion_detalle (id_ejecucion, id_configuracion, fecha_inicio, estado, tipo_detalle)
                         VALUES (%s, %s, clock_timestamp()::timestamp, 'EN_PROCESO', 'EXTRACCION') RETURNING id_ejecucion_detalle""",
                      (e, cfg["id_configuracion"]))["id_ejecucion_detalle"]
        k = self._uno("""INSERT INTO etl_dlt.carga (id_configuracion, id_ejecucion, clave_entidad, pipeline, estado, tipo_carga)
                         VALUES (%s, %s, %s, %s, 'EN_PROCESO', %s) RETURNING id_carga""",
                      (cfg["id_configuracion"], e, cfg["clave_entidad"], pipeline, cfg["tipo_carga"]))["id_carga"]
        return e, d, k

    def terminar(self, id_ejecucion: int, id_detalle: int, id_carga: int, *, ok: bool, leidas: int, cargadas: int,
                 mensaje: str, codigo_error: str | None = None, etapa_error: str | None = None, diagnostico: dict | None = None,
                 load_id: str | None = None, disposicion: str | None = None, tabla: str | None = None,
                 omitidas: list[str] | None = None, delta_anterior: str | None = None, delta_nuevo: str | None = None,
                 advertencias: list[str] | None = None, sql_origen: str | None = None, id_configuracion: int | None = None):
        estado = "OK" if ok else "ERROR"
        with self.cn.transaction():
            self.cn.execute("""UPDATE control.etl_ejecucion_detalle SET estado = %s, fecha_fin = clock_timestamp()::timestamp,
                                 registros_leidos = %s, registros_insertados = %s, registros_omitidos = %s, registros_error = %s,
                                 filas_afectadas = %s, codigo_error = %s, mensaje = %s,
                                 duracion_min = round((extract(epoch FROM clock_timestamp()::timestamp - fecha_inicio) * 1000)::numeric, 2)
                               WHERE id_ejecucion_detalle = %s""",
                            (estado, leidas, cargadas, max(leidas - cargadas, 0), 0 if ok else 1, cargadas, codigo_error,
                             mensaje[:4000], id_detalle))
            if not ok:
                self.cn.execute("""INSERT INTO control.etl_error (id_ejecucion_detalle, fecha_error, origen_error, codigo_error,
                                                                  mensaje_error, detalle_error)
                                   VALUES (%s, clock_timestamp()::timestamp, %s, %s, %s, %s)""",
                                (id_detalle, (etapa_error or "CARGA")[:30], codigo_error, mensaje[:4000],
                                 json.dumps(diagnostico or {}, ensure_ascii=False, default=str)[:16000]))
            if ok and delta_nuevo is not None and id_configuracion is not None:
                self.cn.execute("""INSERT INTO control.etl_checkpoint (id_configuracion, id_ejecucion, valor_delta, fecha_actualizacion)
                                   VALUES (%s, %s, %s, clock_timestamp()::timestamp)""", (id_configuracion, id_ejecucion, delta_nuevo[:1000]))
            self.cn.execute("""UPDATE control.etl_ejecucion SET estado = %s, fecha_fin = clock_timestamp()::timestamp
                               WHERE id_ejecucion = %s""", (estado, id_ejecucion))
            self.cn.execute("""UPDATE etl_dlt.carga SET estado = %s, fecha_fin = clock_timestamp(), load_id = %s, disposicion = %s,
                                 duracion_ms = round((extract(epoch FROM clock_timestamp() - fecha_inicio) * 1000)::numeric, 2),
                                 tabla_destino = %s, filas_leidas = %s, filas_cargadas = %s, columnas_omitidas = %s,
                                 delta_anterior = %s, delta_nuevo = %s, etapa_error = %s, codigo_error = %s, mensaje = %s,
                                 diagnostico = %s, advertencias = %s, sql_origen = %s
                               WHERE id_carga = %s""",
                            (estado, load_id, disposicion, tabla, leidas, cargadas, omitidas or None, delta_anterior, delta_nuevo,
                             etapa_error, codigo_error, mensaje, json.dumps(diagnostico, ensure_ascii=False, default=str) if diagnostico else None,
                             advertencias or None, sql_origen, id_carga))
