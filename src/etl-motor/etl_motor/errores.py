"""Errores del motor y clasificación de errores reintentables."""
from __future__ import annotations


class ErrorMotor(Exception):
    codigo = "ETL_ERROR"
    origen = "MOTOR"

    def __init__(self, mensaje: str, codigo: str | None = None, origen: str | None = None):
        super().__init__(mensaje)
        if codigo:
            self.codigo = codigo
        if origen:
            self.origen = origen


class ErrorConfiguracion(ErrorMotor):
    """Metadatos incompletos o inválidos. Reintentar no sirve de nada."""
    codigo = "CONFIGURACION"
    origen = "CONFIGURACION"


class ProcesoEnEjecucion(ErrorMotor):
    codigo = "EN_EJECUCION"


# SQLSTATE de PostgreSQL / errores comunes que suelen resolverse reintentando.
_SQLSTATE_TRANSITORIOS = {"40001", "40P01", "55P03", "57014", "57P01", "57P02", "57P03", "53300", "08000", "08001",
                          "08003", "08004", "08006", "08007", "53000", "58000"}
_TEXTOS_TRANSITORIOS = ("timeout", "timed out", "deadlock", "connection", "conexión", "network", "ORA-12170",
                        "ORA-03113", "ORA-03114", "ORA-12541", "ORA-00060", "Lock request time out", "20009", "20047")


def codigo_de(exc: BaseException) -> str:
    for attr in ("sqlstate", "pgcode", "codigo"):
        v = getattr(exc, attr, None)
        if v:
            return str(v)
    args = getattr(exc, "args", ())
    if args and isinstance(args[0], int):  # pymssql: (numero, mensaje)
        return str(args[0])
    if args and hasattr(args[0], "full_code"):  # oracledb
        return args[0].full_code
    return type(exc).__name__


def es_transitorio(exc: BaseException) -> bool:
    if isinstance(exc, ErrorConfiguracion):
        return False
    if codigo_de(exc) in _SQLSTATE_TRANSITORIOS:
        return True
    texto = str(exc).lower()
    return any(t.lower() in texto for t in _TEXTOS_TRANSITORIOS)
