"""Estructura del destino: tipos de columna del origen, creación del destino y columnas faltantes.

Flujo en cada carga:
  1. Se leen los tipos del origen desde la descripción del cursor (y, si el driver no los da,
     desde los valores de la primera página). Lo que no tiene un tipo definido queda como VARCHAR.
  2. Si el destino no existe, se crea con esos tipos.
  3. Si existe, se compara campo por campo. Los campos del origen que faltan en el destino se
     agregan con ALTER TABLE (o, según el YAML, solo se sugiere la instrucción y la carga se detiene).
     Las diferencias de tipo se informan como advertencia con la instrucción para alinearlas.
"""
from __future__ import annotations

import datetime as dt
import decimal
import re
import uuid
from dataclasses import dataclass
from typing import Any, Sequence

from . import dialectos


@dataclass(frozen=True)
class TipoLogico:
    """Tipo neutral entre motores. clase: entero, decimal, flotante, texto, fecha, fecha_hora,
    fecha_hora_tz, hora, booleano, binario, uuid, json, desconocido."""
    clase: str
    longitud: int | None = None
    precision: int | None = None
    escala: int | None = None
    nativo: str | None = None       # tipo exacto del origen (para copiar PostgreSQL -> PostgreSQL)
    motor_nativo: str | None = None

    def describir(self) -> str:
        if self.nativo:
            return self.nativo
        if self.clase == "texto" and self.longitud:
            return f"texto({self.longitud})"
        if self.clase == "decimal" and self.precision:
            return f"decimal({self.precision},{self.escala or 0})"
        return self.clase


DESCONOCIDO = TipoLogico("desconocido")


@dataclass
class ColumnaOrigen:
    nombre: str
    tipo: TipoLogico


@dataclass
class ColumnaDestino:
    nombre: str
    tipo_sql: str
    nullable: bool = True


# ----------------------------------------------------------------------------- tipos del origen
_PG = [
    (r"^(int2|int4|int8|smallint|integer|bigint|serial\d?|bigserial)$", "entero"),
    (r"^(numeric|decimal)", "decimal"),
    (r"^(float4|float8|real|double precision|money)$", "flotante"),
    (r"^(varchar|character varying|bpchar|char|character|text|name|citext|xml)", "texto"),
    (r"^date$", "fecha"),
    (r"^timestamptz|^timestamp\(\d\) with time zone|^timestamp with time zone", "fecha_hora_tz"),
    (r"^timestamp", "fecha_hora"),
    (r"^(time|timetz)", "hora"),
    (r"^bool", "booleano"),
    (r"^bytea$", "binario"),
    (r"^uuid$", "uuid"),
    (r"^jsonb?$", "json"),
]


def _de_valor(v: Any) -> TipoLogico:
    if v is None: return DESCONOCIDO
    if isinstance(v, bool): return TipoLogico("booleano")
    if isinstance(v, int): return TipoLogico("entero")
    if isinstance(v, float): return TipoLogico("flotante")
    if isinstance(v, decimal.Decimal): return TipoLogico("decimal")
    if isinstance(v, dt.datetime): return TipoLogico("fecha_hora_tz" if v.tzinfo else "fecha_hora")
    if isinstance(v, dt.date): return TipoLogico("fecha")
    if isinstance(v, dt.time): return TipoLogico("hora")
    if isinstance(v, (bytes, bytearray, memoryview)): return TipoLogico("binario")
    if isinstance(v, uuid.UUID): return TipoLogico("uuid")
    if isinstance(v, (dict, list)): return TipoLogico("json")
    if isinstance(v, str): return TipoLogico("texto")
    return DESCONOCIDO


