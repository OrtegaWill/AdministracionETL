"""Convención de nombres de columnas/tablas para dlt (se usa como schema.naming = "etl_dlt.nombres").

Decisión: se normaliza como lo haría el motor de BD con un identificador SIN comillas, igual que el motor actual:
  - minúsculas (case-insensitive; en Oracle dlt/SQLAlchemy lo guardan en MAYÚSCULAS, en SQL Server la intercalación decide);
  - se conservan letras con acento y la ñ ("Año" -> "año"; el snake_case de dlt lo dejaría en "a_o");
  - cualquier otro carácter (espacio, guion, punto) -> "_"; no se parte camelCase ("montoTotal" -> "montototal").
"""
import re

from dlt.common.normalizers.naming.sql_ci_v1 import NamingConvention as _SqlCi


class NamingConvention(_SqlCi):
    RE_NON_ALPHANUMERIC = re.compile(r"[^\w]+", re.UNICODE)
