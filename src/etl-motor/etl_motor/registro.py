"""Log en archivo (JSON por línea, rotación diaria) y en consola."""
from __future__ import annotations

import json
import logging
import logging.handlers
from pathlib import Path


class _Json(logging.Formatter):
    def format(self, r: logging.LogRecord) -> str:
        d = {"ts": self.formatTime(r, "%Y-%m-%dT%H:%M:%S"), "nivel": r.levelname, "modulo": r.name,
             "hilo": r.threadName, "mensaje": r.getMessage()}
        if r.exc_info:
            d["excepcion"] = self.formatException(r.exc_info)
        return json.dumps(d, ensure_ascii=False, default=str)


def configurar(directorio: str, nombre: str = "etl-motor", nivel: str = "INFO") -> None:
    raiz = logging.getLogger()
    if getattr(raiz, "_etl_motor", False):
        return
    raiz.setLevel(nivel)
    consola = logging.StreamHandler()
    consola.setFormatter(logging.Formatter("%(asctime)s %(levelname)-7s %(name)s: %(message)s", "%H:%M:%S"))
    raiz.addHandler(consola)
    try:
        Path(directorio).mkdir(parents=True, exist_ok=True)
        archivo = logging.handlers.TimedRotatingFileHandler(Path(directorio) / f"{nombre}.log", when="midnight",
                                                            backupCount=60, encoding="utf-8")
        archivo.setFormatter(_Json())
        raiz.addHandler(archivo)
    except OSError as e:
        raiz.warning("No se pudo abrir el log en %s: %s", directorio, e)
    raiz._etl_motor = True
    for ruidoso in ("psycopg", "urllib3"):
        logging.getLogger(ruidoso).setLevel(logging.WARNING)
