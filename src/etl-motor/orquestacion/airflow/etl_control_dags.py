"""Fábrica de DAGs de Airflow generados desde el esquema control (alternativa al orquestador ligero).

Copiar este archivo a la carpeta de DAGs de Airflow e instalar el paquete etl-motor en
el mismo entorno de Python (pip install /ruta/src/etl-motor[todos]).
Variable de entorno: ETL_MOTOR_CONFIG = ruta del motor.yaml (misma sección orquestador.procesos).

Por cada proceso ACTIVO en control.etl_proceso se genera un DAG `etl_<clave_proceso>`:

    iniciar  ->  [pasos del orden 1 en paralelo]  ->  [pasos del orden 2]  ->  ...  ->  finalizar

- iniciar crea la etl_ejecucion; cada paso es una configuración (etl_configuracion) y
  usa el mismo motor que la línea de comandos; finalizar cierra la ejecución, encola la
  notificación y publica el Asset `etl://proceso/<clave>`.
- Programación: columna etl_proceso.programacion_cron (o `cron` del YAML si es NULL). Sin cron
  pero con depende_de, el DAG se programa por los Assets de sus dependencias (se dispara
  cuando terminan OK). Sin ninguno, solo manual.
- Reintentos: los de Airflow por tarea (etl_proceso.reintentos / espera_reintento_min, o el YAML);
  cada intento deja su propio etl_ejecucion_detalle, así el historial queda en las tablas existentes.
- Airflow guarda su propio estado en SU base de metadatos (una BD aparte, nunca el esquema control).
"""
from __future__ import annotations

import datetime as dt
import json
import logging
import os
import re
from itertools import groupby
from zoneinfo import ZoneInfo

try:  # falla sin reintentos
    from airflow.sdk.exceptions import AirflowFailException
except ImportError:  # Airflow 2.x
    from airflow.exceptions import AirflowFailException
try:  # Airflow 3.x
    from airflow.sdk import DAG, Asset, task
except ImportError:  # Airflow 2.x
    from airflow import DAG
    from airflow.datasets import Dataset as Asset
    from airflow.decorators import task

from etl_motor import configuracion
from etl_motor.configuracion import ConfigProcesoOrq, programacion_de
from etl_motor.control import Control

log = logging.getLogger(__name__)
RUTA_CFG = os.environ.get("ETL_MOTOR_CONFIG")
# Foto de metadatos (python -m etl_motor exportar-airflow). Si existe, la fábrica no consulta la BD al parsear
# y asigna a cada tarea el pool de su conexión de origen.
RUTA_FOTO = os.environ.get("ETL_AIRFLOW_FOTO")


def _motor():
    from etl_motor.motor import Motor
    return Motor(configuracion.cargar(RUTA_CFG))


def _id(texto: str) -> str:
    return re.sub(r"[^a-zA-Z0-9_.-]", "_", texto).lower()


def _asset(clave: str) -> Asset:
    return Asset(f"etl://proceso/{clave}")


