"""Diagnóstico de errores de carga: causa raíz, si conviene reintentar y la instrucción SQL sugerida.

Cada error se clasifica en una categoría:
  RED, SERVIDOR_NO_DISPONIBLE, TIMEOUT, BLOQUEO          -> reintentables (falla transitoria)
  TIPO_DATO, ESTRUCTURA, OBJETO_NO_EXISTE, RESTRICCION,
  PERMISOS, AUTENTICACION, SINTAXIS, CONFIGURACION       -> no se reintentan: hay que corregir algo
y se arma un mensaje que dice en qué etapa falló, contra qué conexión/tabla/columna/fila y con qué valor,
qué hacer, y cuando aplica el SQL para corregir el destino.
"""
from __future__ import annotations

import re
from dataclasses import asdict, dataclass, field
from typing import Any

from . import dialectos, estructura
from .errores import ErrorConfiguracion, codigo_de

ETAPAS = {
    "CONEXION_ORIGEN": "conectar con el origen",
    "LECTURA_ORIGEN": "leer el origen",
    "CONEXION_DESTINO": "conectar con el destino",
    "ESTRUCTURA": "validar o ajustar la estructura del destino",
    "LIMPIEZA_DESTINO": "limpiar el destino (pre_truncate)",
    "ESCRITURA_DESTINO": "escribir en el destino",
    "TRANSFORMACION": "ejecutar la transformación SQL",
    "PROCEDIMIENTO": "ejecutar el procedimiento asociado",
    "PREPARACION": "preparar la carga",
}
REINTENTABLES = {"RED", "SERVIDOR_NO_DISPONIBLE", "TIMEOUT", "BLOQUEO"}


@dataclass
class Diagnostico:
    categoria: str
    causa: str
    sugerencia: str = ""
    sql_sugerido: list[str] = field(default_factory=list)
    reintentable: bool = False
    etapa: str = ""
    codigo: str | None = None
    columna: str | None = None
    fila: int | None = None
    valor: str | None = None
    error_original: str = ""

    def como_dict(self) -> dict:
        return asdict(self)

    def texto(self) -> str:
        partes = [f"[{self.categoria}] {self.causa}"]
        if self.sugerencia:
            partes.append(f"Qué hacer: {self.sugerencia}")
        if self.sql_sugerido:
            partes.append("SQL sugerido:\n" + ";\n".join(self.sql_sugerido) + ";")
        if self.error_original:
            partes.append(f"Error original ({self.codigo}): {self.error_original}")
        return "\n".join(partes)


class ErrorDiagnosticado(Exception):
    """Error que ya trae su diagnóstico (p. ej. estructura distinta en modo 'sugerir')."""

    def __init__(self, diag: Diagnostico):
        super().__init__(diag.causa)
        self.diagnostico = diag


@dataclass
class Contexto:
    """Lo que el motor sabe en el momento del error; el diagnóstico lo usa para ser específico."""
    clave_entidad: str = ""
    clave_proceso: str = ""
    id_ejecucion: int | None = None
    etapa: str = "PREPARACION"
    conexion_origen: str = ""
    conexion_destino: str = ""
    servidor_origen: str = ""
    servidor_destino: str = ""
    usuario_destino: str = ""
    tabla_origen: str = ""
    tabla_destino: str = ""
    destino: dialectos.Dialecto | None = None
    columnas_origen: list = field(default_factory=list)      # [estructura.ColumnaOrigen] ya recortadas
    columnas_destino: list | None = None                     # [estructura.ColumnaDestino]
    columnas_escritas: list[str] = field(default_factory=list)
    lote: list = field(default_factory=list)                 # filas del lote que se estaba escribiendo
    filas_previas: int = 0
    reintentos_hechos: int = 0

    def conexion_de_etapa(self) -> tuple[str, str]:
        if self.etapa in ("CONEXION_ORIGEN", "LECTURA_ORIGEN"):
            return self.conexion_origen, self.servidor_origen
        return self.conexion_destino, self.servidor_destino


