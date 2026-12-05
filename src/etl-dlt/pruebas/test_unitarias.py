import datetime as dt
import decimal

import pyarrow as pa
import pytest

from etl_dlt.carga import a_arrow, columnas_a_cargar, indice_delta, inferir_tipos, sustituir
from etl_dlt.errores import Contexto, ErrorCarga, diagnosticar
from etl_dlt.nombres import NamingConvention


def test_columnas_resta():
    assert columnas_a_cargar(["a", "b", "c"], 0) == ["a", "b", "c"]
    assert columnas_a_cargar(["a", "b", "c"], None) == ["a", "b", "c"]
    assert columnas_a_cargar(["a", "b", "c"], 2) == ["a"]
    with pytest.raises(ErrorCarga) as e:
        columnas_a_cargar(["a", "b"], 2)
    assert e.value.codigo == "CFG_COLUMNAS_RESTA"
    with pytest.raises(ErrorCarga):
        columnas_a_cargar(["a"], -1)


def test_marcadores():
    assert sustituir("SELECT * FROM t WHERE f > :LAST_DELTA AND x::int = 1", {"LAST_DELTA": "2026-01-01"}) == \
        "SELECT * FROM t WHERE f > '2026-01-01' AND x::int = 1"
    assert sustituir("SELECT :ID_EJECUCION", {"ID_EJECUCION": 7}) == "SELECT 7"
    with pytest.raises(ErrorCarga):
        sustituir("SELECT :LAST_DELTA", {})


def test_indice_delta():
    assert indice_delta("t.FECHA_MODIFICACION", ["id", "fecha_modificacion"]) == 1
    assert indice_delta('"Fecha"', ["Fecha"]) == 0
    assert indice_delta("coalesce(a,b)", ["a"]) is None


def test_nombres():
    n = NamingConvention()
    assert [n.normalize_identifier(x) for x in ["ID_EMPLEADO", "Nombre Completo", "Año", "montoTotal", "fecha-alta"]] == \
        ["id_empleado", "nombre_completo", "año", "montototal", "fecha_alta"]
    assert not n.is_case_sensitive


def test_tipos_y_columna_sin_tipo():
    filas = [(1, None, decimal.Decimal("1.50"), dt.datetime(2026, 1, 1, 10), "x"),
             (2, None, decimal.Decimal("2.125"), dt.datetime(2026, 1, 2), None)]
    cols = ["id", "vacia", "monto", "fecha", "txt"]
    tipos, hints = inferir_tipos(cols, filas, None)
    assert hints["vacia"]["data_type"] == "text"
    assert hints["monto"] == {"data_type": "decimal", "precision": 38, "scale": 10, "nullable": True}
    assert hints["fecha"]["timezone"] is False
    t = a_arrow(cols, tipos, filas, list(range(5)))
    assert t.schema.field("vacia").type == pa.string()
    # una columna que empezó vacía y luego trae números se carga como texto
    t2 = a_arrow(cols, tipos, [(3, 99, decimal.Decimal("1"), None, None)], list(range(5)))
    assert t2.column("vacia").to_pylist() == ["99"]


def test_numero_oracle_entero_por_descripcion():
    desc = [("ID", None, None, None, 10, 0, True)]
    tipos, hints = inferir_tipos(["ID"], [(decimal.Decimal("5"),)], desc)
    assert hints["ID"]["data_type"] == "bigint"
    assert a_arrow(["ID"], tipos, [(decimal.Decimal("5"),)], [0]).column("ID").to_pylist() == [5]


def test_tipo_cambiante_es_error_descriptivo():
    tipos, _ = inferir_tipos(["n"], [(1,)], None)
    with pytest.raises(ErrorCarga) as e:
        a_arrow(["n"], tipos, [("no es número",)], [0])
    assert e.value.codigo == "TIPO_CAMBIANTE" and "CAST" in e.value.que_hacer


def test_diagnostico_red_y_permisos():
    ctx = Contexto(clave_entidad="X", conexion_origen="CX")
    d = diagnosticar(Exception("connection to server failed: Connection refused"), ctx)
    assert d.codigo == "SIN_CONEXION" and d.reintentable
    d = diagnosticar(Exception("ORA-01031: insufficient privileges"), ctx)
    assert d.codigo == "PERMISOS" and not d.reintentable
    d = diagnosticar(Exception("String or binary data would be truncated in table 'db.dbo.T', column 'C'."),
                     Contexto(clave_entidad="X", tabla_destino="dbo.T"), "SQLSERVER")
    assert d.sql_sugerido == ["ALTER TABLE dbo.T ALTER COLUMN C NVARCHAR(4000)"]