def construir_dag(proceso: dict, configs: list[dict], conf: ConfigProcesoOrq, zona: str):
    clave = proceso["clave_proceso"]
    if conf.cron:
        schedule = conf.cron
    elif conf.depende_de:
        schedule = [_asset(d) for d in conf.depende_de]
    else:
        schedule = None
    default_args = {"retries": conf.reintentos, "retry_delay": dt.timedelta(minutes=conf.espera_reintento_min),
                    "retry_exponential_backoff": conf.factor_espera > 1}
    if conf.timeout_min:
        default_args["execution_timeout"] = dt.timedelta(minutes=conf.timeout_min)

    with DAG(dag_id=f"etl_{_id(clave)}", schedule=schedule, start_date=dt.datetime(2026, 1, 1, tzinfo=ZoneInfo(zona)),
             catchup=False, max_active_runs=1, default_args=default_args, tags=["etl-motor", "control"],
             description=(proceso["nombre"] or clave)[:200], doc_md=proceso.get("descripcion")) as dag:

        @task(task_id="iniciar", retries=0)
        def iniciar():
            m = _motor()
            try:
                return m.iniciar_corrida(clave, "Airflow")
            finally:
                m.close()

        corrida = iniciar()
        anteriores: list = []  # tareas del orden anterior (el primer orden depende solo de iniciar)
        for _orden, grupo in groupby(configs, key=lambda c: c["orden_ejecucion"]):
            actuales = []
            for c in grupo:
                @task(task_id=_id(c["clave_entidad"]), **({"pool": c["pool"]} if c.get("pool") else {}))
                def paso(info: dict, id_configuracion: int = c["id_configuracion"]):
                    m = _motor()
                    try:
                        return m.ejecutar_configuracion(info["id_ejecucion"], info["id_corrida"], id_configuracion).__dict__
                    except Exception as e:
                        d = getattr(e, "diagnostico_dict", None) or {}
                        if d:
                            log.error("[%s] %s\nQué hacer: %s\nSQL sugerido: %s", d.get("categoria"), d.get("causa"),
                                      d.get("sugerencia"), "; ".join(d.get("sql_sugerido") or []) or "-")
                        if d and not d.get("reintentable"):
                            # Tipo de dato, estructura, permisos...: reintentar fallaría igual, así que se marca sin reintentos.
                            raise AirflowFailException(f"[{d.get('categoria')}] {d.get('causa')}") from e
                        raise
                    finally:
                        m.close()

                t = paso(corrida)
                for a in anteriores:
                    a >> t
                actuales.append(t)
            anteriores = actuales

        esperadas = [c["id_configuracion"] for c in configs]

        @task(task_id="finalizar", trigger_rule="all_done", retries=0, outlets=[_asset(clave)])
        def finalizar(info: dict):
            m = _motor()
            try:
                r = m.finalizar_corrida(info["id_ejecucion"], esperadas)
            finally:
                m.close()
            if r.estado != "OK":
                raise RuntimeError(f"{clave}: {r.mensaje}")
            return r.como_dict()

        fin = finalizar(corrida)
        for a in anteriores:
            a >> fin
    return dag


def _desde_foto(ruta: str) -> list[tuple[dict, list[dict], ConfigProcesoOrq]]:
    with open(ruta, encoding="utf-8") as fh:
        foto = json.load(fh)
    edad = dt.datetime.now(dt.timezone.utc) - dt.datetime.fromisoformat(foto["generada"])
    if edad > dt.timedelta(minutes=15):
        log.warning("La foto %s tiene %s sin actualizarse: revisa el timer etl-exportar", ruta, edad)
    for e in foto.get("errores") or []:
        log.error("No se generó el DAG de %s: %s", e["proceso"], e["error"])
    return [(p, p["configuraciones"], ConfigProcesoOrq(**p["programacion"])) for p in foto["procesos"]]


def _desde_bd(cfg) -> list[tuple[dict, list[dict], ConfigProcesoOrq]]:
    control = Control(cfg.control)
    salida = []
    try:
        for p in control.procesos_activos():
            try:
                # Horario, dependencias y reintentos: columnas de etl_proceso; lo que sea NULL, de motor.yaml.
                salida.append((p, control.configuraciones(p["id_proceso"]), programacion_de(p, cfg.orquestador.procesos)))
            except Exception as e:  # un proceso mal configurado no debe ocultar a los demás
                log.error("No se generó el DAG de %s: %s", p["clave_proceso"], e)
    finally:
        control.close()
    return salida


def _generar():
    cfg = configuracion.cargar(RUTA_CFG)
    procesos = _desde_foto(RUTA_FOTO) if RUTA_FOTO and os.path.exists(RUTA_FOTO) else _desde_bd(cfg)
    for p, configs, conf in procesos:
        if not conf.activo or not configs:
            continue
        try:
            dag = construir_dag(p, configs, conf, cfg.orquestador.zona_horaria)
            globals()[dag.dag_id] = dag
        except Exception as e:
            log.error("No se generó el DAG de %s: %s", p["clave_proceso"], e)


try:
    _generar()
except Exception as e:  # un fallo de conexión no debe romper el parseo de los demás DAGs
    log.exception("No se pudieron generar los DAGs de etl-motor: %s", e)
