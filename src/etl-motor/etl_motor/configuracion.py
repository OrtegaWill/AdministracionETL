"""Lectura del archivo de configuración del motor (YAML).

La programación de cada proceso (cron, dependencias, reintentos, timeout) sale de las
columnas de `control.etl_proceso` (migración 2026-12-04_etl_proceso_programacion.sql).
Lo que quede en NULL, o si la migración aún no se aplicó, se toma de la sección
`orquestador.procesos` de este archivo. Conexión a la BD de control, SMTP y ajustes
del motor viven solo aquí.
"""
from __future__ import annotations

import dataclasses
import os
import re
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

import yaml


@dataclass
class ConfigControl:
    host: str = "localhost"
    port: int = 5432
    database: str = "etl_control"
    user: str = "postgres"
    password: str = ""
    sslmode: str | None = None
    application_name: str = "etl-motor"

    def kwargs(self) -> dict[str, Any]:
        k: dict[str, Any] = dict(host=self.host, port=self.port, dbname=self.database, user=self.user,
                                 password=self.password, application_name=self.application_name)
        if self.sslmode:
            k["sslmode"] = self.sslmode
        return k


@dataclass
class ConfigMotor:
    usuario_ejecucion: str = "etl_motor"
    directorio_logs: str = "./logs"
    reintentos_tarea: int = 2
    espera_reintento_seg: float = 30
    factor_espera: float = 2
    max_paralelo: int = 4
    max_paralelo_por_conexion: int = 4         # cupo por conexión de origen en Airflow si no tiene la propiedad max_paralelo
    continuar_en_error: bool = False
    commit_por_lote: bool = False
    lock_timeout_seg: int = 60
    statement_timeout_seg: int = 0
    intervalo_monitor_bloqueos_seg: float = 10
    delta_inicial: str = "1900-01-01 00:00:00"
    deltas_iniciales: dict[str, str] = field(default_factory=dict)
    notificar_en: list[str] = field(default_factory=lambda: ["OK", "ERROR"])
    cerrar_huerfanas: bool = True
    crear_destino_si_no_existe: bool = True   # crea el destino aunque auto_crear_destino sea false
    columnas_faltantes: str = "agregar"       # agregar | sugerir | omitir


    def __post_init__(self):
        self.deltas_iniciales = {k: str(v) for k, v in (self.deltas_iniciales or {}).items()}
        self.notificar_en = [x.upper() for x in (self.notificar_en or [])]
        if self.columnas_faltantes not in ("agregar", "sugerir", "omitir"):
            raise ValueError("motor.columnas_faltantes debe ser agregar, sugerir u omitir")


@dataclass
class ConfigProcesoOrq:
    cron: str | None = None
    reintentos: int = 2
    espera_reintento_min: float = 10
    factor_espera: float = 2
    timeout_min: float | None = None
    depende_de: list[str] = field(default_factory=list)
    espera_dependencias_max_min: float = 120
    activo: bool = True

    def __post_init__(self):
        self.depende_de = list(self.depende_de or [])


@dataclass
class ConfigApi:
    habilitada: bool = True
    host: str = "127.0.0.1"
    puerto: int = 8085


@dataclass
class ConfigOrquestador:
    zona_horaria: str = "America/Mexico_City"
    intervalo_revision_seg: float = 20
    max_procesos_simultaneos: int = 2
    intervalo_recarga_bd_seg: float = 60      # cada cuánto relee etl_proceso (procesos nuevos y cambios de horario)
    comando_motor: list[str] | None = None
    api: ConfigApi = field(default_factory=ConfigApi)
    procesos: dict[str, ConfigProcesoOrq] = field(default_factory=dict)


@dataclass
class ConfigSmtp:
    host: str | None = None
    port: int = 25
    user: str | None = None
    password: str | None = None
    starttls: bool = False
    remitente: str = "etl-motor@localhost"


@dataclass
class Configuracion:
    control: ConfigControl
    motor: ConfigMotor
    orquestador: ConfigOrquestador
    smtp: ConfigSmtp
    ruta: Path | None = None


# Columnas de control.etl_proceso -> campo de ConfigProcesoOrq
COLUMNAS_PROGRAMACION = {"programacion_cron": "cron", "depende_de": "depende_de", "reintentos": "reintentos",
                         "espera_reintento_min": "espera_reintento_min", "timeout_min": "timeout_min"}


def programacion_de(proceso: dict, yaml_procesos: dict[str, ConfigProcesoOrq]) -> ConfigProcesoOrq:
    """Programación efectiva de un proceso: columnas de etl_proceso (si no son NULL) sobre motor.yaml sobre omisiones."""
    from croniter import croniter
    from .errores import ErrorConfiguracion
    base = yaml_procesos.get(proceso["clave_proceso"])
    conf = dataclasses.replace(base, depende_de=list(base.depende_de)) if base else ConfigProcesoOrq()
    for col, campo in COLUMNAS_PROGRAMACION.items():
        v = proceso.get(col)
        if v is None or (isinstance(v, str) and not v.strip()):
            continue
        if campo == "cron":
            v = " ".join(v.split())
        elif campo == "depende_de":
            v = [x for x in re.split(r"[,;\s]+", v) if x]
        elif campo == "reintentos":
            v = int(v)
        else:
            v = float(v)
        setattr(conf, campo, v)
    if conf.cron and not croniter.is_valid(conf.cron):
        raise ErrorConfiguracion(f"{proceso['clave_proceso']}: programacion_cron '{conf.cron}' no es un cron válido "
                                 "(5 campos: minuto hora día mes día_semana, p. ej. '0 2 * * *').", codigo="CFG_CRON")
    return conf


def _dc(cls, data: dict | None):
    data = dict(data or {})
    validos = {f for f in cls.__dataclass_fields__}
    desconocidos = set(data) - validos
    if desconocidos:
        raise ValueError(f"Claves desconocidas en sección {cls.__name__}: {sorted(desconocidos)}")
    return cls(**data)


def cargar(ruta: str | os.PathLike | None = None) -> Configuracion:
    """Carga el YAML. Ruta: argumento, variable ETL_MOTOR_CONFIG o ./config/motor.yaml."""
    ruta = Path(ruta or os.environ.get("ETL_MOTOR_CONFIG") or "config/motor.yaml")
    if not ruta.exists():
        raise SystemExit(f"No existe el archivo de configuración {ruta}. Copia config/motor.ejemplo.yaml a config/motor.yaml "
                         "o indica --config / ETL_MOTOR_CONFIG.")
    with open(ruta, encoding="utf-8") as fh:
        crudo = yaml.safe_load(fh) or {}
    orq = dict(crudo.get("orquestador") or {})
    procesos = {k: _dc(ConfigProcesoOrq, v) for k, v in (orq.pop("procesos", None) or {}).items()}
    api = _dc(ConfigApi, orq.pop("api", None))
    cfg = Configuracion(
        control=_dc(ConfigControl, crudo.get("control")),
        motor=_dc(ConfigMotor, crudo.get("motor")),
        orquestador=ConfigOrquestador(**{**orq, "api": api, "procesos": procesos}),
        smtp=_dc(ConfigSmtp, crudo.get("smtp")),
        ruta=ruta.resolve(),
    )
    # Variables de entorno opcionales para no versionar la contraseña de la BD de control.
    if os.environ.get("ETL_CONTROL_PASSWORD"):
        cfg.control.password = os.environ["ETL_CONTROL_PASSWORD"]
    return cfg
