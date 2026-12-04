"""Orquestador ligero: programación cron, dependencias entre procesos y reintentos.

- La programación, los reintentos y las dependencias salen de las columnas de
  `etl_proceso` (programacion_cron, depende_de, reintentos, espera_reintento_min,
  timeout_min); lo que quede en NULL se toma de `orquestador.procesos` del YAML.
  La tabla se relee cada `intervalo_recarga_bd_seg`: un proceso nuevo con horario
  queda programado sin reiniciar nada.
- El historial y el estado se leen de las tablas existentes (etl_ejecucion,
  etl_ejecucion_detalle), las mismas que ya muestra Monitoreo en la app.
- Cada corrida es un subproceso `python -m etl_motor ejecutar`, así un fallo o
  un timeout nunca tumban al orquestador.
- Un reintento reanuda la ejecución fallida: solo repite los pasos que no
  terminaron OK (los demás conservan su resultado).
"""
from __future__ import annotations

import datetime as dt
import json
import logging
import os
import signal
import subprocess
import sys
import threading
from collections import deque
from dataclasses import dataclass, field
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from zoneinfo import ZoneInfo

from croniter import croniter

from . import configuracion as cfgmod
from .configuracion import COLUMNAS_PROGRAMACION, Configuracion, ConfigProcesoOrq, programacion_de
from .control import Control

log = logging.getLogger("etl_motor.orquestador")

SALIDA_OK, SALIDA_ERROR, SALIDA_CONFIG, SALIDA_EN_CURSO = 0, 1, 2, 3


@dataclass
class Corrida:
    popen: subprocess.Popen
    inicio: dt.datetime
    motivo: str
    salida: Path
    reanuda: int | None = None


@dataclass
class EstadoProceso:
    clave: str
    conf: ConfigProcesoOrq
    proxima: dt.datetime | None = None
    corrida: Corrida | None = None
    intento: int = 0
    reintento_en: dt.datetime | None = None
    reanudar_id: int | None = None
    esperando_desde: dt.datetime | None = None
    pendientes: deque = field(default_factory=deque)  # disparos manuales o por dependencia
    historial: deque = field(default_factory=lambda: deque(maxlen=20))

    def resumen(self) -> dict:
        return {"proceso": self.clave, "cron": self.conf.cron, "depende_de": self.conf.depende_de,
                "proxima": self.proxima.isoformat() if self.proxima else None,
                "en_curso": None if not self.corrida else {"pid": self.corrida.popen.pid, "inicio": self.corrida.inicio.isoformat(),
                                                           "motivo": self.corrida.motivo, "reanuda": self.corrida.reanuda},
                "intento": self.intento, "reintento_en": self.reintento_en.isoformat() if self.reintento_en else None,
                "esperando_dependencias_desde": self.esperando_desde.isoformat() if self.esperando_desde else None,
                "en_cola": list(self.pendientes), "historial": list(self.historial)}


