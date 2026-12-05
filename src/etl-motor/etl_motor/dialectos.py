"""Conexión, lectura y escritura por motor de base de datos.

Soportados (conexiones secundarias permitidas por Will): PostgreSQL, SQL Server y Oracle.
Las propiedades se leen de `etl_conexion_propiedad` con los mismos alias que usa la
app de administración (config/reglas-tipo-conexion.json).
"""
from __future__ import annotations

import datetime as dt
import json
import decimal
import re
import uuid
from typing import Any, Iterable, Sequence

from .errores import ErrorConfiguracion

_SIMPLE = re.compile(r"^[A-Za-z_][A-Za-z0-9_$#]*$")

ALIAS = {
    "host": ["host", "server", "servidor", "hostname"],
    "port": ["port", "puerto"],
    "database": ["database", "db_name", "dbname", "base_datos"],
    "user": ["user", "usuario", "username", "uid"],
    "password": ["password", "contrasena", "pwd", "clave"],
    "service_name": ["service_name", "servicio"],
    "sid": ["sid"],
    "instance": ["instance", "instancia"],
    "sslmode": ["sslmode"],
}


def propiedad(props: dict[str, str], nombre: str, requerida: bool = True, clave_conexion: str = "") -> str | None:
    for alias in ALIAS.get(nombre, [nombre]):
        valor = props.get(alias)
        if valor not in (None, ""):
            return valor
    if requerida:
        raise ErrorConfiguracion(
            f"La conexión {clave_conexion} no tiene la propiedad '{nombre}' "
            f"(alias aceptados: {', '.join(ALIAS.get(nombre, [nombre]))}).", codigo="CNX_PROPIEDAD")
    return None


class Dialecto:
    nombre = "GENERICO"
    marcador = "%s"  # estilo de parámetros del driver

    # ---- conexión ----
    def conectar(self, props: dict[str, str], clave: str, aplicacion: str):
        raise NotImplementedError

    def preparar_sesion(self, conn, lock_timeout_seg: int, statement_timeout_seg: int) -> None:
        pass

    def pid(self, conn) -> int | None:
        return None

    # ---- identificadores ----
    def ident(self, nombre: str) -> str:
        raise NotImplementedError

    def tabla(self, esquema: str | None, objeto: str) -> str:
        if "." in objeto and not esquema and all(_SIMPLE.match(p) for p in objeto.split(".")):
            return ".".join(self.ident(p) for p in objeto.split("."))
        return f"{self.ident(esquema)}.{self.ident(objeto)}" if esquema else self.ident(objeto)

    def normalizar(self, nombre: str) -> str:
        """Nombre como lo guarda el catálogo del motor si se escribió sin comillas."""
        return nombre

    # ---- lectura ----
    def cursor_lectura(self, conn, lote: int):
        cur = conn.cursor()
        cur.arraysize = lote
        return cur

    def subconsulta(self, sql: str, alias: str = "t") -> str:
        return f"({sql}) {alias}"

    def sin_filas(self, sql: str) -> str:
        return f"SELECT * FROM {self.subconsulta(sql)} WHERE 1 = 0"

    # ---- catálogo ----
    def columnas_tabla(self, conn, esquema: str | None, objeto: str) -> list[str] | None:
        """Columnas de la tabla destino en orden, o None si no existe."""
        raise NotImplementedError

    def columnas_detalle(self, conn, esquema: str | None, objeto: str) -> list | None:
        """[ColumnaDestino] con tipo SQL y nulabilidad, o None si la tabla no existe."""
        raise NotImplementedError

    # ---- escritura ----
    def truncar(self, conn, tabla: str) -> None:
        with conn.cursor() as cur:
            cur.execute(f"TRUNCATE TABLE {tabla}")

    def insertar_lote(self, conn, tabla: str, columnas: Sequence[str], filas: list[Sequence[Any]]) -> int:
        raise NotImplementedError

    def tipo_columna(self, valor: Any) -> str:
        raise NotImplementedError

    def crear_tabla(self, conn, tabla: str, columnas: Sequence[str], muestra: list[Sequence[Any]]) -> str:
        defs = []
        for i, col in enumerate(columnas):
            valor = next((f[i] for f in muestra if f[i] is not None), None)
            defs.append(f"{self.ident(col)} {self.tipo_columna(valor)}")
        ddl = f"CREATE TABLE {tabla} ({', '.join(defs)})"
        with conn.cursor() as cur:
            cur.execute(ddl)
        return ddl

    def crear_tabla_como(self, conn, tabla: str, select_sql: str) -> str:
        ddl = f"CREATE TABLE {tabla} AS {self.sin_filas(select_sql)}"
        with conn.cursor() as cur:
            cur.execute(ddl)
        return ddl

    def ejecutar(self, conn, sql: str) -> int:
        with conn.cursor() as cur:
            cur.execute(sql)
            return cur.rowcount if cur.rowcount is not None else -1

    # ---- procedimientos ----
    def ejecutar_rutina(self, conn, objeto: str, params: dict[str, Any], inyectables: dict[str, Any]) -> None:
        raise NotImplementedError


