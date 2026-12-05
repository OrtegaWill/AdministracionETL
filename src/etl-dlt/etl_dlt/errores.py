"""Errores descriptivos: qué falló, en qué etapa, por qué y qué hacer.

dlt envuelve todo en PipelineStepFailed(step=extract|normalize|load|sync). Aquí se desenvuelve la cadena de
excepciones hasta la causa raíz del driver (psycopg, pymssql/pyodbc, oracledb) y se traduce a un mensaje en español.
"""
from __future__ import annotations

import re
from dataclasses import dataclass, field


class ErrorCarga(Exception):
    def __init__(self, etapa: str, codigo: str, causa: str, que_hacer: str = "", sql_sugerido: list[str] | None = None,
                 original: str | None = None, reintentable: bool = False):
        super().__init__(causa)
        self.etapa, self.codigo, self.causa, self.que_hacer = etapa, codigo, causa, que_hacer
        self.sql_sugerido = sql_sugerido or []
        self.original = original
        self.reintentable = reintentable

    def como_dict(self) -> dict:
        return {"etapa": self.etapa, "codigo": self.codigo, "causa": self.causa, "que_hacer": self.que_hacer,
                "sql_sugerido": self.sql_sugerido, "error_original": self.original, "reintentable": self.reintentable}

    def texto(self) -> str:
        t = f"[{self.etapa}/{self.codigo}] {self.causa}"
        if self.que_hacer:
            t += f"\nQué hacer: {self.que_hacer}"
        for s in self.sql_sugerido:
            t += f"\nSQL sugerido: {s}"
        if self.original:
            t += f"\nError original: {self.original}"
        return t


@dataclass
class Contexto:
    clave_entidad: str = ""
    conexion_origen: str = ""
    conexion_destino: str = ""
    tabla_destino: str = ""
    etapa: str = "PREPARACION"        # la última etapa propia alcanzada (lectura, normalización...)
    columnas: list[str] = field(default_factory=list)


_ETAPA_DLT = {"extract": "LECTURA_ORIGEN", "normalize": "NORMALIZACION", "load": "ESCRITURA_DESTINO", "sync": "ESTADO_DLT"}

# (patrón sobre el texto de la causa raíz, categoría, código, qué hacer, reintentable)
_REGLAS: list[tuple[str, str, str, str, bool]] = [
    (r"could not connect|connection refused|DPY-6005|DPY-6003|ORA-12541|ORA-12514|Adaptive Server is unavailable|"
     r"Login timeout|TCP Provider|timeout expired|Name or service not known|could not translate host",
     "RED", "SIN_CONEXION", "Verifica host, puerto y servicio/instancia, que el servidor esté arriba y que haya ruta de red "
     "(firewall). Es un error transitorio: se puede reintentar.", True),
    (r"password authentication failed|Login failed|ORA-01017|authentication failed",
     "CREDENCIALES", "CREDENCIALES", "Corrige user/password en etl_conexion_propiedad o desbloquea la cuenta.", False),
    (r"permission denied|ORA-01031|ORA-01950|The (?:SELECT|INSERT|CREATE TABLE|ALTER) permission was denied|"
     r"CREATE TABLE permission denied|does not have permission",
     "PERMISOS", "PERMISOS", "El usuario de la conexión necesita permisos de lectura en el origen y CREATE/ALTER/INSERT en el "
     "esquema destino (dlt crea la tabla, agrega columnas y sus tablas _dlt_*).", False),
    (r"relation .* does not exist|ORA-00942|Invalid object name|table or view does not exist|UndefinedTable",
     "OBJETO", "OBJETO_NO_EXISTE", "Revisa esquema/objeto u query_origen: la tabla o vista no existe o el usuario no la ve.", False),
    (r"column .* does not exist|ORA-00904|Invalid column name",
     "CONSULTA", "COLUMNA_NO_EXISTE", "La consulta menciona una columna que no existe. Corrige query_origen o expresion_delta.", False),
    (r"syntax error|ORA-00933|ORA-00923|ORA-00936|Incorrect syntax",
     "CONSULTA", "SINTAXIS", "Corrige la sintaxis de query_origen para el motor de la conexión de origen.", False),
    (r"numeric field overflow|Arithmetic overflow|ORA-01438|out of range|value too large|String or binary data would be "
     r"truncated|ORA-12899|value too long",
     "TIPOS", "DESBORDE_TIPO", "Un valor no cabe en el tipo de la columna destino. Amplía la columna (SQL sugerido) o castea en "
     "query_origen.", False),
    (r"invalid input syntax|is of type .* but expression is of type|Conversion failed|ORA-01722|ORA-01861|cannot be cast|could not convert",
     "TIPOS", "CONVERSION_TIPO", "El tipo de una columna destino no admite lo que llega del origen. Revisa el tipo o castea en "
     "query_origen.", False),
    (r"deadlock|lock timeout|could not obtain lock|ORA-00054|Lock request time out",
     "BLOQUEO", "BLOQUEO", "Otra sesión bloquea la tabla destino. Se puede reintentar; revisa sesiones abiertas.", True),
    (r"ORA-22848|CLOB",
     "DESTINO_NO_SOPORTADO", "ORACLE_CLOB", "Oracle no compara columnas CLOB. Asegura que se registró el dialecto "
     "Oracle de etl_dlt (texto como VARCHAR2).", False),
]


