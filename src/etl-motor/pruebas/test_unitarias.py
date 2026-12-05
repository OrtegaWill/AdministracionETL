import datetime as dt
import decimal

import pytest

from etl_motor import dialectos
from etl_motor.errores import ErrorConfiguracion, es_transitorio
from etl_motor.motor import Motor, columnas_a_cargar, formatear_delta, sustituir


def test_sustituir_marcadores_y_respeta_casts():
    sql = "SELECT * FROM t WHERE f > :LAST_DELTA AND x::text = 'a' AND id = :ID_EJECUCION"
    r = sustituir(sql, {"LAST_DELTA": "2026-01-01 00:00:00", "ID_EJECUCION": 7})
    assert r == "SELECT * FROM t WHERE f > '2026-01-01 00:00:00' AND x::text = 'a' AND id = 7"


def test_sustituir_escapa_comillas():
    assert sustituir("x = :LAST_DELTA", {"LAST_DELTA": "O'Brien"}) == "x = 'O''Brien'"


def test_sustituir_sin_valor_es_error_de_configuracion():
    with pytest.raises(ErrorConfiguracion):
        sustituir("x = :ID_CORRIDA", {})


def test_formatear_delta():
    assert formatear_delta(dt.datetime(2026, 1, 2, 3, 4, 5)) == "2026-01-02 03:04:05"
    assert formatear_delta(dt.datetime(2026, 1, 2, 3, 4, 5, 120)) == "2026-01-02 03:04:05.000120"
    assert formatear_delta(dt.date(2026, 1, 2)) == "2026-01-02"
    assert formatear_delta(decimal.Decimal("100")) == "100"
    assert formatear_delta(42) == "42"


def test_alias_de_propiedades():
    props = {"db_name": "dwh", "host": "h", "port": ""}
    assert dialectos.propiedad(props, "database") == "dwh"
    assert dialectos.propiedad(props, "port", requerida=False) is None
    with pytest.raises(ErrorConfiguracion):
        dialectos.propiedad(props, "user", clave_conexion="CX")


def test_identificadores_por_motor():
    assert dialectos.PostgreSQL().tabla("Landing", "TB_X") == '"landing"."tb_x"'
    assert dialectos.Oracle().tabla("fin", "polizas") == '"FIN"."POLIZAS"'
    assert dialectos.SQLServer().tabla("dbo", "Empleados") == "[dbo].[Empleados]"
    assert dialectos.PostgreSQL().ident("Mi Columna") == '"Mi Columna"'


def test_tipo_no_soportado():
    with pytest.raises(ErrorConfiguracion):
        dialectos.para_tipo("S3", "CX_S3")
    assert isinstance(dialectos.para_tipo("postgres"), dialectos.PostgreSQL)


def test_indice_delta():
    assert Motor._indice_delta("t.FECHA_MODIFICACION", ["id", "fecha_modificacion"]) == 1
    assert Motor._indice_delta("coalesce(a,b)", ["a", "b"]) is None


class _E(Exception):
    def __init__(self, msg, sqlstate=None):
        super().__init__(msg)
        self.sqlstate = sqlstate


def test_transitorios():
    assert es_transitorio(_E("x", "40P01"))
    assert es_transitorio(_E("canceling statement due to lock timeout", "55P03"))
    assert not es_transitorio(_E("relation does not exist", "42P01"))
    assert not es_transitorio(ErrorConfiguracion("timeout en la configuración"))


def test_num_columnas_resta_quita_las_finales():
    assert columnas_a_cargar(["a", "b", "c"], None) == ["a", "b", "c"]
    assert columnas_a_cargar(["a", "b", "c"], 0) == ["a", "b", "c"]
    assert columnas_a_cargar(["a", "b", "c"], 1) == ["a", "b"]
    assert columnas_a_cargar(["a", "b", "c"], 2) == ["a"]
    with pytest.raises(ErrorConfiguracion):
        columnas_a_cargar(["a", "b"], 2)
    with pytest.raises(ErrorConfiguracion):
        columnas_a_cargar(["a", "b"], -1)


# ----------------------------------------------------------------------------- estructura y diagnóstico
from etl_motor import estructura  # noqa: E402
from etl_motor.diagnostico import Contexto, diagnosticar  # noqa: E402
from etl_motor.errores import ErrorMotor  # noqa: E402

PG, MS, ORA = dialectos.PostgreSQL(), dialectos.SQLServer(), dialectos.Oracle()


def _col(nombre, clase, **kw):
    return estructura.ColumnaOrigen(nombre, estructura.TipoLogico(clase, **kw))


def test_tipos_sin_definir_quedan_como_varchar():
    assert estructura.tipo_sql(PG, estructura.DESCONOCIDO) == "varchar"
    assert estructura.tipo_sql(MS, estructura.DESCONOCIDO) == "NVARCHAR(MAX)"
    assert estructura.tipo_sql(ORA, estructura.DESCONOCIDO) == "VARCHAR2(4000)"


def test_tipos_por_motor():
    dec = estructura.TipoLogico("decimal", precision=12, escala=2)
    assert [estructura.tipo_sql(d, dec) for d in (PG, MS, ORA)] == ["numeric(12,2)", "DECIMAL(12,2)", "NUMBER(12,2)"]
    txt = estructura.TipoLogico("texto", longitud=30)
    assert [estructura.tipo_sql(d, txt) for d in (PG, MS, ORA)] == ["varchar(30)", "NVARCHAR(30)", "VARCHAR2(30 CHAR)"]
    # PostgreSQL -> PostgreSQL copia el tipo exacto
    assert estructura.tipo_sql(PG, estructura.TipoLogico("fecha_hora", nativo="timestamp(6)", motor_nativo="POSTGRESQL")) == "timestamp(6)"