# --------------------------------------------------------------------------- tablas de códigos
_RED_TXT = ("connection refused", "could not connect", "could not translate host name", "no route to host",
            "network is unreachable", "server closed the connection", "connection reset", "connection timed out",
            "timeout expired", "unable to connect", "adaptive server connection failed", "broken pipe",
            "ssl syscall error", "eof detected", "name or service not known", "temporary failure in name resolution",
            "connection to server", "terminating connection", "lost connection", "connection is closed",
            "not connected", "dpy-6005", "dpy-4011", "dpy-6000", "dpi-1080", "write to the server failed",
            "read from the server failed")
_ORA = {
    "RED": {"ORA-12170", "ORA-12541", "ORA-12543", "ORA-12545", "ORA-03113", "ORA-03114", "ORA-03135", "ORA-12537",
            "ORA-12547", "ORA-12560", "ORA-12571", "ORA-12152", "ORA-02396"},
    "SERVIDOR_NO_DISPONIBLE": {"ORA-01033", "ORA-01034", "ORA-01089", "ORA-12528", "ORA-12516", "ORA-12519", "ORA-12520"},
    "CONFIGURACION": {"ORA-12514", "ORA-12505", "ORA-12154"},
    "TIMEOUT": {"ORA-01013", "DPY-4024"},
    "BLOQUEO": {"ORA-00060", "ORA-00054", "ORA-30006"},
    "AUTENTICACION": {"ORA-01017", "ORA-28000", "ORA-28001", "ORA-01005"},
    "PERMISOS": {"ORA-01031", "ORA-01950", "ORA-01045", "ORA-01749"},
    "OBJETO_NO_EXISTE": {"ORA-00942", "ORA-04043", "ORA-06550"},
    "ESTRUCTURA": {"ORA-00904", "ORA-00913", "ORA-00947"},
    "TIPO_DATO": {"ORA-01722", "ORA-01438", "ORA-12899", "ORA-01840", "ORA-01841", "ORA-01843", "ORA-01847",
                  "ORA-01858", "ORA-01861", "ORA-01830", "ORA-01401", "ORA-22835", "ORA-01426", "ORA-01839",
                  "ORA-01850", "ORA-01851", "ORA-01852", "ORA-01410", "ORA-00932"},
    "RESTRICCION": {"ORA-01400", "ORA-00001", "ORA-02291", "ORA-02292", "ORA-02290", "ORA-01407"},
    "SINTAXIS": {"ORA-00933", "ORA-00936", "ORA-00907", "ORA-00923", "ORA-00921", "ORA-00905", "ORA-00911", "ORA-00918"},
}
_MSSQL = {
    "RED": {20009, 20002, 20004, 20006, 20017, 20020, 10054, 10060, 10061, 233, 64},
    "SERVIDOR_NO_DISPONIBLE": {40613, 40197, 40501, 4060, 945, 922},
    "TIMEOUT": {20003, 3617},
    "BLOQUEO": {1222, 1205},
    "AUTENTICACION": {18456, 18452, 18486, 18487, 18488},
    "PERMISOS": {229, 230, 262, 297, 300, 916, 15247, 1088},
    "OBJETO_NO_EXISTE": {208, 2812, 3701, 15151},
    "ESTRUCTURA": {207, 109, 110, 213, 4901},
    "TIPO_DATO": {245, 8114, 8115, 8152, 2628, 241, 242, 295, 296, 8169, 220, 232, 248, 8153, 6522, 529, 206, 257},
    "RESTRICCION": {515, 2627, 2601, 547, 548},
    "SINTAXIS": {102, 156, 105, 170, 319, 1038},
}
_PG = [
    ("TIPO_DATO", r"^(22|42804)"),
    ("RESTRICCION", r"^23"),
    ("AUTENTICACION", r"^28"),
    ("PERMISOS", r"^42501$"),
    ("OBJETO_NO_EXISTE", r"^(42P01|3F000|42883)$"),
    ("ESTRUCTURA", r"^(42703|42701)$"),
    ("SINTAXIS", r"^(42601|42P10|42803|42702|42P18)$"),
    ("BLOQUEO", r"^(55P03|40P01|40001)$"),
    ("TIMEOUT", r"^57014$"),
    ("SERVIDOR_NO_DISPONIBLE", r"^(57P01|57P02|57P03|53300|53\d\d\d)$"),
    ("RED", r"^08"),
]


