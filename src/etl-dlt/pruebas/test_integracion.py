"""Pruebas de integración de la PoC dlt contra PostgreSQL 18, SQL Server 2022 y Oracle Free 23 (contenedores locales).

    docker compose -f database/dev/docker-compose.yml up -d
    docker compose -f src/etl-dlt/pruebas/docker-compose.yml up -d
    pytest pruebas -v
"""
from __future__ import annotations

import pytest

from etl_dlt import Opciones, cargar

from . import preparar as P

pytestmark = pytest.mark.integracion


def _pg_disponible() -> bool:
    try:
        P.pg("etl_control").close()
        return True
    except Exception:
        return False


if not _pg_disponible():
    pytest.skip("Sin PostgreSQL de pruebas (database/dev/docker-compose.yml)", allow_module_level=True)


@pytest.fixture(scope="module")
def ids():
    P.preparar_pg()
    P.preparar_mssql()
    P.preparar_oracle()
    P.preparar_destinos()
    return P.preparar_metadatos()


def run(entidad, **kw):
    return cargar(P.CONTROL_DSN, clave_entidad=entidad, opciones=Opciones(**kw) if kw else None)


def pgq(sql, params=(), db="etl_control"):
    with P.pg(db) as c:
        cur = c.execute(sql, params)
        return cur.fetchall() if cur.description else []


def msq(sql):
    c = P.mssql("rh_dlt")
    cur = c.cursor()
    cur.execute(sql)
    r = cur.fetchall()
    c.close()
    return r


def oraq(sql):
    c = P.oracle()
    cur = c.cursor()
    cur.execute(sql)
    r = cur.fetchall()
    c.close()
    return r


def columnas_pg(esquema, tabla):
    return [r[0] for r in pgq("""SELECT column_name FROM information_schema.columns WHERE table_schema = %s AND table_name = %s
                                 ORDER BY ordinal_position""", (esquema, tabla))]


# ------------------------------------------------------------------------------------------------ consultas libres
def test_consulta_libre_nombres_y_columnas_resta(ids):
    r = run("PRUEBA_DLT_CLIENTES")
    assert r.estado == "OK", r.error
    assert r.filas_leidas == r.filas_cargadas == 3
    assert r.columnas_omitidas == ["fec_extraccion", "marca"]
    # nombres normalizados como identificadores sin comillas, conservando acentos y ñ; sin _dlt_load_id/_dlt_id
    assert columnas_pg("dlt_landing", "tb_clientes") == ["id_cliente", "nombre_completo", "año", "montototal", "fecha_alta",
                                                         "activo", "notas"]
    tipos = dict(pgq("""SELECT column_name, data_type FROM information_schema.columns
                        WHERE table_schema = 'dlt_landing' AND table_name = 'tb_clientes'"""))
    assert tipos["notas"] == "character varying"        # columna sin valores -> varchar
    assert tipos["montototal"] == "numeric"
    assert pgq("SELECT nombre_completo FROM dlt_landing.tb_clientes WHERE id_cliente = 20")[0][0] == "José Ñúñez"
    # replace: correr de nuevo no duplica
    assert run("PRUEBA_DLT_CLIENTES").estado == "OK"
    assert pgq("SELECT count(*) FROM dlt_landing.tb_clientes")[0][0] == 3