def test_comparar_y_sql_para_agregar_faltantes():
    origen = [_col("id", "entero"), _col("monto", "decimal", precision=12, escala=2), _col("nota", "desconocido")]
    destino = [estructura.ColumnaDestino("ID", "integer"), estructura.ColumnaDestino("extra", "text", nullable=False)]
    comp = estructura.comparar(PG, origen, destino)
    assert [c.nombre for c in comp.faltantes] == ["monto", "nota"]
    assert [c.nombre for c in comp.obligatorias_sin_origen] == ["extra"]
    assert estructura.sql_agregar(PG, "landing.t", comp.faltantes) == [
        'ALTER TABLE landing.t ADD COLUMN "monto" numeric(12,2)', 'ALTER TABLE landing.t ADD COLUMN "nota" varchar']
    assert estructura.sql_agregar(ORA, "FIN.T", comp.faltantes) == ['ALTER TABLE FIN.T ADD ("MONTO" NUMBER(12,2))', 'ALTER TABLE FIN.T ADD ("NOTA" VARCHAR2(4000))']
    assert estructura.sql_agregar(MS, "dbo.T", comp.faltantes)[0].startswith("ALTER TABLE dbo.T ADD [monto] DECIMAL(12,2)")


def test_comparar_detecta_tipos_incompatibles():
    comp = estructura.comparar(PG, [_col("codigo", "texto", longitud=10)], [estructura.ColumnaDestino("codigo", "integer")])
    assert len(comp.tipos_distintos) == 1 and not comp.faltantes


class _ErrPg(Exception):
    def __init__(self, msg, sqlstate):
        super().__init__(msg)
        self.sqlstate = sqlstate


@pytest.mark.parametrize("exc,categoria,reintentable", [
    (_ErrPg('connection failed: connection to server at "10.0.0.5", port 5432 failed: Connection refused', "08006"), "RED", True),
    (_ErrPg("canceling statement due to lock timeout", "55P03"), "BLOQUEO", True),
    (_ErrPg('invalid input syntax for type integer: "X-12"', "22P02"), "TIPO_DATO", False),
    (_ErrPg('column "monto" of relation "t" does not exist', "42703"), "ESTRUCTURA", False),
    (_ErrPg('relation "landing.t" does not exist', "42P01"), "OBJETO_NO_EXISTE", False),
    (_ErrPg('password authentication failed for user "etl"', "28P01"), "AUTENTICACION", False),
    (Exception("ORA-12170: TNS:Connect timeout occurred"), "RED", True),
    (Exception("ORA-01722: invalid number"), "TIPO_DATO", False),
    (Exception("ORA-00942: table or view does not exist"), "OBJETO_NO_EXISTE", False),
    (ErrorMotor("x", codigo="ETL"), "DESCONOCIDO", False),
])
def test_categorias_de_error(exc, categoria, reintentable):
    d = diagnosticar(exc, Contexto(clave_entidad="E", clave_proceso="P", id_ejecucion=9, etapa="ESCRITURA_DESTINO",
                                   conexion_destino="CX", servidor_destino="h:5432"))
    assert (d.categoria, d.reintentable) == (categoria, reintentable), d
    assert d.causa and d.sugerencia


def test_error_de_red_sugiere_reanudar():
    d = diagnosticar(_ErrPg("server closed the connection unexpectedly", "08006"),
                     Contexto(clave_proceso="PRC", id_ejecucion=42, etapa="LECTURA_ORIGEN", conexion_origen="CX_O", servidor_origen="srv:1433"))
    assert "CX_O (srv:1433)" in d.causa
    assert "python -m etl_motor ejecutar --proceso PRC --reanudar 42" in d.sugerencia


# ----------------------------------------------------------------------------- programación desde etl_proceso
from etl_motor.configuracion import ConfigProcesoOrq, programacion_de  # noqa: E402


def test_programacion_columnas_sobre_yaml():
    yaml = {"P": ConfigProcesoOrq(cron="0 1 * * *", reintentos=5, timeout_min=30)}
    fila = {"clave_proceso": "P", "programacion_cron": "0  2 * * 1-5", "depende_de": "A, B;C", "reintentos": 0,
            "espera_reintento_min": None, "timeout_min": None}
    c = programacion_de(fila, yaml)
    assert (c.cron, c.depende_de, c.reintentos, c.timeout_min) == ("0 2 * * 1-5", ["A", "B", "C"], 0, 30)
    assert yaml["P"].cron == "0 1 * * *"   # no modifica el YAML


def test_programacion_sin_columnas_usa_yaml_y_omisiones():
    assert programacion_de({"clave_proceso": "X"}, {}).cron is None
    assert programacion_de({"clave_proceso": "P"}, {"P": ConfigProcesoOrq(cron="*/5 * * * *")}).cron == "*/5 * * * *"


def test_programacion_cron_invalido():
    with pytest.raises(ErrorConfiguracion):
        programacion_de({"clave_proceso": "P", "programacion_cron": "todos los días"}, {})


def test_pool_por_conexion():
    from etl_motor.exportar import cupo, nombre_pool
    assert nombre_pool("CX SQL-RH/1") == "etl_cx_cx_sql-rh_1"
    assert (cupo({"max_paralelo": "3"}, 4), cupo({}, 4), cupo({"max_paralelo": "x"}, 4), cupo({"max_paralelo": "0"}, 4)) == (3, 4, 4, 1)
