"""Acceso a la BD de control (PostgreSQL, esquema `control`).

Lee metadatos y escribe la trazabilidad SOLO en las tablas que ya existen:
etl_ejecucion, etl_ejecucion_detalle, etl_error, etl_checkpoint, etl_notificacion
y etl_bloqueo_log. No crea tablas, vistas, funciones ni secuencias.
"""
from __future__ import annotations

import socket
import threading
import uuid
from dataclasses import dataclass, field
from typing import Any

import psycopg
from psycopg.rows import dict_row

from .configuracion import ConfigControl
from .errores import ErrorConfiguracion


@dataclass
class Conexion:
    id_conexion: int
    clave_conexion: str
    tipo_conexion: str
    activo: bool
    propiedades: dict[str, str]
    duplicadas: list[str] = field(default_factory=list)


class Control:
    """Una conexión autocommit a la BD de control, segura entre hilos (serializada)."""

    def __init__(self, cfg: ConfigControl):
        self.cfg = cfg
        self.conn = psycopg.connect(**cfg.kwargs(), autocommit=True, row_factory=dict_row)
        self._lock = threading.RLock()

    def close(self):
        self.conn.close()

    def _q(self, sql: str, params: Any = None) -> list[dict]:
        with self._lock, self.conn.cursor() as cur:
            cur.execute(sql, params)
            return cur.fetchall() if cur.description else []

    def _uno(self, sql: str, params: Any = None) -> dict | None:
        filas = self._q(sql, params)
        return filas[0] if filas else None

    # ------------------------------------------------------------------ metadatos
    def proceso(self, clave_proceso: str) -> dict:
        p = self._uno("SELECT * FROM control.etl_proceso WHERE clave_proceso = %s", (clave_proceso,))
        if not p:
            raise ErrorConfiguracion(f"No existe el proceso {clave_proceso}.", codigo="PRC_NO_EXISTE")
        return p

    def clave_proceso(self, id_proceso: int) -> str:
        r = self._uno("SELECT clave_proceso FROM control.etl_proceso WHERE id_proceso = %s", (id_proceso,))
        return r["clave_proceso"] if r else ""

    def procesos_activos(self) -> list[dict]:
        return self._q("SELECT * FROM control.etl_proceso WHERE activo ORDER BY clave_proceso")

    def configuraciones(self, id_proceso: int, entidades: list[str] | None = None, incluir_inactivas: bool = False) -> list[dict]:
        sql = "SELECT * FROM control.etl_configuracion WHERE id_proceso = %s"
        params: list[Any] = [id_proceso]
        if not incluir_inactivas:
            sql += " AND activo"
        if entidades:
            sql += " AND clave_entidad = ANY(%s)"
            params.append(entidades)
        return self._q(sql + " ORDER BY orden_ejecucion, id_configuracion", params)

    def configuracion(self, id_configuracion: int) -> dict:
        c = self._uno("SELECT * FROM control.etl_configuracion WHERE id_configuracion = %s", (id_configuracion,))
        if not c:
            raise ErrorConfiguracion(f"No existe la configuración {id_configuracion}.", codigo="CFG_NO_EXISTE")
        return c

    def conexion(self, id_conexion: int) -> Conexion:
        c = self._uno("SELECT * FROM control.etl_conexion WHERE id_conexion = %s", (id_conexion,))
        if not c:
            raise ErrorConfiguracion(f"No existe la conexión {id_conexion}.", codigo="CNX_NO_EXISTE")
        props: dict[str, str] = {}
        duplicadas = []
        for r in self._q("""SELECT nombre_propiedad, valor_propiedad FROM control.etl_conexion_propiedad
                            WHERE id_conexion = %s ORDER BY id_propiedad""", (id_conexion,)):
            k = r["nombre_propiedad"].strip().lower()
            if k in props:
                duplicadas.append(k)
            props[k] = r["valor_propiedad"]  # la última gana; se informa como advertencia
        return Conexion(c["id_conexion"], c["clave_conexion"], c["tipo_conexion"], c["activo"], props, duplicadas)

    def conexion_por_clave(self, clave: str) -> Conexion:
        c = self._uno("SELECT id_conexion FROM control.etl_conexion WHERE clave_conexion = %s", (clave,))
        if not c:
            raise ErrorConfiguracion(f"No existe la conexión {clave}.", codigo="CNX_NO_EXISTE")
        return self.conexion(c["id_conexion"])

    def procedimientos(self, id_configuracion: int) -> list[dict]:
        return self._q("""SELECT * FROM control.etl_configuracion_procedure
                          WHERE id_configuracion = %s AND activo ORDER BY orden_ejecucion""", (id_configuracion,))

    def ultimo_checkpoint(self, id_configuracion: int) -> str | None:
        # D5: el vigente es el más reciente (fecha_actualizacion y luego id).
        r = self._uno("""SELECT valor_delta FROM control.etl_checkpoint WHERE id_configuracion = %s
                         ORDER BY fecha_actualizacion DESC, id_checkpoint DESC LIMIT 1""", (id_configuracion,))
        return r["valor_delta"] if r else None

    def correos(self, id_proceso: int) -> list[dict]:
        return self._q("""SELECT correo, tipo FROM control.etl_proceso_correo WHERE id_proceso = %s AND activo
                          ORDER BY tipo DESC, id_proceso_correo""", (id_proceso,))

    # ------------------------------------------------------------------ bloqueo de concurrencia
    def intentar_bloqueo_proceso(self, clave_proceso: str) -> bool:
        """Advisory lock de sesión: no crea objetos y se libera solo si el proceso muere."""
        r = self._uno("SELECT pg_try_advisory_lock(hashtextextended(%s, 0)) AS ok", ("etl_motor:" + clave_proceso,))
        return bool(r["ok"])

    def liberar_bloqueo_proceso(self, clave_proceso: str) -> None:
        self._q("SELECT pg_advisory_unlock(hashtextextended(%s, 0))", ("etl_motor:" + clave_proceso,))

    def proceso_en_ejecucion(self, clave_proceso: str) -> bool:
        """True si otro motor tiene tomado el advisory lock del proceso."""
        if self.intentar_bloqueo_proceso(clave_proceso):
            self.liberar_bloqueo_proceso(clave_proceso)
            return False
        return True

    # ------------------------------------------------------------------ trazabilidad
    def cerrar_huerfanas(self, id_proceso: int, usuario: str) -> int:
        filas = self._q("""UPDATE control.etl_ejecucion SET estado = 'ERROR', fecha_fin = clock_timestamp()::timestamp,
                             observaciones = coalesce(observaciones || ' | ', '') || 'Cerrada por etl-motor: la corrida anterior terminó sin finalizar'
                           WHERE id_proceso = %s AND estado = 'EN_PROCESO' AND usuario_ejecucion = %s
                           RETURNING id_ejecucion""", (id_proceso, usuario))
        self._q("""UPDATE control.etl_ejecucion_detalle d SET estado = 'ERROR', fecha_fin = clock_timestamp()::timestamp,
                     mensaje = coalesce(mensaje || ' | ', '') || 'Interrumpido'
                   WHERE d.estado = 'EN_PROCESO' AND d.id_ejecucion = ANY(%s)""", ([f["id_ejecucion"] for f in filas],))
        return len(filas)

    def iniciar_ejecucion(self, id_proceso: int, usuario: str, observaciones: str | None) -> tuple[int, uuid.UUID]:
        corrida = uuid.uuid4()
        r = self._uno("""INSERT INTO control.etl_ejecucion (id_corrida, id_proceso, fecha_inicio, estado, usuario_ejecucion, host_ejecucion, observaciones)
                         VALUES (%s, %s, clock_timestamp()::timestamp, 'EN_PROCESO', %s, %s, %s) RETURNING id_ejecucion""",
                      (corrida, id_proceso, usuario, socket.gethostname()[:100], observaciones))
        return r["id_ejecucion"], corrida

    def ejecucion(self, id_ejecucion: int) -> dict:
        r = self._uno("SELECT * FROM control.etl_ejecucion WHERE id_ejecucion = %s", (id_ejecucion,))
        if not r:
            raise ErrorConfiguracion(f"No existe la ejecución {id_ejecucion}.", codigo="EJE_NO_EXISTE")
        return r

    def finalizar_ejecucion(self, id_ejecucion: int, estado: str, observaciones: str | None = None) -> None:
        self._q("""UPDATE control.etl_ejecucion SET estado = %s, fecha_fin = clock_timestamp()::timestamp,
                     observaciones = CASE WHEN %s::text IS NULL THEN observaciones ELSE coalesce(observaciones || ' | ', '') || %s END
                   WHERE id_ejecucion = %s""", (estado, observaciones, observaciones, id_ejecucion))

    def configuraciones_completadas(self, id_ejecucion: int) -> set[int]:
        """Configuraciones que terminaron OK sin ningún detalle en ERROR (para reanudar)."""
        filas = self._q("""SELECT id_configuracion FROM control.etl_ejecucion_detalle WHERE id_ejecucion = %s
                           GROUP BY id_configuracion
                           HAVING bool_or(estado = 'OK' AND tipo_detalle IN ('EXTRACCION','SQL_TRANSFORM'))
                              AND NOT bool_or(estado <> 'OK')""", (id_ejecucion,))
        return {f["id_configuracion"] for f in filas}

    def ahora(self):
        return self._uno("SELECT clock_timestamp()::timestamp AS t")["t"]

    def iniciar_detalle(self, id_ejecucion: int, id_configuracion: int, tipo: str, mensaje: str | None = None, inicio=None) -> int:
        r = self._uno("""INSERT INTO control.etl_ejecucion_detalle (id_ejecucion, id_configuracion, fecha_inicio, estado, tipo_detalle, mensaje)
                         VALUES (%s, %s, coalesce(%s, clock_timestamp()::timestamp), 'EN_PROCESO', %s, %s) RETURNING id_ejecucion_detalle""",
                      (id_ejecucion, id_configuracion, inicio, tipo, mensaje))
        return r["id_ejecucion_detalle"]

    def finalizar_detalle(self, id_detalle: int, estado: str, *, leidos=0, insertados=0, actualizados=0, omitidos=0,
                          sin_cambios=None, error=0, afectadas=None, codigo_error=None, mensaje=None) -> None:
        self._q("""UPDATE control.etl_ejecucion_detalle SET estado = %s, fecha_fin = clock_timestamp()::timestamp,
                     registros_leidos = %s, registros_insertados = %s, registros_actualizados = %s, registros_omitidos = %s,
                     registros_sin_cambios = %s, registros_error = %s, filas_afectadas = %s, codigo_error = %s, mensaje = %s,
                     duracion_min = round((extract(epoch FROM clock_timestamp()::timestamp - fecha_inicio) * 1000)::numeric, 2)
                   WHERE id_ejecucion_detalle = %s""",
                (estado, leidos, insertados, actualizados, omitidos, sin_cambios, error, afectadas, codigo_error,
                 mensaje, id_detalle))

    def max_detalle(self, id_ejecucion: int) -> int:
        r = self._uno("SELECT coalesce(max(id_ejecucion_detalle), 0) AS m FROM control.etl_ejecucion_detalle WHERE id_ejecucion = %s",
                      (id_ejecucion,))
        return r["m"]

    def detalles_desde(self, id_ejecucion: int, id_configuracion: int, desde_id: int) -> list[dict]:
        return self._q("""SELECT * FROM control.etl_ejecucion_detalle WHERE id_ejecucion = %s AND id_configuracion = %s
                          AND id_ejecucion_detalle > %s ORDER BY id_ejecucion_detalle""", (id_ejecucion, id_configuracion, desde_id))

    def registrar_error(self, id_detalle: int, origen: str, codigo: str | None, mensaje: str, detalle: str | None) -> None:
        self._q("""INSERT INTO control.etl_error (id_ejecucion_detalle, fecha_error, origen_error, codigo_error, mensaje_error, detalle_error)
                   VALUES (%s, clock_timestamp()::timestamp, %s, %s, %s, %s)""",
                (id_detalle, origen[:30], (codigo or "")[:100] or None, mensaje, detalle))

    def guardar_checkpoint(self, id_configuracion: int, id_ejecucion: int, valor: str) -> None:
        self._q("""INSERT INTO control.etl_checkpoint (id_configuracion, id_ejecucion, valor_delta, fecha_actualizacion)
                   VALUES (%s, %s, %s, clock_timestamp()::timestamp)""", (id_configuracion, id_ejecucion, valor[:1000]))

    def encolar_notificacion(self, id_ejecucion: int, destinatarios: str, asunto: str) -> None:
        self._q("""INSERT INTO control.etl_notificacion (id_ejecucion, tipo_notificacion, estado, destinatarios, asunto)
                   VALUES (%s, 'EMAIL', 'PENDIENTE', %s, %s)""", (id_ejecucion, destinatarios, asunto))

    def notificaciones_pendientes(self, limite: int = 50) -> list[dict]:
        return self._q("""SELECT n.*, e.id_proceso, e.id_corrida, e.estado AS estado_ejecucion, e.fecha_inicio, e.fecha_fin,
                                 p.clave_proceso, p.nombre AS nombre_proceso
                          FROM control.etl_notificacion n
                          JOIN control.etl_ejecucion e ON e.id_ejecucion = n.id_ejecucion
                          JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso
                          WHERE n.estado = 'PENDIENTE' ORDER BY n.id_notificacion LIMIT %s""", (limite,))

    def marcar_notificacion(self, id_notificacion: int, estado: str, error: str | None = None) -> None:
        self._q("""UPDATE control.etl_notificacion SET estado = %s, mensaje_error = %s,
                     fecha_envio = CASE WHEN %s = 'ENVIADO' THEN now()::timestamp ELSE fecha_envio END
                   WHERE id_notificacion = %s""", (estado, error, estado, id_notificacion))

    def resumen_ejecucion(self, id_ejecucion: int) -> list[dict]:
        return self._q("""SELECT d.*, c.clave_entidad,
                                 (SELECT string_agg(coalesce(e.codigo_error,'') || ': ' || coalesce(e.mensaje_error,''), E'\n')
                                  FROM control.etl_error e WHERE e.id_ejecucion_detalle = d.id_ejecucion_detalle) AS errores
                          FROM control.etl_ejecucion_detalle d
                          LEFT JOIN control.etl_configuracion c ON c.id_configuracion = d.id_configuracion
                          WHERE d.id_ejecucion = %s ORDER BY d.id_ejecucion_detalle""", (id_ejecucion,))

    def ultimas_ejecuciones(self, id_proceso: int, limite: int = 1) -> list[dict]:
        return self._q("""SELECT * FROM control.etl_ejecucion WHERE id_proceso = %s
                          ORDER BY fecha_inicio DESC, id_ejecucion DESC LIMIT %s""", (id_proceso, limite))

    def ok_desde(self, clave_proceso: str, desde) -> bool:
        r = self._uno("""SELECT 1 AS x FROM control.etl_ejecucion e JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso
                         WHERE p.clave_proceso = %s AND e.estado = 'OK' AND e.fecha_fin >= %s LIMIT 1""", (clave_proceso, desde))
        return r is not None

    def registrar_bloqueo(self, b: dict) -> None:
        self._q("""INSERT INTO control.etl_bloqueo_log (id_corrida, tabla_destino, operacion, pid_bloqueado, pid_bloqueador,
                     usuario_bloqueador, aplicacion_bloqueadora, ip_bloqueador, estado_bloqueador, inicio_transaccion,
                     tiempo_transaccion, consulta_bloqueada, consulta_bloqueadora, wait_event_type, wait_event)
                   VALUES (%(id_corrida)s, %(tabla_destino)s, %(operacion)s, %(pid_bloqueado)s, %(pid_bloqueador)s,
                     %(usuario_bloqueador)s, %(aplicacion_bloqueadora)s, %(ip_bloqueador)s, %(estado_bloqueador)s,
                     %(inicio_transaccion)s, %(tiempo_transaccion)s, %(consulta_bloqueada)s, %(consulta_bloqueadora)s,
                     %(wait_event_type)s, %(wait_event)s)""", b)