class Orquestador:
    def __init__(self, cfg: Configuracion):
        self.cfg = cfg
        self.zona = ZoneInfo(cfg.orquestador.zona_horaria)
        self.control = Control(cfg.control)
        self.estados: dict[str, EstadoProceso] = {}
        self._lock = threading.RLock()
        self._fin = threading.Event()
        self._mtime = cfg.ruta.stat().st_mtime if cfg.ruta else None
        self._ultima_bd: dt.datetime | None = None
        self._programacion: dict[str, ConfigProcesoOrq] = {}
        self.dir_corridas = Path(cfg.motor.directorio_logs) / "corridas"
        self.dir_corridas.mkdir(parents=True, exist_ok=True)
        self._aplicar_config(cfg)

    # ------------------------------------------------------------------ configuración
    def ahora(self) -> dt.datetime:
        return dt.datetime.now(self.zona)

    def _leer_programacion(self, cfg: Configuracion) -> dict[str, ConfigProcesoOrq]:
        """Procesos activos de etl_proceso con su programación efectiva (BD sobre YAML)."""
        confs: dict[str, ConfigProcesoOrq] = {}
        for p in self.control.procesos_activos():
            clave = p["clave_proceso"]
            try:
                conf = programacion_de(p, cfg.orquestador.procesos)
            except Exception as e:
                log.error("%s: se ignora su programación: %s", clave, e)
                continue
            if (conf.cron or conf.depende_de or clave in cfg.orquestador.procesos
                    or any(p.get(col) is not None for col in COLUMNAS_PROGRAMACION)):
                confs[clave] = conf
        return confs

    def _aplicar_config(self, cfg: Configuracion, programacion: dict[str, ConfigProcesoOrq] | None = None):
        if programacion is None:
            try:
                programacion = self._leer_programacion(cfg)
                self._ultima_bd = self.ahora()
            except Exception as e:
                log.error("No se pudo leer la programación de etl_proceso (se usa solo el YAML): %s", e)
                programacion = {k: v for k, v in cfg.orquestador.procesos.items()}
        with self._lock:
            self.cfg = cfg
            self._programacion = programacion
            for clave, conf in programacion.items():
                est = self.estados.get(clave)
                if est is None:
                    est = self.estados[clave] = EstadoProceso(clave, conf)
                    cambio_cron = True
                else:
                    cambio_cron = est.conf.cron != conf.cron or est.conf.activo != conf.activo
                est.conf = conf
                if cambio_cron or (est.proxima is None and conf.cron):
                    est.proxima = self._siguiente(conf.cron) if conf.cron and conf.activo else None
            for clave in list(self.estados):
                est = self.estados[clave]
                if clave not in programacion and not est.corrida and not est.pendientes and not est.reintento_en:
                    del self.estados[clave]
            log.info("Programación cargada: %s", {k: (v.conf.cron, v.conf.depende_de, v.proxima.isoformat() if v.proxima else None)
                                                  for k, v in self.estados.items()})

    def recargar_bd(self) -> None:
        """Relee etl_proceso; si falla, conserva la programación vigente."""
        try:
            programacion = self._leer_programacion(self.cfg)
        except Exception as e:
            log.error("No se pudo releer etl_proceso (se conserva la programación vigente): %s", e)
            return
        finally:
            self._ultima_bd = self.ahora()
        if {k: dataclasses_tuple(v) for k, v in programacion.items()} != {k: dataclasses_tuple(v) for k, v in self._programacion.items()}:
            self._aplicar_config(self.cfg, programacion)

    def recargar(self) -> None:
        cfg = cfgmod.cargar(self.cfg.ruta)
        self._mtime = cfg.ruta.stat().st_mtime
        self._aplicar_config(cfg)

    def _siguiente(self, cron: str, base: dt.datetime | None = None) -> dt.datetime:
        return croniter(cron, base or self.ahora()).get_next(dt.datetime)

    # ------------------------------------------------------------------ API pública
    def disparar(self, clave: str, motivo: str = "manual", entidades: list[str] | None = None, reanudar: int | None = None) -> dict:
        p = self.control.proceso(clave)  # valida que exista
        with self._lock:
            est = self.estados.get(clave)
            if est is None:
                try:
                    conf = programacion_de(p, self.cfg.orquestador.procesos)
                except Exception:
                    conf = ConfigProcesoOrq()
                est = self.estados[clave] = EstadoProceso(clave, conf)
            est.pendientes.append({"motivo": motivo, "entidades": entidades, "reanudar": reanudar})
            return {"encolado": True, "proceso": clave, "en_cola": len(est.pendientes)}

    def estado(self) -> list[dict]:
        with self._lock:
            salida = []
            for est in self.estados.values():
                r = est.resumen()
                try:
                    p = self.control.proceso(est.clave)
                    ult = self.control.ultimas_ejecuciones(p["id_proceso"], 1)
                    r["ultima_ejecucion"] = {k: str(v) if v is not None else None for k, v in ult[0].items()} if ult else None
                    r["activo_en_bd"] = p["activo"]
                except Exception as e:
                    r["error_bd"] = str(e)
                salida.append(r)
            return salida

    # ------------------------------------------------------------------ ciclo principal
    def correr(self):
        signal.signal(signal.SIGTERM, lambda *a: self._fin.set())
        if self.cfg.orquestador.api.habilitada:
            ApiOrquestador(self).iniciar()
        log.info("Orquestador iniciado (zona %s, revisión cada %ss)", self.zona, self.cfg.orquestador.intervalo_revision_seg)
        try:
            while not self._fin.is_set():
                try:
                    self.tick()
                except Exception:
                    log.exception("Error en el ciclo del orquestador")
                self._fin.wait(self.cfg.orquestador.intervalo_revision_seg)
        except KeyboardInterrupt:
            pass
        finally:
            log.info("Deteniendo orquestador; esperando corridas en curso...")
            for est in self.estados.values():
                if est.corrida:
                    est.corrida.popen.terminate()
            self.control.close()

    def tick(self):
        if self.cfg.ruta and self.cfg.ruta.exists() and self.cfg.ruta.stat().st_mtime != self._mtime:
            try:
                self.recargar()
            except Exception as e:
                log.error("No se recargó el YAML (se conserva la configuración anterior): %s", e)
                self._mtime = self.cfg.ruta.stat().st_mtime
        ahora = self.ahora()
        if self._ultima_bd is None or (ahora - self._ultima_bd).total_seconds() >= self.cfg.orquestador.intervalo_recarga_bd_seg:
            self.recargar_bd()
        with self._lock:
            for est in list(self.estados.values()):
                if est.corrida:
                    self._revisar_corrida(est, ahora)
            en_curso = sum(1 for e in self.estados.values() if e.corrida)
            for est in list(self.estados.values()):
                if en_curso >= self.cfg.orquestador.max_procesos_simultaneos:
                    break
                if est.corrida or not est.conf.activo:
                    continue
                if self._decidir(est, ahora):
                    en_curso += 1

    def _decidir(self, est: EstadoProceso, ahora: dt.datetime) -> bool:
        if est.reintento_en and ahora >= est.reintento_en:
            est.reintento_en = None
            return self._lanzar(est, f"reintento {est.intento}/{est.conf.reintentos}", reanudar=est.reanudar_id)
        if est.pendientes:
            d = est.pendientes.popleft()
            return self._lanzar(est, d["motivo"], entidades=d["entidades"], reanudar=d["reanudar"])
        if est.proxima and ahora >= est.proxima:
            if est.conf.depende_de:
                ventana = est.proxima.replace(hour=0, minute=0, second=0, microsecond=0)
                faltan = [d for d in est.conf.depende_de if not self.control.ok_desde(d, ventana)]
                if faltan:
                    est.esperando_desde = est.esperando_desde or ahora
                    if ahora - est.esperando_desde > dt.timedelta(minutes=est.conf.espera_dependencias_max_min):
                        log.error("%s: se canceló la corrida de %s porque %s no terminaron OK a tiempo", est.clave,
                                  est.proxima, faltan)
                        est.historial.append({"fecha": ahora.isoformat(), "resultado": "OMITIDO", "detalle": f"dependencias sin OK: {faltan}"})
                        est.esperando_desde = None
                        est.proxima = self._siguiente(est.conf.cron, ahora)
                    return False
                est.esperando_desde = None
            programada = est.proxima
            est.proxima = self._siguiente(est.conf.cron, ahora)
            est.intento = 0
            return self._lanzar(est, f"programado {programada:%Y-%m-%d %H:%M}")
        return False

    def _comando(self, clave: str, entidades, reanudar) -> list[str]:
        base = self.cfg.orquestador.comando_motor or [sys.executable, "-m", "etl_motor"]
        cmd = list(base) + (["--config", str(self.cfg.ruta)] if self.cfg.ruta else []) + ["ejecutar", "--proceso", clave, "--json"]
        if entidades:
            cmd += ["--entidades", ",".join(entidades)]
        if reanudar:
            cmd += ["--reanudar", str(reanudar)]
        return cmd

    def _lanzar(self, est: EstadoProceso, motivo: str, entidades=None, reanudar=None) -> bool:
        if self.control.proceso_en_ejecucion(est.clave):
            log.warning("%s ya corre en otra sesión; se omite el disparo (%s)", est.clave, motivo)
            est.historial.append({"fecha": self.ahora().isoformat(), "resultado": "OMITIDO", "detalle": f"{motivo}: ya en ejecución"})
            return False
        ahora = self.ahora()
        salida = self.dir_corridas / f"{est.clave}-{ahora:%Y%m%d-%H%M%S}.log"
        cmd = self._comando(est.clave, entidades, reanudar)
        log.info("Lanza %s (%s): %s", est.clave, motivo, " ".join(cmd))
        fh = open(salida, "w", encoding="utf-8")
        env = {**os.environ, "PYTHONUNBUFFERED": "1"}
        popen = subprocess.Popen(cmd, stdout=fh, stderr=subprocess.STDOUT, env=env,
                                 cwd=str(Path(__file__).resolve().parent.parent))
        fh.close()
        est.corrida = Corrida(popen, ahora, motivo, salida, reanudar)
        return True

    def _revisar_corrida(self, est: EstadoProceso, ahora: dt.datetime):
        c = est.corrida
        codigo = c.popen.poll()
        if codigo is None:
            if est.conf.timeout_min and ahora - c.inicio > dt.timedelta(minutes=est.conf.timeout_min):
                log.error("%s superó el timeout de %s min; se detiene", est.clave, est.conf.timeout_min)
                c.popen.terminate()
                try:
                    c.popen.wait(30)
                except subprocess.TimeoutExpired:
                    c.popen.kill()
                codigo = SALIDA_ERROR
            else:
                return
        resultado = _leer_resultado(c.salida)
        est.corrida = None
        estado = resultado.get("estado") or {SALIDA_OK: "OK", SALIDA_EN_CURSO: "OMITIDO", SALIDA_CONFIG: "ERROR_CONFIG"}.get(codigo, "ERROR")
        est.historial.append({"fecha": ahora.isoformat(), "motivo": c.motivo, "resultado": estado, "codigo_salida": codigo,
                              "id_ejecucion": resultado.get("id_ejecucion"), "mensaje": resultado.get("mensaje"),
                              "log": str(c.salida)})
        log.info("%s terminó: %s (código %s, ejecución %s)", est.clave, estado, codigo, resultado.get("id_ejecucion"))
        if estado == "OK":
            est.intento, est.reanudar_id = 0, None
            for otro in self.estados.values():  # disparo por dependencia (procesos sin cron)
                if est.clave in otro.conf.depende_de and not otro.conf.cron and otro.conf.activo:
                    otro.pendientes.append({"motivo": f"dependencia {est.clave} OK", "entidades": None, "reanudar": None})
        elif estado in ("ERROR", "ERROR_CONFIG"):
            reintentable, causas = _es_reintentable(resultado)
            est.historial[-1]["reintentable"] = reintentable
            est.historial[-1]["causas"] = causas
            if estado == "ERROR" and not reintentable:
                log.error("%s: no se reintenta porque la causa no es transitoria (fallaría igual): %s", est.clave, " | ".join(causas))
                est.intento, est.reanudar_id = 0, None
            elif estado == "ERROR" and est.intento < est.conf.reintentos:
                est.intento += 1
                espera = est.conf.espera_reintento_min * (est.conf.factor_espera ** (est.intento - 1))
                est.reintento_en = ahora + dt.timedelta(minutes=espera)
                est.reanudar_id = resultado.get("id_ejecucion") or est.reanudar_id
                log.warning("%s: reintento %s/%s programado a las %s (reanuda ejecución %s)", est.clave, est.intento,
                            est.conf.reintentos, est.reintento_en.strftime("%H:%M:%S"), est.reanudar_id)
            else:
                log.error("%s: sin más reintentos (%s)", est.clave, estado)
                est.intento, est.reanudar_id = 0, None


