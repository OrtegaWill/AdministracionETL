"""Monitor de bloqueos para destinos PostgreSQL.

Mientras una carga escribe, un hilo consulta pg_blocking_pids() del backend que
carga y, si otra sesión lo bloquea, deja la evidencia en control.etl_bloqueo_log
(tabla existente). Cada bloqueador se registra una sola vez por carga.
"""
from __future__ import annotations

import logging
import threading

log = logging.getLogger("etl_motor.bloqueos")

_SQL = """
SELECT w.pid AS pid_bloqueado, a.pid AS pid_bloqueador, a.usename AS usuario_bloqueador,
       a.application_name AS aplicacion_bloqueadora, a.client_addr AS ip_bloqueador, a.state AS estado_bloqueador,
       a.xact_start AS inicio_transaccion, now() - a.xact_start AS tiempo_transaccion,
       w.query AS consulta_bloqueada, a.query AS consulta_bloqueadora,
       w.wait_event_type, w.wait_event
FROM pg_stat_activity w
CROSS JOIN LATERAL unnest(pg_blocking_pids(w.pid)) AS b(pid)
JOIN pg_stat_activity a ON a.pid = b.pid
WHERE w.pid = %s
"""


class MonitorBloqueos:
    def __init__(self, conectar, pid: int, control, id_corrida: str, tabla: str, intervalo: float):
        self._conectar = conectar  # callable que abre una conexión nueva al destino
        self.pid = pid
        self.control = control
        self.id_corrida = id_corrida
        self.tabla = tabla
        self.intervalo = intervalo
        self.operacion = "CARGA"
        self._vistos: set[int] = set()
        self._fin = threading.Event()
        self._hilo = threading.Thread(target=self._correr, name=f"bloqueos-{pid}", daemon=True)
        self.detectados = 0

    def __enter__(self):
        if self.intervalo and self.intervalo > 0:
            self._hilo.start()
        return self

    def __exit__(self, *exc):
        self._fin.set()
        if self._hilo.is_alive():
            self._hilo.join(timeout=5)

    def _correr(self):
        try:
            conn = self._conectar()
            conn.autocommit = True
        except Exception as e:  # el monitor nunca debe tumbar la carga
            log.warning("No se pudo abrir la conexión del monitor de bloqueos: %s", e)
            return
        try:
            while not self._fin.wait(self.intervalo):
                try:
                    with conn.cursor() as cur:
                        cur.execute(_SQL, (self.pid,))
                        cols = [d[0] for d in cur.description]
                        for fila in cur.fetchall():
                            b = dict(zip(cols, fila))
                            if b["pid_bloqueador"] in self._vistos:
                                continue
                            self._vistos.add(b["pid_bloqueador"])
                            b.update(id_corrida=self.id_corrida, tabla_destino=self.tabla[:255], operacion=self.operacion[:30],
                                     ip_bloqueador=str(b["ip_bloqueador"]) if b["ip_bloqueador"] else None)
                            self.control.registrar_bloqueo(b)
                            self.detectados += 1
                            log.warning("Bloqueo detectado en %s: pid %s bloqueado por pid %s (%s, %s)", self.tabla,
                                        self.pid, b["pid_bloqueador"], b["usuario_bloqueador"], b["aplicacion_bloqueadora"])
                except Exception as e:
                    log.debug("Monitor de bloqueos: %s", e)
        finally:
            conn.close()
