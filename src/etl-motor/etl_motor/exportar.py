"""Foto de los metadatos para Airflow y cupos (pools) por conexión.

La guía de Airflow pide no consultar bases de datos al parsear DAGs. Con cientos de
procesos, la fábrica lee esta foto (un JSON) en vez de consultar el esquema control en
cada parseo; un timer de systemd la regenera cada minuto.

Cupos por conexión: cada configuración ocupa un lugar del pool de su conexión de
ORIGEN (`etl_cx_<clave_conexion>`). El tamaño sale de la propiedad `max_paralelo` de
esa conexión en `etl_conexion_propiedad` (fila normal de una tabla existente); si no
está, `motor.max_paralelo_por_conexion` del YAML (4 por omisión).
"""
from __future__ import annotations

import dataclasses
import datetime as dt
import json
import logging
import os
import re
import tempfile
from pathlib import Path

from .configuracion import Configuracion, programacion_de
from .control import Control

log = logging.getLogger("etl_motor.exportar")

VERSION = 1


def nombre_pool(clave_conexion: str) -> str:
    return "etl_cx_" + re.sub(r"[^a-zA-Z0-9_.-]", "_", clave_conexion).lower()


def cupo(propiedades: dict[str, str], por_omision: int) -> int:
    v = propiedades.get("max_paralelo")
    try:
        n = int(str(v).strip()) if v not in (None, "") else por_omision
    except ValueError:
        log.warning("max_paralelo = %r no es un número; se usa %s", v, por_omision)
        n = por_omision
    return max(1, n)


def construir(cfg: Configuracion, control: Control) -> tuple[dict, dict]:
    """Devuelve (foto, pools). No escribe nada en la BD."""
    procesos, pools, errores = [], {}, []
    conexiones: dict[int, object] = {}
    for p in control.procesos_activos():
        try:
            conf = programacion_de(p, cfg.orquestador.procesos)
        except Exception as e:
            errores.append({"proceso": p["clave_proceso"], "error": str(e)})
            continue
        configs = []
        for c in control.configuraciones(p["id_proceso"]):
            idc = c["id_conexion_origen"]
            if idc not in conexiones:
                conexiones[idc] = control.conexion(idc)
            cx = conexiones[idc]
            pool = nombre_pool(cx.clave_conexion)
            pools[pool] = {"slots": cupo(cx.propiedades, cfg.motor.max_paralelo_por_conexion),
                           "description": f"etl-motor: cargas simultáneas que leen de {cx.clave_conexion}",
                           "include_deferred": False}
            configs.append({"id_configuracion": c["id_configuracion"], "clave_entidad": c["clave_entidad"],
                            "orden_ejecucion": c["orden_ejecucion"], "pool": pool})
        procesos.append({"clave_proceso": p["clave_proceso"], "nombre": p["nombre"], "descripcion": p.get("descripcion"),
                         "programacion": dataclasses.asdict(conf), "configuraciones": configs})
    foto = {"version": VERSION, "generada": dt.datetime.now(dt.timezone.utc).isoformat(),
            "zona_horaria": cfg.orquestador.zona_horaria, "procesos": procesos, "errores": errores}
    return foto, pools


def _escribir_atomico(ruta: Path, datos: dict):
    ruta.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=ruta.parent, prefix=".tmp_", suffix=".json")
    with os.fdopen(fd, "w", encoding="utf-8") as fh:
        json.dump(datos, fh, ensure_ascii=False, indent=1, default=str)
    os.chmod(tmp, 0o644)
    os.replace(tmp, ruta)


def exportar(cfg: Configuracion, control: Control, ruta_foto: Path | None, ruta_pools: Path | None) -> dict:
    """Escribe la foto y/o el archivo de pools solo si cambiaron (así Airflow no re-parsea sin motivo)."""
    foto, pools = construir(cfg, control)
    resumen = {"procesos": len(foto["procesos"]), "pools": len(pools), "errores": foto["errores"], "cambios": []}
    if ruta_pools:
        if not ruta_pools.exists() or json.loads(ruta_pools.read_text(encoding="utf-8")) != pools:
            _escribir_atomico(ruta_pools, pools)
            resumen["cambios"].append(str(ruta_pools))
    if ruta_foto:
        anterior = None
        if ruta_foto.exists():
            try:
                anterior = json.loads(ruta_foto.read_text(encoding="utf-8"))
            except ValueError:
                pass
        sin_fecha = lambda f: {k: v for k, v in (f or {}).items() if k != "generada"}  # noqa: E731
        if sin_fecha(anterior) != sin_fecha(json.loads(json.dumps(foto, default=str))):
            _escribir_atomico(ruta_foto, foto)
            resumen["cambios"].append(str(ruta_foto))
    return resumen