def _categoria(exc: BaseException, codigo: str, texto: str) -> str:
    if isinstance(exc, ErrorConfiguracion):
        return "CONFIGURACION"
    ora = re.findall(r"(ORA-\d{5}|DPY-\d{4})", texto)
    for c in ora:
        for cat, cods in _ORA.items():
            if c in cods:
                return cat
    num = None
    args = getattr(exc, "args", ())
    if args and isinstance(args[0], int):
        num = args[0]
    else:
        m = re.search(r"\b(?:Msg|error)\s*(\d{3,5})", texto)
        num = int(m.group(1)) if m else None
    if num is not None:
        for cat, cods in _MSSQL.items():
            if num in cods:
                return cat
    if codigo and re.match(r"^[0-9A-Z]{5}$", codigo):
        for cat, patron in _PG:
            if re.match(patron, codigo):
                return cat
    t = texto.lower()
    if "lock request time out" in t or "deadlock" in t or "lock timeout" in t:
        return "BLOQUEO"
    if "statement timeout" in t or "query timeout" in t or "read timed out" in t:
        return "TIMEOUT"
    if any(x in t for x in _RED_TXT):
        return "RED"
    if "login failed" in t or "password authentication failed" in t:
        return "AUTENTICACION"
    return "DESCONOCIDO"


def _limpio(texto: str, n: int = 600) -> str:
    t = re.sub(r"\s+", " ", texto).strip()
    return t if len(t) <= n else t[:n] + "…"