def dataclasses_tuple(c: ConfigProcesoOrq) -> tuple:
    return (c.cron, c.reintentos, c.espera_reintento_min, c.factor_espera, c.timeout_min, tuple(c.depende_de),
            c.espera_dependencias_max_min, c.activo)


def _es_reintentable(resultado: dict) -> tuple[bool, list[str]]:
    """Reintenta solo si todos los pasos fallidos tienen un diagnóstico reintentable (red, servidor, timeout, bloqueo).

    Sin diagnóstico (p. ej. el motor murió o lo detuvo el timeout) se asume reintentable."""
    fallidos = [p for p in resultado.get("pasos") or [] if p.get("estado") == "ERROR"]
    causas, reintentable = [], True
    for p in fallidos:
        d = p.get("diagnostico") or {}
        if d:
            causas.append(f"{p.get('clave_entidad')}: [{d.get('categoria')}] {d.get('causa')}")
            reintentable = reintentable and bool(d.get("reintentable"))
    return reintentable, causas


def _leer_resultado(ruta: Path) -> dict:
    try:
        for linea in reversed(ruta.read_text(encoding="utf-8", errors="replace").splitlines()):
            if linea.startswith("RESULTADO "):
                return json.loads(linea[len("RESULTADO "):])
    except Exception as e:
        log.warning("No se pudo leer el resultado de %s: %s", ruta, e)
    return {}