class PostgreSQL(Dialecto):
    nombre = "POSTGRESQL"

    def conectar(self, props, clave, aplicacion):
        import psycopg
        kw = dict(host=propiedad(props, "host", clave_conexion=clave),
                  port=int(propiedad(props, "port", False, clave) or 5432),
                  dbname=propiedad(props, "database", clave_conexion=clave),
                  user=propiedad(props, "user", False, clave),
                  password=propiedad(props, "password", False, clave),
                  application_name=aplicacion, connect_timeout=30)
        if propiedad(props, "sslmode", False, clave):
            kw["sslmode"] = propiedad(props, "sslmode", False, clave)
        return psycopg.connect(**{k: v for k, v in kw.items() if v is not None})

    def preparar_sesion(self, conn, lock_timeout_seg, statement_timeout_seg):
        with conn.cursor() as cur:
            cur.execute(f"SET lock_timeout = '{int(lock_timeout_seg)}s'")
            cur.execute(f"SET statement_timeout = '{int(statement_timeout_seg)}s'")
        conn.commit()

    def pid(self, conn):
        return conn.info.backend_pid

    def ident(self, nombre):
        return f'"{nombre.lower()}"' if _SIMPLE.match(nombre) else '"' + nombre.replace('"', '""') + '"'

    def normalizar(self, nombre):
        return nombre.lower() if _SIMPLE.match(nombre) else nombre

    def cursor_lectura(self, conn, lote):
        cur = conn.cursor(name=f"etl_motor_{uuid.uuid4().hex[:12]}")
        cur.itersize = lote
        return cur

    def columnas_tabla(self, conn, esquema, objeto):
        with conn.cursor() as cur:
            cur.execute("""SELECT a.attname FROM pg_attribute a
                           WHERE a.attrelid = to_regclass(%s) AND a.attnum > 0 AND NOT a.attisdropped
                           ORDER BY a.attnum""", (self.tabla(esquema, objeto),))
            cols = [r[0] for r in cur.fetchall()]
            if cols:
                return cols
            cur.execute("SELECT to_regclass(%s) IS NOT NULL", (self.tabla(esquema, objeto),))
            return [] if cur.fetchone()[0] else None

    def columnas_detalle(self, conn, esquema, objeto):
        from .estructura import ColumnaDestino
        with conn.cursor() as cur:
            cur.execute("SELECT to_regclass(%s) IS NOT NULL", (self.tabla(esquema, objeto),))
            if not cur.fetchone()[0]:
                return None
            cur.execute("""SELECT a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull FROM pg_attribute a
                           WHERE a.attrelid = to_regclass(%s) AND a.attnum > 0 AND NOT a.attisdropped ORDER BY a.attnum""",
                        (self.tabla(esquema, objeto),))
            return [ColumnaDestino(n, t, nn) for n, t, nn in cur.fetchall()]

    def insertar_lote(self, conn, tabla, columnas, filas):
        cols = ", ".join(self.ident(c) for c in columnas)
        with conn.cursor() as cur:
            with cur.copy(f"COPY {tabla} ({cols}) FROM STDIN") as copy:
                for f in filas:
                    copy.write_row(f)
        return len(filas)

    def tipo_columna(self, v):
        if isinstance(v, bool): return "boolean"
        if isinstance(v, int): return "bigint"
        if isinstance(v, float): return "double precision"
        if isinstance(v, decimal.Decimal): return "numeric"
        if isinstance(v, dt.datetime): return "timestamptz" if v.tzinfo else "timestamp"
        if isinstance(v, dt.date): return "date"
        if isinstance(v, dt.time): return "time"
        if isinstance(v, (bytes, bytearray, memoryview)): return "bytea"
        if isinstance(v, uuid.UUID): return "uuid"
        if isinstance(v, (dict, list)): return "jsonb"
        return "text"

    def crear_tabla_como(self, conn, tabla, select_sql):
        ddl = f"CREATE TABLE {tabla} AS SELECT * FROM {self.subconsulta(select_sql)} WITH NO DATA"
        with conn.cursor() as cur:
            cur.execute(ddl)
        return ddl

    def ejecutar_rutina(self, conn, objeto, params, inyectables):
        esquema, _, nombre = objeto.rpartition(".")
        with conn.cursor() as cur:
            cur.execute("""SELECT p.prokind, p.proargnames FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                           WHERE p.proname = %s AND (%s = '' OR n.nspname = %s)""",
                        (self.normalizar(nombre), esquema, self.normalizar(esquema) if esquema else ""))
            filas = cur.fetchall()
            if not filas:
                raise ErrorConfiguracion(f"No existe el procedimiento o función {objeto} en el destino.", codigo="PROC_NO_EXISTE")
            kind, argnames = filas[0]
            argnames = [a.lower() for a in (argnames or [])]
            final = dict(params)
            for k, v in inyectables.items():
                if k in argnames and k not in {p.lower() for p in final}:
                    final[k] = v
            args = ", ".join(f"{self.ident(k)} => %s" for k in final)
            valores = [v if not isinstance(v, (dict, list)) else json.dumps(v) for v in final.values()]
            sql = f"CALL {objeto}({args})" if kind == "p" else f"SELECT * FROM {objeto}({args})"
            cur.execute(sql, valores)