# ------------------------------------------------------------------------------------------------ delta
def test_delta_con_checkpoint_y_columna_restada(ids):
    r = run("PRUEBA_DLT_VENTAS_DELTA")
    assert r.estado == "OK", r.error
    assert (r.filas_cargadas, r.delta_nuevo) == (5, "2026-11-05 10:00:00")
    assert "fecha_modificacion" not in columnas_pg("dlt_landing", "tb_ventas_delta")
    cp = pgq("SELECT valor_delta FROM control.etl_checkpoint WHERE id_configuracion = %s ORDER BY id_checkpoint DESC",
             (ids["PRUEBA_DLT_VENTAS_DELTA"],))
    assert cp[0][0] == "2026-11-05 10:00:00"
    # cambios en el origen: una fila nueva y una modificada
    pgq("INSERT INTO public.ventas VALUES (6,'2026-11-06',30,60.00,'2026-11-06 08:00:00.5')", db="ventas_dlt")
    pgq("UPDATE public.ventas SET monto = 80, fecha_modificacion = '2026-11-07 09:00:00' WHERE id_venta = 4", db="ventas_dlt")
    r = run("PRUEBA_DLT_VENTAS_DELTA")
    assert (r.estado, r.filas_cargadas, r.delta_anterior, r.delta_nuevo) == ("OK", 2, "2026-11-05 10:00:00", "2026-11-07 09:00:00")
    assert pgq("SELECT count(*) FROM dlt_landing.tb_ventas_delta")[0][0] == 7     # append
    # sin cambios: 0 filas, el checkpoint no se mueve
    r = run("PRUEBA_DLT_VENTAS_DELTA")
    assert (r.estado, r.filas_cargadas, r.delta_nuevo) == ("OK", 0, None)
    # D5: el administrador edita el checkpoint en la pantalla -> la siguiente carga parte de ahí
    pgq("""INSERT INTO control.etl_checkpoint (id_configuracion, id_ejecucion, valor_delta, fecha_actualizacion)
           SELECT %s, max(id_ejecucion), '2026-11-04 00:00:00', clock_timestamp() FROM control.etl_ejecucion""",
        (ids["PRUEBA_DLT_VENTAS_DELTA"],))
    r = run("PRUEBA_DLT_VENTAS_DELTA")
    assert (r.filas_cargadas, r.delta_anterior) == (3, "2026-11-04 00:00:00")   # ids 4 (modificado), 5 y 6


def test_delta_sin_marcador_envuelve_la_consulta(ids):
    r = run("PRUEBA_DLT_VENTAS_OBJ")
    assert (r.estado, r.filas_cargadas) == ("OK", 6), r.error
    assert "WHERE" not in r.sql_origen                     # primera vez sin checkpoint: completa
    r = run("PRUEBA_DLT_VENTAS_OBJ")
    assert "WHERE fecha_modificacion > '2026-11-07 09:00:00'" in r.sql_origen
    assert (r.estado, r.filas_cargadas) == ("OK", 0)
    tipo = pgq("""SELECT data_type FROM information_schema.columns WHERE table_schema = 'dlt_landing'
                  AND table_name = 'tb_ventas_obj' AND column_name = 'fecha_modificacion'""")[0][0]
    assert tipo == "timestamp without time zone"           # naive se queda naive (dlt por omisión usaría timestamptz)


# ------------------------------------------------------------------------------------------------ cruce de motores
@pytest.mark.parametrize("entidad, cuenta", [
    ("PRUEBA_DLT_EMPLEADOS_SQL_PG", lambda: pgq("SELECT count(*) FROM dlt_landing.tb_empleados")[0][0]),
    ("PRUEBA_DLT_POLIZAS_ORA_PG", lambda: pgq("SELECT count(*) FROM dlt_landing.tb_polizas")[0][0]),
    ("PRUEBA_DLT_POLIZAS_ORA_SQL", lambda: msq("SELECT count(*) FROM dbo.polizas_desde_ora")[0][0]),
    ("PRUEBA_DLT_CLIENTES_PG_ORA", lambda: oraq("SELECT count(*) FROM CLIENTES_ORA")[0][0]),
    ("PRUEBA_DLT_EMPLEADOS_SQL_ORA", lambda: oraq("SELECT count(*) FROM EMPLEADOS_ORA")[0][0]),
])
def test_cruce_de_motores(ids, entidad, cuenta):
    r = run(entidad)
    assert r.estado == "OK", r.error
    assert r.filas_cargadas == cuenta() > 0


