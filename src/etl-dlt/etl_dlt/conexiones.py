"""De una fila de etl_conexion (+ propiedades) a: motor SQLAlchemy de origen y destino dlt.

Origen: SQLAlchemy con el driver de cada motor (psycopg, pymssql, oracledb). Cualquier consulta libre.
Destino:
  POSTGRESQL -> dlt.destinations.postgres (COPY con csv, el más rápido)
  SQLSERVER  -> dlt.destinations.mssql (necesita "ODBC Driver 18 for SQL Server")
  ORACLE     -> dlt.destinations.sqlalchemy + dialecto propio: dlt no trae destino Oracle y con el genérico falla porque
                guarda texto como CLOB y luego compara esas columnas (ORA-22848). Aquí el texto va a VARCHAR2(4000).
"""
from __future__ import annotations

from typing import Any
from urllib.parse import quote_plus

import sqlalchemy as sa

from .errores import ErrorCarga
from .metadatos import Conexion

TIPOS = {"POSTGRESQL": "POSTGRESQL", "POSTGRES": "POSTGRESQL", "PG": "POSTGRESQL",
         "SQLSERVER": "SQLSERVER", "MSSQL": "SQLSERVER", "SQL SERVER": "SQLSERVER",
         "ORACLE": "ORACLE"}

ODBC_DRIVER = "ODBC Driver 18 for SQL Server"


def tipo(cx: Conexion) -> str:
    t = TIPOS.get(cx.tipo.replace("_", " ").strip().upper()) or TIPOS.get(cx.tipo.upper())
    if not t:
        raise ErrorCarga("PREPARACION", "CNX_TIPO", f"La conexión {cx.clave} es de tipo {cx.tipo}, no soportado por la PoC.",
                         "Tipos soportados: POSTGRESQL, SQLSERVER, ORACLE.")
    return t


def _u(v: Any) -> str:
    return quote_plus(str(v)) if v is not None else ""


def url_origen(cx: Conexion) -> sa.URL:
    t = tipo(cx)
    if t == "POSTGRESQL":
        return sa.URL.create("postgresql+psycopg", cx.prop("user", False), cx.prop("password", False), cx.prop("host"),
                             int(cx.prop("port", False) or 5432), cx.prop("database"), query={"application_name": "etl-dlt"})
    if t == "SQLSERVER":
        host = cx.prop("host")
        inst = cx.prop("instance", False)
        return sa.URL.create("mssql+pymssql", cx.prop("user", False), cx.prop("password", False),
                             f"{host}\\{inst}" if inst else host, int(cx.prop("port", False) or 1433), cx.prop("database"))
    # ORACLE: la URL lleva el servicio (o SID) como "base de datos" porque dlt exige una; el DSN real va en connect_args.
    servicio, sid = cx.prop("service_name", False), cx.prop("sid", False)
    if not servicio and not sid:
        raise ErrorCarga("PREPARACION", "CNX_PROPIEDAD", f"La conexión {cx.clave} necesita 'service_name' o 'sid'.",
                         "Agrega la propiedad service_name (p. ej. FREEPDB1) o sid en etl_conexion_propiedad.")
    return sa.URL.create("oracle+oracledb", cx.prop("user"), cx.prop("password"), cx.prop("host"),
                         int(cx.prop("port", False) or 1521), servicio or sid)


def _args_oracle(cx: Conexion) -> dict:
    import oracledb
    host, port = cx.prop("host"), int(cx.prop("port", False) or 1521)
    servicio, sid = cx.prop("service_name", False), cx.prop("sid", False)
    dsn = oracledb.makedsn(host, port, service_name=servicio) if servicio else oracledb.makedsn(host, port, sid=sid)
    return {"dsn": dsn}


def crear_motor(cx: Conexion) -> sa.Engine:
    """Motor SQLAlchemy para cualquier conexión (origen, inspección del destino o destino Oracle)."""
    if tipo(cx) == "ORACLE":
        return sa.create_engine(url_origen(cx), connect_args=_args_oracle(cx))
    return sa.create_engine(url_origen(cx))