class SQLServer(Dialecto):
    nombre = "SQLSERVER"

    def conectar(self, props, clave, aplicacion):
        import pymssql
        host = propiedad(props, "host", clave_conexion=clave)
        instancia = propiedad(props, "instance", False, clave)
        return pymssql.connect(server=f"{host}\\{instancia}" if instancia else host,
                               port=str(propiedad(props, "port", False, clave) or 1433),
                               user=propiedad(props, "user", False, clave),
                               password=propiedad(props, "password", False, clave),
                               database=propiedad(props, "database", clave_conexion=clave),
                               appname=aplicacion, login_timeout=30, autocommit=False, as_dict=False)

    def preparar_sesion(self, conn, lock_timeout_seg, statement_timeout_seg):
        with conn.cursor() as cur:
            cur.execute(f"SET LOCK_TIMEOUT {int(lock_timeout_seg) * 1000 if lock_timeout_seg else -1}")
        conn.commit()

    def ident(self, nombre):
        return "[" + nombre.replace("]", "]]") + "]"

    def sin_filas(self, sql):
        return f"SELECT TOP 0 * FROM {self.subconsulta(sql)}"

    def columnas_tabla(self, conn, esquema, objeto):
        with conn.cursor() as cur:
            cur.execute("SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(%s) ORDER BY column_id",
                        (self.tabla(esquema, objeto),))
            cols = [r[0] for r in cur.fetchall()]
            if cols:
                return cols
            cur.execute("SELECT OBJECT_ID(%s)", (self.tabla(esquema, objeto),))
            return [] if cur.fetchone()[0] is not None else None

    def columnas_detalle(self, conn, esquema, objeto):
        from .estructura import ColumnaDestino
        with conn.cursor() as cur:
            cur.execute("""SELECT c.name, t.name, c.max_length, c.precision, c.scale, c.is_nullable
                           FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                           WHERE c.object_id = OBJECT_ID(%s) ORDER BY c.column_id""", (self.tabla(esquema, objeto),))
            filas = cur.fetchall()
            if not filas:
                cur.execute("SELECT OBJECT_ID(%s)", (self.tabla(esquema, objeto),))
                return [] if cur.fetchone()[0] is not None else None
        salida = []
        for n, t, ml, p, s_, nul in filas:
            if t in ("varchar", "char", "varbinary", "binary"):
                t = f"{t}({'MAX' if ml == -1 else ml})"
            elif t in ("nvarchar", "nchar"):
                t = f"{t}({'MAX' if ml == -1 else ml // 2})"
            elif t in ("decimal", "numeric"):
                t = f"{t}({p},{s_})"
            salida.append(ColumnaDestino(n, t, bool(nul)))
        return salida

    def insertar_lote(self, conn, tabla, columnas, filas):
        if not filas:
            return 0
        cols = ", ".join(self.ident(c) for c in columnas)
        por_sentencia = max(1, min(1000, 2000 // max(1, len(columnas))))
        fila_ph = "(" + ", ".join(["%s"] * len(columnas)) + ")"
        with conn.cursor() as cur:
            for i in range(0, len(filas), por_sentencia):
                bloque = filas[i:i + por_sentencia]
                sql = f"INSERT INTO {tabla} ({cols}) VALUES " + ", ".join([fila_ph] * len(bloque))
                cur.execute(sql, tuple(v for f in bloque for v in f))
        return len(filas)

    def tipo_columna(self, v):
        if isinstance(v, bool): return "BIT"
        if isinstance(v, int): return "BIGINT"
        if isinstance(v, float): return "FLOAT"
        if isinstance(v, decimal.Decimal): return "DECIMAL(38,10)"
        if isinstance(v, dt.datetime): return "DATETIMEOFFSET" if v.tzinfo else "DATETIME2"
        if isinstance(v, dt.date): return "DATE"
        if isinstance(v, dt.time): return "TIME"
        if isinstance(v, (bytes, bytearray, memoryview)): return "VARBINARY(MAX)"
        if isinstance(v, uuid.UUID): return "UNIQUEIDENTIFIER"
        return "NVARCHAR(MAX)"

    def crear_tabla_como(self, conn, tabla, select_sql):
        ddl = f"SELECT * INTO {tabla} FROM {self.subconsulta(select_sql)} WHERE 1 = 0"
        with conn.cursor() as cur:
            cur.execute(ddl)
        return ddl

    def ejecutar_rutina(self, conn, objeto, params, inyectables):
        args = ", ".join(f"@{k} = %s" for k in params)
        valores = tuple(v if not isinstance(v, (dict, list)) else json.dumps(v) for v in params.values())
        with conn.cursor() as cur:
            cur.execute(f"EXEC {objeto} {args}", valores or None)


class Oracle(Dialecto):
    nombre = "ORACLE"
    marcador = ":"

    def conectar(self, props, clave, aplicacion):
        import oracledb
        oracledb.defaults.fetch_lobs = False
        oracledb.defaults.fetch_decimals = True  # NUMBER(p,s) sin perder precisión
        host = propiedad(props, "host", clave_conexion=clave)
        port = int(propiedad(props, "port", False, clave) or 1521)
        servicio = propiedad(props, "service_name", False, clave)
        sid = propiedad(props, "sid", False, clave)
        if not servicio and not sid:
            raise ErrorConfiguracion(f"La conexión {clave} necesita 'service_name' o 'sid'.", codigo="CNX_PROPIEDAD")
        dsn = oracledb.makedsn(host, port, service_name=servicio) if servicio else oracledb.makedsn(host, port, sid=sid)
        conn = oracledb.connect(user=propiedad(props, "user", clave_conexion=clave),
                                password=propiedad(props, "password", clave_conexion=clave), dsn=dsn)
        conn.module = aplicacion[:48]
        with conn.cursor() as cur:
            cur.execute("ALTER SESSION SET NLS_DATE_FORMAT = 'YYYY-MM-DD HH24:MI:SS'")
            cur.execute("ALTER SESSION SET NLS_TIMESTAMP_FORMAT = 'YYYY-MM-DD HH24:MI:SS.FF6'")
            cur.execute("ALTER SESSION SET NLS_NUMERIC_CHARACTERS = '.,'")
        return conn

    def ident(self, nombre):
        return f'"{nombre.upper()}"' if _SIMPLE.match(nombre) else '"' + nombre.replace('"', '""') + '"'

    def normalizar(self, nombre):
        return nombre.upper() if _SIMPLE.match(nombre) else nombre

    def subconsulta(self, sql, alias="t"):
        return f"({sql}) {alias}"

    def columnas_tabla(self, conn, esquema, objeto):
        with conn.cursor() as cur:
            if esquema:
                cur.execute("SELECT column_name FROM all_tab_columns WHERE owner = :1 AND table_name = :2 ORDER BY column_id",
                            [self.normalizar(esquema), self.normalizar(objeto)])
            else:
                cur.execute("SELECT column_name FROM user_tab_columns WHERE table_name = :1 ORDER BY column_id",
                            [self.normalizar(objeto)])
            cols = [r[0] for r in cur.fetchall()]
            return cols or None

    def columnas_detalle(self, conn, esquema, objeto):
        from .estructura import ColumnaDestino
        sql = """SELECT column_name, data_type, char_length, data_precision, data_scale, nullable FROM {v}
                 WHERE {f} table_name = :t ORDER BY column_id"""
        with conn.cursor() as cur:
            if esquema:
                cur.execute(sql.format(v="all_tab_columns", f="owner = :o AND"), o=self.normalizar(esquema), t=self.normalizar(objeto))
            else:
                cur.execute(sql.format(v="user_tab_columns", f=""), t=self.normalizar(objeto))
            filas = cur.fetchall()
        if not filas:
            return None
        salida = []
        for n, t, cl, p, s_, nul in filas:
            if t in ("VARCHAR2", "NVARCHAR2", "CHAR", "NCHAR"):
                t = f"{t}({cl})"
            elif t == "NUMBER" and p is not None:
                t = f"NUMBER({p},{s_ or 0})" if s_ else f"NUMBER({p})"
            salida.append(ColumnaDestino(n, t, nul == "Y"))
        return salida

    def insertar_lote(self, conn, tabla, columnas, filas):
        if not filas:
            return 0
        cols = ", ".join(self.ident(c) for c in columnas)
        binds = ", ".join(f":{i + 1}" for i in range(len(columnas)))
        with conn.cursor() as cur:
            cur.executemany(f"INSERT INTO {tabla} ({cols}) VALUES ({binds})", [tuple(f) for f in filas])
        return len(filas)

    def tipo_columna(self, v):
        if isinstance(v, bool): return "NUMBER(1)"
        if isinstance(v, int): return "NUMBER(19)"
        if isinstance(v, float): return "BINARY_DOUBLE"
        if isinstance(v, decimal.Decimal): return "NUMBER"
        if isinstance(v, dt.datetime): return "TIMESTAMP WITH TIME ZONE" if v.tzinfo else "TIMESTAMP"
        if isinstance(v, dt.date): return "DATE"
        if isinstance(v, (bytes, bytearray, memoryview)): return "BLOB"
        if isinstance(v, str) and len(v) > 4000: return "CLOB"
        return "VARCHAR2(4000)"

    def truncar(self, conn, tabla):
        # TRUNCATE en Oracle es DDL y confirma la transacción; DELETE conserva la atomicidad de la carga.
        with conn.cursor() as cur:
            cur.execute(f"DELETE FROM {tabla}")

    def ejecutar_rutina(self, conn, objeto, params, inyectables):
        with conn.cursor() as cur:
            cur.callproc(objeto, keyword_parameters={k: (v if not isinstance(v, (dict, list)) else json.dumps(v))
                                                      for k, v in params.items()})


_DIALECTOS = {
    "POSTGRESQL": PostgreSQL, "POSTGRES": PostgreSQL, "PG": PostgreSQL,
    "SQLSERVER": SQLServer, "SQL_SERVER": SQLServer, "MSSQL": SQLServer,
    "ORACLE": Oracle,
}


def para_tipo(tipo_conexion: str, clave: str = "") -> Dialecto:
    cls = _DIALECTOS.get((tipo_conexion or "").strip().upper().replace(" ", ""))
    if not cls:
        raise ErrorConfiguracion(
            f"Tipo de conexión '{tipo_conexion}' ({clave}) no soportado por el motor. "
            f"Soportados: POSTGRESQL, SQLSERVER, ORACLE.", codigo="CNX_TIPO_NO_SOPORTADO")
    return cls()


def literal(valor: Any) -> str:
    """Literal SQL de texto (portátil) para sustituir marcadores como :LAST_DELTA."""
    return "'" + str(valor).replace("'", "''") + "'"


def iterar_lotes(cur, lote: int) -> Iterable[list[Sequence[Any]]]:
    while True:
        filas = cur.fetchmany(lote)
        if not filas:
            return
        yield filas