def test_tipos_en_oracle(ids):
    run("PRUEBA_DLT_CLIENTES_PG_ORA")
    tipos = dict(oraq("SELECT column_name, data_type FROM user_tab_columns WHERE table_name = 'CLIENTES_ORA'"))
    assert tipos["NOMBRE_COMPLETO"] == "VARCHAR2"           # no CLOB
    assert tipos["FECHA_ALTA"].startswith("TIMESTAMP(6) WITH")
    assert oraq("SELECT NOMBRE_COMPLETO FROM CLIENTES_ORA WHERE ID_CLIENTE = 20")[0][0] == "José Ñúñez"


def test_delta_sqlserver_a_oracle(ids):
    r = run("PRUEBA_DLT_EMPLEADOS_SQL_ORA")
    assert r.estado == "OK"
    m = P.mssql("rh_dlt")
    m.cursor().execute("INSERT INTO dbo.EMPLEADOS VALUES (4, N'Nuevo', 1, '2026-01-01', 1, '2026-12-01 10:00:00.250')")
    m.close()
    r = run("PRUEBA_DLT_EMPLEADOS_SQL_ORA")
    assert (r.filas_cargadas, r.delta_nuevo) == (1, "2026-12-01 10:00:00.250000")


# ------------------------------------------------------------------------------------------------ evolución de esquema
def test_destino_existente_en_mayusculas_y_columnas_nuevas(ids):
    r = run("PRUEBA_DLT_VENTAS_PG_SQL")
    assert r.estado == "OK", r.error
    cols = [x[0] for x in msq("""SELECT column_name FROM information_schema.columns WHERE table_name = 'VENTAS_DESTINO'
                                 ORDER BY ordinal_position""")]
    assert cols[:2] == ["ID_VENTA", "FECHA_VENTA"]          # las del DBA se respetan y se llenan
    assert {"id_cliente", "monto", "fecha_modificacion"} <= set(cols)
    assert msq("SELECT count(*) FROM dbo.VENTAS_DESTINO WHERE ID_VENTA IS NOT NULL")[0][0] == 6
    # aparece una columna nueva en el origen (sin valores en el primer lote -> varchar)
    pgq("ALTER TABLE public.ventas ADD COLUMN canal varchar(20)", db="ventas_dlt")
    r = run("PRUEBA_DLT_VENTAS_PG_SQL")
    assert r.estado == "OK", r.error
    tipo = msq("SELECT data_type FROM information_schema.columns WHERE table_name = 'VENTAS_DESTINO' AND column_name = 'canal'")
    assert tipo[0][0] == "nvarchar"
    pgq("ALTER TABLE public.ventas DROP COLUMN canal", db="ventas_dlt")


# ------------------------------------------------------------------------------------------------ trazabilidad
def test_trazabilidad_y_tablas_dlt(ids):
    r = run("PRUEBA_DLT_EMPLEADOS_SQL_PG")
    fila = pgq("""SELECT estado, load_id, filas_cargadas, tabla_destino FROM etl_dlt.carga
                  WHERE id_configuracion = %s ORDER BY id_carga DESC LIMIT 1""", (ids["PRUEBA_DLT_EMPLEADOS_SQL_PG"],))[0]
    n = msq("SELECT count(*) FROM dbo.EMPLEADOS")[0][0]
    assert fila == ("OK", r.load_id, n, "dlt_landing.tb_empleados")
    assert pgq("SELECT status FROM dlt_landing._dlt_loads WHERE load_id = %s", (r.load_id,))[0][0] == 0
    det = pgq("""SELECT d.estado, d.registros_insertados, e.estado FROM control.etl_ejecucion_detalle d
                 JOIN control.etl_ejecucion e USING (id_ejecucion) WHERE e.id_ejecucion = %s""", (r.id_ejecucion,))
    assert det == [("OK", n, "OK")]


def test_columnas_dlt_opcionales(ids):
    r = run("PRUEBA_DLT_CLIENTES_TRAZA", columnas_dlt=True)
    assert r.estado == "OK", r.error
    cols = columnas_pg("dlt_landing", "tb_clientes_traza")
    assert "_dlt_load_id" in cols and "_dlt_id" in cols
    assert pgq("SELECT DISTINCT _dlt_load_id FROM dlt_landing.tb_clientes_traza")[0][0] == r.load_id