def _de_pg(col) -> TipoLogico:
    disp = (getattr(col, "type_display", None) or "").lower()
    if not disp or disp == "unknown":
        return DESCONOCIDO
    for patron, clase in _PG:
        if re.match(patron, disp):
            m = re.search(r"\((\d+)(?:,(\d+))?\)", disp)
            longitud = int(m.group(1)) if m and clase == "texto" else None
            prec = int(m.group(1)) if m and clase == "decimal" else None
            esc = int(m.group(2) or 0) if m and clase == "decimal" else None
            return TipoLogico(clase, longitud, prec, esc, nativo=disp, motor_nativo="POSTGRESQL")
    return TipoLogico("desconocido", nativo=disp, motor_nativo="POSTGRESQL")


def _de_oracle(col) -> TipoLogico:
    nombre = getattr(col.type_code, "name", str(col.type_code))
    p, s = col.precision, col.scale
    if nombre == "DB_TYPE_NUMBER":
        if p and s == 0:
            return TipoLogico("entero" if p <= 18 else "decimal", precision=p if p > 18 else None, escala=0 if p > 18 else None)
        if p and s and s > 0:
            return TipoLogico("decimal", precision=p, escala=s)
        return TipoLogico("decimal")  # NUMBER sin precisión
    if nombre in ("DB_TYPE_VARCHAR", "DB_TYPE_NVARCHAR", "DB_TYPE_CHAR", "DB_TYPE_NCHAR"):
        return TipoLogico("texto", col.display_size) if col.display_size else DESCONOCIDO  # NULL literal: sin tamaño
    if nombre in ("DB_TYPE_CLOB", "DB_TYPE_NCLOB", "DB_TYPE_LONG"): return TipoLogico("texto")
    if nombre in ("DB_TYPE_DATE", "DB_TYPE_TIMESTAMP"): return TipoLogico("fecha_hora")
    if nombre in ("DB_TYPE_TIMESTAMP_TZ", "DB_TYPE_TIMESTAMP_LTZ"): return TipoLogico("fecha_hora_tz")
    if nombre in ("DB_TYPE_BINARY_DOUBLE", "DB_TYPE_BINARY_FLOAT"): return TipoLogico("flotante")
    if nombre in ("DB_TYPE_BLOB", "DB_TYPE_RAW", "DB_TYPE_LONG_RAW"): return TipoLogico("binario")
    if nombre == "DB_TYPE_BOOLEAN": return TipoLogico("booleano")
    if nombre == "DB_TYPE_JSON": return TipoLogico("json")
    return DESCONOCIDO


def tipos_origen(dialecto: dialectos.Dialecto, descripcion: Sequence, muestra: list[Sequence[Any]]) -> list[ColumnaOrigen]:
    """Tipo de cada columna: el que declara el driver; si no lo declara, el de los valores; si tampoco, desconocido (VARCHAR)."""
    salida = []
    for i, col in enumerate(descripcion):
        nombre = col[0]
        if isinstance(dialecto, dialectos.PostgreSQL):
            t = _de_pg(col)
            # Un NULL sin CAST llega como "text": si no hay ningún valor en la muestra no hay tipo definido => varchar.
            if t.nativo == "text" and not any(i < len(f) and f[i] is not None for f in muestra):
                t = DESCONOCIDO
        elif isinstance(dialecto, dialectos.Oracle):
            t = _de_oracle(col)
        else:  # pymssql solo da códigos genéricos: se usan los valores
            t = DESCONOCIDO
        if t.clase == "desconocido" or (t.clase == "decimal" and not t.precision and not isinstance(dialecto, dialectos.Oracle)):
            valores = [f[i] for f in muestra if i < len(f) and f[i] is not None]
            if valores:
                tv = _de_valor(valores[0])
                if tv.clase != "desconocido" and not (t.clase == "decimal" and tv.clase == "decimal"):
                    t = tv
        salida.append(ColumnaOrigen(nombre, t))
    return salida