# --------------------------------------------------------------------------- ubicar columna, fila y valor
def _ubicar(exc: BaseException, texto: str, ctx: Contexto) -> tuple[str | None, int | None, Any]:
    col = fila = valor = None
    diag = getattr(exc, "diag", None)
    if diag is not None:  # PostgreSQL
        col = getattr(diag, "column_name", None)
        contexto = getattr(diag, "context", None) or ""
        m = re.search(r'line (\d+), column ([^:]+)(?:: "(.*)")?', contexto)
        if m:
            fila = ctx.filas_previas + int(m.group(1))
            col = col or m.group(2).strip().strip('"')
            valor = m.group(3)
        if not valor:
            m = re.search(r'syntax for type [\w ]+: "(.*)"', texto)
            valor = m.group(1) if m else None
    m = re.search(r'column\s+"[^"]+"\."[^"]+"\."([^"]+)"\s+\(actual: (\d+), maximum: (\d+)\)', texto)  # ORA-12899
    if m:
        col = m.group(1)
    m = re.search(r'\("[^"]+"\."[^"]+"\."([^"]+)"\)', texto)  # ORA-01400
    if m and not col:
        col = m.group(1)
    m = re.search(r"column '([^']+)'\. Truncated value: '(.*?)'", texto)  # SQL Server 2628
    if m:
        col, valor = m.group(1), m.group(2)
    m = re.search(r"(?:column|columna) '([^']+)'", texto) if not col else None  # SQL Server 515
    if m:
        col = m.group(1)
    m = re.search(r"converting (?:the )?\w+ value '(.*?)' to data type (\w+)", texto)  # SQL Server 245
    if m and valor is None:
        valor = m.group(1)
    if fila is None:  # oracledb: offset = fila dentro del lote
        args = getattr(exc, "args", ())
        off = getattr(args[0], "offset", None) if args else None
        if isinstance(off, int) and ctx.lote and 0 <= off < len(ctx.lote) and off:
            fila = ctx.filas_previas + off + 1
    # Sin columna pero con valor: buscarlo en el lote
    if not col and valor is not None and ctx.lote and ctx.columnas_escritas:
        for i, f in enumerate(ctx.lote):
            for j, v in enumerate(f):
                if v is not None and str(v) == str(valor):
                    col, fila = ctx.columnas_escritas[j], fila or ctx.filas_previas + i + 1
                    break
            if col:
                break
    # Con fila pero sin columna (ORA-01722...): la primera columna cuyo valor no encaja con el tipo del destino
    if not col and fila and ctx.lote and ctx.columnas_destino:
        f = ctx.lote[fila - ctx.filas_previas - 1] if 0 < fila - ctx.filas_previas <= len(ctx.lote) else None
        if f is not None:
            tipos = {c.nombre.lower(): c.tipo_sql for c in ctx.columnas_destino}
            for j, v in enumerate(f):
                clase = estructura.clase_de_tipo_sql(tipos.get(ctx.columnas_escritas[j].lower(), ""))
                if isinstance(v, str) and clase in ("entero", "decimal", "flotante", "fecha", "fecha_hora", "fecha_hora_tz"):
                    try:
                        float(v) if clase != "fecha" and not clase.startswith("fecha_hora") else None
                        if clase.startswith("fecha"):
                            raise ValueError
                    except ValueError:
                        col, valor = ctx.columnas_escritas[j], v
                        break
    # Texto demasiado largo con columna pero sin fila (Oracle ORA-12899, SQL Server 2628): primera fila que excede el largo
    largo_max = _largo_admitido(texto, _col_destino(ctx, col))
    if col and fila is None and largo_max and ctx.lote and ctx.columnas_escritas:
        idx = next((j for j, c in enumerate(ctx.columnas_escritas) if c.lower() == col.lower()), None)
        if idx is not None:
            for i, f in enumerate(ctx.lote):
                v = f[idx]
                if v is not None and len(str(v)) > largo_max:
                    fila, valor = ctx.filas_previas + i + 1, v
                    break
    if valor is None and col and fila and ctx.lote and ctx.columnas_escritas:
        idx = next((j for j, c in enumerate(ctx.columnas_escritas) if c.lower() == col.lower()), None)
        i = fila - ctx.filas_previas - 1
        if idx is not None and 0 <= i < len(ctx.lote):
            valor = ctx.lote[i][idx]
    return col, fila, valor


def _largo_admitido(texto: str, cd) -> int | None:
    """Largo máximo de la columna: el que dice el error (PostgreSQL / Oracle) o el de su tipo en el destino."""
    if not re.search(r"too long|maximum: \d+|would be truncated|ORA-12899|ORA-01401", texto, re.I):
        return None
    m = re.search(r"character varying\((\d+)\)|maximum: (\d+)\)", texto)
    if m:
        return int(m.group(1) or m.group(2))
    m = re.search(r"\((\d+)", cd.tipo_sql) if cd else None
    return int(m.group(1)) if m else None


def _col_origen(ctx: Contexto, col: str | None):
    if not col:
        return None
    return next((c for c in ctx.columnas_origen if c.nombre.lower() == col.lower()), None)


def _col_destino(ctx: Contexto, col: str | None):
    if not col or not ctx.columnas_destino:
        return None
    return next((c for c in ctx.columnas_destino if c.nombre.lower() == col.lower()), None)


def _max_largo(ctx: Contexto, col: str) -> int | None:
    idx = next((j for j, c in enumerate(ctx.columnas_escritas) if c.lower() == col.lower()), None)
    if idx is None or not ctx.lote:
        return None
    largos = [len(str(f[idx])) for f in ctx.lote if f[idx] is not None]
    return max(largos) if largos else None