def _cadena(e: BaseException) -> list[BaseException]:
    vistos, cadena = set(), []
    while e is not None and id(e) not in vistos:
        vistos.add(id(e))
        cadena.append(e)
        e = getattr(e, "exception", None) if type(e).__name__ == "PipelineStepFailed" else (e.__cause__ or e.__context__)
    return cadena


_COLUMNA = [r"column '([^']+)'", r'column "([^"]+)"', r'"([^"]+)"\s*\(actual: \d+', r"\.\"([^\"]+)\" \(actual"]
_TABLA = [r"in table '([^']+)'"]
_TIPO_LARGO = {"SQLSERVER": "NVARCHAR(4000)", "POSTGRESQL": "varchar", "ORACLE": "VARCHAR2(4000)"}


def _sql_ampliar(texto: str, ctx: Contexto, tipo_destino: str | None) -> list[str]:
    col = next((m.group(1) for p in _COLUMNA if (m := re.search(p, texto))), None)
    if not col or not tipo_destino:
        return []
    tabla = ctx.tabla_destino
    if tipo_destino == "SQLSERVER":
        return [f"ALTER TABLE {tabla} ALTER COLUMN {col} {_TIPO_LARGO['SQLSERVER']}"]
    if tipo_destino == "ORACLE":
        return [f"ALTER TABLE {tabla} MODIFY ({col} {_TIPO_LARGO['ORACLE']})"]
    return [f"ALTER TABLE {tabla} ALTER COLUMN {col} TYPE {_TIPO_LARGO['POSTGRESQL']}"]


def diagnosticar(e: BaseException, ctx: Contexto, tipo_destino: str | None = None) -> ErrorCarga:
    if isinstance(e, ErrorCarga):
        return e
    cadena = _cadena(e)
    raiz = cadena[-1]
    paso = next((getattr(x, "step", None) for x in cadena if type(x).__name__ == "PipelineStepFailed"), None)
    etapa = _ETAPA_DLT.get(paso, ctx.etapa) if paso else ctx.etapa
    if etapa == "LECTURA_ORIGEN" and ctx.etapa in ("CONEXION_ORIGEN",):
        etapa = ctx.etapa
    texto = " | ".join(dict.fromkeys(f"{type(x).__name__}: {x}".strip()[:1500] for x in reversed(cadena)
                                     if type(x).__name__ not in ("PipelineStepFailed",)))
    raiz_txt = f"{type(raiz).__name__}: {raiz}".strip()
    for patron, cat, codigo, hacer, reint in _REGLAS:
        if re.search(patron, raiz_txt, re.I | re.S) or re.search(patron, texto, re.I | re.S):
            donde = {"LECTURA_ORIGEN": f"al leer de {ctx.conexion_origen}", "CONEXION_ORIGEN": f"al conectar a {ctx.conexion_origen}",
                     "ESCRITURA_DESTINO": f"al escribir en {ctx.tabla_destino} ({ctx.conexion_destino})",
                     "ESTADO_DLT": f"al sincronizar el estado de dlt en {ctx.conexion_destino}",
                     "NORMALIZACION": "al normalizar los datos"}.get(etapa, f"en la etapa {etapa}")
            primera = str(raiz).strip().splitlines()[0][:600] if str(raiz).strip() else type(raiz).__name__
            sql = _sql_ampliar(texto, ctx, tipo_destino) if codigo == "DESBORDE_TIPO" else []
            return ErrorCarga(etapa, codigo, f"{ctx.clave_entidad}: error de {cat.lower()} {donde}: {primera}", hacer,
                              sql_sugerido=sql, original=texto[:6000], reintentable=reint)
    return ErrorCarga(etapa, "NO_CLASIFICADO", f"{ctx.clave_entidad}: falló en {etapa}: {str(raiz).strip()[:600]}",
                      "Revisa el error original y la traza en etl_error / etl_dlt.carga.", original=texto[:6000])