def motor_origen(cx: Conexion) -> sa.Engine:
    t = tipo(cx)
    if t == "ORACLE":
        import oracledb
        oracledb.defaults.fetch_lobs = False      # CLOB -> str, BLOB -> bytes
        oracledb.defaults.fetch_decimals = True   # NUMBER(p,s) -> Decimal sin perder precisión
    return sa.create_engine(url_origen(cx), connect_args=_args_oracle(cx) if t == "ORACLE" else {})


def destino(cx: Conexion):
    """Devuelve (destino dlt, formato de archivo de carga)."""
    import dlt
    t = tipo(cx)
    if t == "POSTGRESQL":
        cred = (f"postgresql://{_u(cx.prop('user', False))}:{_u(cx.prop('password', False))}@{cx.prop('host')}:"
                f"{cx.prop('port', False) or 5432}/{cx.prop('database')}")
        return dlt.destinations.postgres(credentials=cred), "csv"
    if t == "SQLSERVER":
        host = cx.prop("host")
        inst = cx.prop("instance", False)
        cred = {"host": f"{host}\\{inst}" if inst else host, "port": int(cx.prop("port", False) or 1433),
                "database": cx.prop("database"), "username": cx.prop("user", False), "password": cx.prop("password", False),
                "driver": ODBC_DRIVER, "query": {"TrustServerCertificate": "yes", "LongAsMax": "yes"}}
        corregir_mssql_mayusculas()
        return dlt.destinations.mssql(credentials=cred), "insert_values"
    registrar_dialecto_oracle()
    return dlt.destinations.sqlalchemy(credentials=crear_motor(cx)), "parquet"


# ------------------------------------------------------------------------------------------------ SQL Server
def corregir_mssql_mayusculas() -> None:
    """dlt busca la tabla destino en INFORMATION_SCHEMA en minúsculas; con la intercalación CI de SQL Server encuentra
    "VENTAS_DESTINO" (creada por un DBA en mayúsculas) y luego falla con AssertionError "Table name ... not in expected
    tables". Se pide el nombre en minúsculas para que el cruce funcione. Solo aplica si la BD no es case-sensitive."""
    from dlt.destinations.impl.mssql.mssql import MsSqlJobClient

    if getattr(MsSqlJobClient, "_etl_dlt_parche", False):
        return
    original = MsSqlJobClient._get_storage_table_query_columns

    def columnas(self):
        cols = original(self)
        if not self.capabilities.has_case_sensitive_identifiers:
            cols = ["LOWER(table_name)" if c == "table_name" else c for c in cols]
        return cols

    MsSqlJobClient._get_storage_table_query_columns = columnas
    MsSqlJobClient._etl_dlt_parche = True


# ------------------------------------------------------------------------------------------------ Oracle
_REGISTRADO = False


def registrar_dialecto_oracle() -> None:
    """Punto de extensión oficial de dlt (register_dialect_capabilities) para corregir el destino Oracle."""
    global _REGISTRADO
    if _REGISTRADO:
        return
    from dlt.destinations.impl.sqlalchemy.dialect import OracleDialectCapabilities, register_dialect_capabilities
    from dlt.destinations.impl.sqlalchemy.type_mapper import SqlalchemyTypeMapper
    from sqlalchemy.dialects import oracle

    class OracleTypeMapper(SqlalchemyTypeMapper):
        # Columnas de las tablas _dlt_* que guardan JSON grande y nunca se comparan: pueden ser CLOB.
        _CLOB = {"schema", "state"}

        def db_type_from_text_type(self, column, table):
            if column.get("precision") is None and column.get("name") in self._CLOB:
                return sa.Text()
            return sa.String(int(column.get("precision") or 4000))

        def db_type_from_bool_type(self, column, table):
            return oracle.NUMBER(1, 0)

        def db_type_from_timestamp_type(self, column, table):
            # El genérico usa DateTime -> DATE en Oracle: pierde microsegundos (y el delta) y la zona horaria.
            return oracle.TIMESTAMP(timezone=bool(column.get("timezone", True)))

        def db_type_from_json_type(self, column, table):
            return sa.Text()

    class OracleEtl(OracleDialectCapabilities):
        def type_mapper_class(self):
            return OracleTypeMapper

    register_dialect_capabilities("oracle", OracleEtl)
    _REGISTRADO = True