# --------------------------------------------------------------------------- diagnóstico
def diagnosticar(exc: BaseException, ctx: Contexto) -> Diagnostico:
    if isinstance(exc, ErrorDiagnosticado):
        return exc.diagnostico
    texto = str(exc)
    codigo = codigo_de(exc)
    cat = _categoria(exc, codigo, texto)
    etapa_txt = ETAPAS.get(ctx.etapa, ctx.etapa.lower())
    cx, srv = ctx.conexion_de_etapa()
    donde = f"{cx} ({srv})" if srv else cx
    d = Diagnostico(cat, "", reintentable=cat in REINTENTABLES, etapa=ctx.etapa, codigo=codigo,
                    error_original=_limpio(texto, 1500))
    reanudar = (f"python -m etl_motor ejecutar --proceso {ctx.clave_proceso} --reanudar {ctx.id_ejecucion}"
                if ctx.clave_proceso and ctx.id_ejecucion else "python -m etl_motor ejecutar --proceso <clave> --reanudar <id_ejecucion>")
    tabla = ctx.tabla_destino or "la tabla destino"
    dd = ctx.destino

    if cat == "RED":
        d.causa = f"Falla de red al {etapa_txt} {donde}: no hubo respuesta o la conexión se cortó ({_limpio(texto, 200)})."
        d.sugerencia = (f"Es una falla transitoria y la carga puede reintentarse sin cambiar nada (ya se intentó "
                        f"{ctx.reintentos_hechos + 1} vez/veces). Verifica que el servidor {srv or cx} responda (red, VPN, "
                        f"firewall, puerto) y reintenta con: {reanudar}. El orquestador lo reintenta solo si el proceso tiene reintentos.")
    elif cat == "SERVIDOR_NO_DISPONIBLE":
        d.causa = f"El servidor de {donde} rechazó la conexión porque no está disponible (arrancando, en mantenimiento o sin conexiones libres) al {etapa_txt}."
        d.sugerencia = f"Falla transitoria: espera a que el servidor esté disponible y reintenta con: {reanudar}."
    elif cat == "TIMEOUT":
        d.causa = f"Se agotó el tiempo de espera al {etapa_txt} en {donde}."
        d.sugerencia = (f"Reintentable. Si se repite, revisa el plan de la consulta de origen o aumenta "
                        f"statement_timeout_seg en motor.yaml. Reintento: {reanudar}.")
    elif cat == "BLOQUEO":
        d.causa = f"Otra sesión mantenía bloqueada {tabla} (bloqueo o deadlock) al {etapa_txt}."
        d.sugerencia = (f"Reintentable. Revisa en control.etl_bloqueo_log quién bloqueaba (usuario, aplicación y consulta) "
                        f"y, si es habitual, programa la carga fuera de ese horario o aumenta lock_timeout_seg. Reintento: {reanudar}.")
    elif cat == "AUTENTICACION":
        d.causa = f"{donde} rechazó el usuario o la contraseña al {etapa_txt}."
        d.sugerencia = f"Corrige las propiedades user/password de la conexión {cx} en etl_conexion_propiedad. No se reintenta: fallaría igual."
    elif cat == "PERMISOS":
        usuario = ctx.usuario_destino or "<usuario_etl>"
        d.causa = f"El usuario de {donde} no tiene permiso para {etapa_txt} ({_limpio(texto, 200)})."
        d.sugerencia = "Pide al DBA el permiso indicado. No se reintenta."
        if ctx.etapa in ("ESCRITURA_DESTINO", "LIMPIEZA_DESTINO", "ESTRUCTURA") and ctx.tabla_destino:
            d.sql_sugerido = [f"GRANT SELECT, INSERT, DELETE{', TRUNCATE' if isinstance(dd, dialectos.PostgreSQL) else ''} ON {ctx.tabla_destino} TO {usuario}"]
            if ctx.etapa == "ESTRUCTURA":
                d.sql_sugerido.append(f"GRANT ALTER ON {ctx.tabla_destino} TO {usuario}" if not isinstance(dd, dialectos.PostgreSQL)
                                      else f"ALTER TABLE {ctx.tabla_destino} OWNER TO {usuario}")
    elif cat == "OBJETO_NO_EXISTE":
        if ctx.etapa in ("LECTURA_ORIGEN", "CONEXION_ORIGEN"):
            d.causa = f"La consulta de origen usa una tabla, vista o función que no existe en {donde}: {_limpio(texto, 200)}"
            d.sugerencia = f"Corrige esquema_origen/objeto_origen o query_origen de {ctx.clave_entidad}, o crea el objeto en el origen."
        else:
            d.causa = f"El objeto {tabla} no existe en {donde}."
            d.sugerencia = "Actívale auto_crear_destino a la configuración (o crear_destino_si_no_existe en motor.yaml) o créalo a mano."
            if dd and ctx.columnas_origen:
                d.sql_sugerido = [estructura.sql_crear(dd, ctx.tabla_destino, ctx.columnas_origen)]
    elif cat == "ESTRUCTURA":
        if ctx.etapa in ("LECTURA_ORIGEN",):
            d.causa = f"La consulta de origen de {ctx.clave_entidad} usa una columna que no existe en {donde}: {_limpio(texto, 200)}"
            d.sugerencia = "Corrige query_origen o expresion_delta en etl_configuracion."
        else:
            d.causa = f"La estructura de {tabla} no coincide con la del origen: {_limpio(texto, 200)}"
            if dd and ctx.columnas_origen and ctx.columnas_destino is not None:
                comp = estructura.comparar(dd, ctx.columnas_origen, ctx.columnas_destino)
                if comp.faltantes:
                    d.causa += f" Faltan en el destino: {', '.join(c.nombre for c in comp.faltantes)}."
                    d.sql_sugerido = estructura.sql_agregar(dd, ctx.tabla_destino, comp.faltantes)
            d.sugerencia = "Agrega los campos faltantes en el destino (SQL sugerido) o usa columnas_faltantes: agregar en motor.yaml."
    elif cat == "TIPO_DATO":
        col, fila, valor = _ubicar(exc, texto, ctx)
        d.columna, d.fila, d.valor = col, fila, (None if valor is None else str(valor)[:200])
        co, cd = _col_origen(ctx, col), _col_destino(ctx, col)
        donde_fila = f" en la fila {fila} de la carga" if fila else ""
        val_txt = f" el valor '{d.valor}'" if d.valor is not None else " un valor"
        if col:
            tipos = f" (destino {cd.tipo_sql if cd else '?'}; origen {co.tipo.describir() if co else '?'})"
            d.causa = f"Error de tipo de datos al {etapa_txt} {tabla}: la columna {col}{tipos} recibió{val_txt}{donde_fila} que no cabe en ese tipo."
        else:
            d.causa = f"Error de tipo de datos al {etapa_txt} {tabla}{donde_fila}: {_limpio(texto, 250)}"
            if dd and ctx.columnas_origen and ctx.columnas_destino:
                comp = estructura.comparar(dd, ctx.columnas_origen, ctx.columnas_destino)
                if comp.tipos_distintos:
                    d.causa += " Columnas con tipos incompatibles entre origen y destino: " + ", ".join(
                        f"{o.nombre} (origen {o.tipo.describir()} -> destino {t.tipo_sql})" for o, t in comp.tipos_distintos) + "."
        m = re.search(r"value too long for type character varying\((\d+)\)|maximum: (\d+)\)|would be truncated", texto)
        if m:
            largo = _max_largo(ctx, col) if col else None
            admite = _largo_admitido(texto, _col_destino(ctx, col))
            d.causa = (f"Texto demasiado largo para {tabla}.{col or '?'}{donde_fila}: el valor"
                       f"{' ' + repr(d.valor) if d.valor else ''} mide {len(d.valor) if d.valor else (largo or '?')} caracteres "
                       f"y la columna admite {admite or 'menos'}.")
            d.sugerencia = "Amplía la columna en el destino (SQL sugerido) o recorta el dato en query_origen."
            if dd and col:
                d.sql_sugerido = [estructura.sql_cambiar_tipo(dd, ctx.tabla_destino, col, estructura.tipo_texto(dd, max(largo or 0, len(d.valor or "")) or None))]
        else:
            d.sugerencia = ("Corrige el dato en el origen o convierte la columna en query_origen (CAST) al tipo del destino; "
                            "o, si el destino está mal definido, cambia su tipo (SQL sugerido). No se reintenta: fallaría igual.")
            if dd and col and co and co.tipo.clase != "desconocido":
                d.sql_sugerido = [estructura.sql_cambiar_tipo(dd, ctx.tabla_destino, col, estructura.tipo_sql(dd, co.tipo))]
    elif cat == "RESTRICCION":
        col, fila, valor = _ubicar(exc, texto, ctx)
        d.columna, d.fila = col, fila
        cd = _col_destino(ctx, col)
        if re.search(r"(^23502$)|ORA-01400|ORA-01407|^515$|null value|cannot insert (the value )?null", f"{codigo} {texto}", re.I) or codigo in ("23502", "515"):
            sin_origen = col and not _col_origen(ctx, col)
            d.causa = (f"La columna {tabla}.{col or '?'} es obligatoria (NOT NULL) y "
                       + ("no viene del origen." if sin_origen else f"llegó vacía{' en la fila ' + str(fila) if fila else ''}."))
            d.sugerencia = "Permite nulos o dale un valor por defecto en el destino, o llena el dato en query_origen."
            if dd and col:
                d.sql_sugerido = [f"ALTER TABLE {ctx.tabla_destino} ALTER COLUMN {dd.ident(col)} DROP NOT NULL"
                                  if isinstance(dd, dialectos.PostgreSQL) else
                                  f"ALTER TABLE {ctx.tabla_destino} MODIFY ({dd.ident(col)} NULL)" if isinstance(dd, dialectos.Oracle) else
                                  f"ALTER TABLE {ctx.tabla_destino} ALTER COLUMN {dd.ident(col)} {cd.tipo_sql if cd else '<tipo>'} NULL"]
        elif re.search(r"23505|ORA-00001|2627|2601|duplicate key|unique", f"{codigo} {texto}", re.I):
            d.causa = f"Registro duplicado en {tabla}: viola una llave única o primaria ({_limpio(texto, 250)})."
            d.sugerencia = ("El destino ya tiene esas llaves. Activa pre_truncate en la configuración, usa un hook de "
                            "sincronización (sp_sync_tabla) o corrige los duplicados del origen.")
        else:
            d.causa = f"Se violó una restricción (llave foránea o CHECK) en {tabla}: {_limpio(texto, 250)}"
            d.sugerencia = "Carga primero la tabla referenciada (orden_ejecucion) o corrige el dato en el origen."
    elif cat == "SINTAXIS":
        d.causa = f"Error de sintaxis al {etapa_txt} en {donde}: {_limpio(texto, 300)}"
        d.sugerencia = (f"Corrige query_origen de {ctx.clave_entidad} (puedes probarla en Exploración ETL)."
                        if ctx.etapa in ("LECTURA_ORIGEN", "TRANSFORMACION") else "Revisa el SQL del procedimiento o de la configuración.")
    elif cat == "CONFIGURACION":
        d.causa = f"Configuración incompleta o inválida de {ctx.clave_entidad}: {texto}"
        d.sugerencia = "Corrige los metadatos en la app de administración (Diagnóstico muestra el mismo hallazgo). No se reintenta."
        if re.search(r"ORA-12514|ORA-12505|ORA-12154", texto):
            d.causa = f"El servicio o SID de Oracle indicado en {cx} no existe en el listener ({_limpio(texto, 150)})."
            d.sugerencia = f"Corrige service_name/sid de la conexión {cx} en etl_conexion_propiedad."
    else:
        d.causa = f"Error no clasificado al {etapa_txt} ({donde}): {_limpio(texto, 400)}"
        d.sugerencia = "Revisa el detalle técnico en etl_error.detalle_error y el log del motor."
    return d