# ----------------------------------------------------------------------------- tipos del destino
def tipo_sql(destino: dialectos.Dialecto, t: TipoLogico) -> str:
    """Traduce el tipo lógico al tipo del motor destino. Sin tipo definido => VARCHAR."""
    if isinstance(destino, dialectos.PostgreSQL):
        if t.nativo and t.motor_nativo == "POSTGRESQL" and t.clase != "desconocido":
            return t.nativo
        return {
            "entero": "bigint", "flotante": "double precision", "fecha": "date", "fecha_hora": "timestamp",
            "fecha_hora_tz": "timestamptz", "hora": "time", "booleano": "boolean", "binario": "bytea",
            "uuid": "uuid", "json": "jsonb",
        }.get(t.clase) or (
            f"numeric({t.precision},{t.escala or 0})" if t.clase == "decimal" and t.precision else
            "numeric" if t.clase == "decimal" else
            f"varchar({t.longitud})" if t.clase == "texto" and t.longitud else "varchar")
    if isinstance(destino, dialectos.SQLServer):
        return {
            "entero": "BIGINT", "flotante": "FLOAT", "fecha": "DATE", "fecha_hora": "DATETIME2",
            "fecha_hora_tz": "DATETIMEOFFSET", "hora": "TIME", "booleano": "BIT", "binario": "VARBINARY(MAX)",
            "uuid": "UNIQUEIDENTIFIER", "json": "NVARCHAR(MAX)",
        }.get(t.clase) or (
            f"DECIMAL({min(t.precision, 38)},{t.escala or 0})" if t.clase == "decimal" and t.precision else
            "DECIMAL(38,10)" if t.clase == "decimal" else
            f"NVARCHAR({t.longitud})" if t.clase == "texto" and t.longitud and t.longitud <= 4000 else "NVARCHAR(MAX)")
    if isinstance(destino, dialectos.Oracle):
        return {
            "entero": "NUMBER(19)", "flotante": "BINARY_DOUBLE", "fecha": "DATE", "fecha_hora": "TIMESTAMP",
            "fecha_hora_tz": "TIMESTAMP WITH TIME ZONE", "hora": "VARCHAR2(20)", "booleano": "NUMBER(1)",
            "binario": "BLOB", "uuid": "VARCHAR2(36)", "json": "CLOB",
        }.get(t.clase) or (
            f"NUMBER({min(t.precision, 38)},{t.escala or 0})" if t.clase == "decimal" and t.precision else
            "NUMBER" if t.clase == "decimal" else
            f"VARCHAR2({t.longitud} CHAR)" if t.clase == "texto" and t.longitud and t.longitud <= 4000 else
            "CLOB" if t.clase == "texto" and t.longitud else "VARCHAR2(4000)")
    raise ValueError(destino.nombre)


def clase_de_tipo_sql(tipo: str) -> str:
    """Clase lógica aproximada de un tipo del destino (para comparar estructuras)."""
    t = tipo.lower()
    reglas = [
        (r"^(bigint|int|integer|smallint|tinyint|int[248]|number\(\d+(,0)?\)|number\(\d+\)$)", "entero"),
        (r"^(numeric|decimal|number|money|smallmoney)", "decimal"),
        (r"^(float|real|double|binary_double|binary_float)", "flotante"),
        (r"^(n?varchar|n?char|character|text|ntext|bpchar|varchar2|nvarchar2|clob|nclob|xml|citext|long$)", "texto"),
        (r"^date$", "fecha"),
        (r"(with time zone|timestamptz|datetimeoffset)", "fecha_hora_tz"),
        (r"^(timestamp|datetime|smalldatetime|datetime2)", "fecha_hora"),
        (r"^time", "hora"),
        (r"^(bool|bit)", "booleano"),
        (r"^(bytea|varbinary|binary|blob|raw|image|long raw)", "binario"),
        (r"^(uuid|uniqueidentifier)", "uuid"),
        (r"^jsonb?$", "json"),
    ]
    for patron, clase in reglas:
        if re.search(patron, t):
            return clase
    return "desconocido"


