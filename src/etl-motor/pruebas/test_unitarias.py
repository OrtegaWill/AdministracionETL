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