# ------------------------------------------------------------------------------------------------ errores
@pytest.mark.parametrize("entidad, etapa, codigo", [
    ("PRUEBA_DLT_ERR_COLUMNA", "LECTURA_ORIGEN", "COLUMNA_NO_EXISTE"),
    ("PRUEBA_DLT_ERR_RED", "CONEXION_ORIGEN", "SIN_CONEXION"),
    ("PRUEBA_DLT_ERR_SIN_DESTINO", "ESTRUCTURA", "DESTINO_NO_EXISTE"),
    ("PRUEBA_DLT_ERR_LARGO", "ESCRITURA_DESTINO", "DESBORDE_TIPO"),
    ("PRUEBA_DLT_ERR_RESTA", "PREPARACION", "CFG_COLUMNAS_RESTA"),
    ("PRUEBA_DLT_ERR_TRANSFORM", "PREPARACION", "TAREA_NO_SOPORTADA"),
])
def test_errores_descriptivos(ids, entidad, etapa, codigo):
    r = run(entidad)
    assert r.estado == "ERROR"
    assert (r.error["etapa"], r.error["codigo"]) == (etapa, codigo), r.error
    assert r.error["que_hacer"]
    e = pgq("""SELECT x.origen_error, x.codigo_error FROM control.etl_error x
               JOIN control.etl_ejecucion_detalle d USING (id_ejecucion_detalle) WHERE d.id_ejecucion = %s""", (r.id_ejecucion,))
    assert e == [(etapa, codigo)]
    assert pgq("SELECT estado FROM control.etl_ejecucion WHERE id_ejecucion = %s", (r.id_ejecucion,))[0][0] == "ERROR"
    assert pgq("SELECT count(*) FROM control.etl_checkpoint c JOIN control.etl_configuracion f USING (id_configuracion) "
               "WHERE f.clave_entidad = %s", (entidad,))[0][0] == 0


def test_error_de_largo_sugiere_sql(ids):
    r = run("PRUEBA_DLT_ERR_LARGO")
    assert r.error["sql_sugerido"] == ["ALTER TABLE dbo.CLAVE_CORTA ALTER COLUMN CUENTA NVARCHAR(4000)"]


def test_replace_que_falla_vacia_el_destino_salvo_con_staging(ids):
    """Hallazgo: con truncate-and-insert dlt vacía la tabla ANTES de cargar; si la carga falla, queda vacía.
    El motor actual trunca e inserta en la misma transacción. insert-from-staging evita el problema."""
    pgq("TRUNCATE dlt_landing.tb_existente; INSERT INTO dlt_landing.tb_existente VALUES (100, 1.00), (200, 2.00)")
    r = run("PRUEBA_DLT_ERR_ATOMICO", estrategia_replace="insert-from-staging")
    assert r.estado == "ERROR" and r.error["codigo"] == "CONVERSION_TIPO", r.error
    assert pgq("SELECT count(*) FROM dlt_landing.tb_existente")[0][0] == 2       # intacta
    r = run("PRUEBA_DLT_ERR_ATOMICO")
    assert r.estado == "ERROR"
    assert pgq("SELECT count(*) FROM dlt_landing.tb_existente")[0][0] == 0       # vacía


def test_tabla_borrada_por_fuera_se_recrea(ids):
    """dlt cachea su esquema en _dlt_version; si alguien borra la tabla destino, debe recrearse (no fallar en el TRUNCATE)."""
    assert run("PRUEBA_DLT_POLIZAS_ORA_SQL").estado == "OK"
    m = P.mssql("rh_dlt")
    m.cursor().execute("DROP TABLE dbo.polizas_desde_ora")
    m.close()
    r = run("PRUEBA_DLT_POLIZAS_ORA_SQL")
    assert r.estado == "OK", r.error
    assert msq("SELECT count(*) FROM dbo.polizas_desde_ora")[0][0] == 100