_COMPATIBLES = {
    # origen -> clases de destino que aceptan sus valores sin conversión con pérdida
    "entero": {"entero", "decimal", "flotante", "texto"},
    "decimal": {"decimal", "flotante", "texto"},
    "flotante": {"flotante", "decimal", "texto"},
    "texto": {"texto", "json"},
    "fecha": {"fecha", "fecha_hora", "fecha_hora_tz", "texto"},
    "fecha_hora": {"fecha_hora", "fecha_hora_tz", "texto", "fecha"},
    "fecha_hora_tz": {"fecha_hora_tz", "fecha_hora", "texto"},
    "hora": {"hora", "texto"},
    "booleano": {"booleano", "entero", "texto"},
    "binario": {"binario"},
    "uuid": {"uuid", "texto"},
    "json": {"json", "texto"},
}


@dataclass
class Comparacion:
    faltantes: list[ColumnaOrigen]            # en el origen, no en el destino
    sobrantes: list[ColumnaDestino]           # en el destino, no en el origen
    tipos_distintos: list[tuple[ColumnaOrigen, ColumnaDestino]]
    obligatorias_sin_origen: list[ColumnaDestino]  # NOT NULL en destino que la carga no llena

    @property
    def igual(self) -> bool:
        return not (self.faltantes or self.sobrantes or self.tipos_distintos)


def comparar(destino: dialectos.Dialecto, origen: list[ColumnaOrigen], dest: list[ColumnaDestino]) -> Comparacion:
    por_nombre = {destino.normalizar(c.nombre).lower(): c for c in dest}
    nombres_origen = {destino.normalizar(c.nombre).lower() for c in origen}
    faltantes, distintos = [], []
    for c in origen:
        d = por_nombre.get(destino.normalizar(c.nombre).lower())
        if d is None:
            faltantes.append(c)
        elif c.tipo.clase != "desconocido":
            cd = clase_de_tipo_sql(d.tipo_sql)
            if cd != "desconocido" and cd not in _COMPATIBLES.get(c.tipo.clase, {c.tipo.clase}):
                distintos.append((c, d))
    sobrantes = [d for d in dest if destino.normalizar(d.nombre).lower() not in nombres_origen]
    return Comparacion(faltantes, sobrantes, distintos, [d for d in sobrantes if not d.nullable])


# ----------------------------------------------------------------------------- DDL
def sql_crear(destino: dialectos.Dialecto, tabla: str, columnas: list[ColumnaOrigen]) -> str:
    return f"CREATE TABLE {tabla} ({', '.join(f'{destino.ident(c.nombre)} {tipo_sql(destino, c.tipo)}' for c in columnas)})"


def sql_agregar(destino: dialectos.Dialecto, tabla: str, columnas: list[ColumnaOrigen]) -> list[str]:
    """Una instrucción por columna (más fácil de revisar y de ejecutar a mano)."""
    salida = []
    for c in columnas:
        defin = f"{destino.ident(c.nombre)} {tipo_sql(destino, c.tipo)}"
        if isinstance(destino, dialectos.PostgreSQL):
            salida.append(f"ALTER TABLE {tabla} ADD COLUMN {defin}")
        elif isinstance(destino, dialectos.Oracle):
            salida.append(f"ALTER TABLE {tabla} ADD ({defin})")
        else:
            salida.append(f"ALTER TABLE {tabla} ADD {defin}")
    return salida


def sql_cambiar_tipo(destino: dialectos.Dialecto, tabla: str, columna: str, tipo: str) -> str:
    col = destino.ident(columna)
    if isinstance(destino, dialectos.PostgreSQL):
        return f"ALTER TABLE {tabla} ALTER COLUMN {col} TYPE {tipo} USING {col}::{tipo}"
    if isinstance(destino, dialectos.Oracle):
        return f"ALTER TABLE {tabla} MODIFY ({col} {tipo})"
    return f"ALTER TABLE {tabla} ALTER COLUMN {col} {tipo}"


def tipo_texto(destino: dialectos.Dialecto, longitud: int | None) -> str:
    return tipo_sql(destino, TipoLogico("texto", longitud))