class ApiOrquestador:
    """API HTTP mínima (sin autenticación, W1). Escucha en 127.0.0.1 por defecto."""

    def __init__(self, orq: Orquestador):
        self.orq = orq

    def iniciar(self):
        orq = self.orq

        class H(BaseHTTPRequestHandler):
            def log_message(self, fmt, *args):
                log.debug("api: " + fmt, *args)

            def _json(self, codigo, cuerpo):
                datos = json.dumps(cuerpo, ensure_ascii=False, default=str).encode()
                self.send_response(codigo)
                self.send_header("Content-Type", "application/json; charset=utf-8")
                self.send_header("Content-Length", str(len(datos)))
                self.send_header("Access-Control-Allow-Origin", "*")
                self.end_headers()
                self.wfile.write(datos)

            def do_GET(self):
                if self.path == "/salud":
                    return self._json(200, {"ok": True, "hora": orq.ahora().isoformat()})
                if self.path == "/procesos":
                    return self._json(200, orq.estado())
                self._json(404, {"error": "ruta no encontrada"})

            def do_POST(self):
                partes = [p for p in self.path.split("?")[0].split("/") if p]
                try:
                    if partes == ["recargar"]:
                        orq.recargar()
                        return self._json(200, {"recargado": True})
                    if len(partes) == 3 and partes[0] == "procesos" and partes[2] == "ejecutar":
                        q = dict(x.split("=", 1) for x in (self.path.split("?", 1)[1].split("&") if "?" in self.path else []) if "=" in x)
                        ent = q.get("entidades")
                        return self._json(202, orq.disparar(partes[1], "manual (API)", ent.split(",") if ent else None))
                    if len(partes) == 4 and partes[0] == "procesos" and partes[2] == "reanudar":
                        return self._json(202, orq.disparar(partes[1], f"reanudar {partes[3]} (API)", reanudar=int(partes[3])))
                    self._json(404, {"error": "ruta no encontrada"})
                except Exception as e:
                    self._json(400, {"error": str(e)})

        api = self.orq.cfg.orquestador.api
        srv = ThreadingHTTPServer((api.host, api.puerto), H)
        threading.Thread(target=srv.serve_forever, name="api", daemon=True).start()
        log.info("API del orquestador en http://%s:%s", api.host, api.puerto)
