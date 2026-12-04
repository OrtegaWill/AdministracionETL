"""Pruebas de punta a punta contra bases locales (PostgreSQL 18, SQL Server 2022 y Oracle 23 Free).

Requiere los contenedores de pruebas/integracion/docker-compose.yml y la variable ETL_PRUEBAS_INTEGRACION=1.
"""
from __future__ import annotations

import os
import sys
import threading
import time
from pathlib import Path

import psycopg
import pytest

AQUI = Path(__file__).resolve().parent
sys.path.insert(0, str(AQUI))

pytestmark = pytest.mark.skipif(os.getenv("ETL_PRUEBAS_INTEGRACION") != "1", reason="define ETL_PRUEBAS_INTEGRACION=1")

from etl_motor import configuracion  # noqa: E402
from etl_motor.errores import ProcesoEnEjecucion  # noqa: E402
from etl_motor.motor import Motor  # noqa: E402

CFG_RUTA = AQUI / "motor.prueba.yaml"


@pytest.fixture(scope="module")
def cfg():
    import preparar
    preparar.main()
    return configuracion.cargar(CFG_RUTA)


@pytest.fixture
def motor(cfg):
    m = Motor(cfg)
    yield m
    m.close()


def q(sql, db="etl_control", params=None):
    with psycopg.connect(host="localhost", dbname=db, user="postgres", password="postgres", autocommit=True) as c:
        cur = c.execute(sql, params)
        return cur.fetchall() if cur.description else None


def test_pg_delta_hook_paralelo_y_transformacion(motor):
    r = motor.ejecutar_proceso("PRUEBA_PRC_VENTAS")
    assert r.estado == "OK", r.como_dict()
    assert q("SELECT count(*) FROM staging.tb_ventas_cabecera")[0][0] == 5
    assert q("SELECT count(*) FROM landing.tb_ventas_detalle")[0][0] == 2500
    assert q("SELECT count(*) FROM mart.tb_resumen_cliente")[0][0] == 3
    # sp_sync_tabla registró su propio detalle SINCRONIZACION con los ids inyectados
    assert q("SELECT estado FROM control.etl_ejecucion_detalle WHERE id_ejecucion = %s AND tipo_detalle = 'SINCRONIZACION'",
             params=(r.id_ejecucion,)) == [("OK",)]
    assert q("""SELECT valor_delta FROM control.etl_checkpoint ck JOIN control.etl_configuracion c USING (id_configuracion)
                WHERE c.clave_entidad = 'PRUEBA_EXT_VENTAS_CABECERA' ORDER BY id_checkpoint DESC LIMIT 1""")[0][0] == "2026-11-05 10:00:00"
    assert q("SELECT estado, destinatarios FROM control.etl_notificacion WHERE id_ejecucion = %s", params=(r.id_ejecucion,)) == \
        [("PENDIENTE", "TO:equipo@prueba.local; CC:lider@prueba.local")]

    # Segunda corrida: solo lo nuevo o modificado (2 altas y 1 cambio)
    q("""INSERT INTO ventas_cabecera VALUES (6,'2026-11-06',30,500,'2026-11-06 09:00:00.5'),(7,'2026-11-07',40,1,'2026-11-07 08:00:00');
         UPDATE ventas_cabecera SET monto_total = 999, fecha_modificacion = '2026-11-06 12:00:00' WHERE id_venta = 1""", db="ventas_demo")
    r2 = motor.ejecutar_proceso("PRUEBA_PRC_VENTAS")
    paso = next(p for p in r2.pasos if p.clave_entidad == "PRUEBA_EXT_VENTAS_CABECERA")
    assert (paso.leidos, paso.nuevo_delta) == (3, "2026-11-07 08:00:00")
    assert q("SELECT count(*), sum(monto_total)::float FROM staging.tb_ventas_cabecera")[0] == (7, 1835.25)

    # Tercera corrida sin cambios: 0 filas y no se escribe un checkpoint nuevo
    antes = q("SELECT count(*) FROM control.etl_checkpoint")[0][0]
    r3 = motor.ejecutar_proceso("PRUEBA_PRC_VENTAS")
    assert next(p for p in r3.pasos if p.clave_entidad == "PRUEBA_EXT_VENTAS_CABECERA").leidos == 0
    assert q("SELECT count(*) FROM control.etl_checkpoint")[0][0] == antes


def test_sqlserver_y_oracle_como_origen_y_destino(motor):
    r = motor.ejecutar_proceso("PRUEBA_PRC_MULTI")
    assert r.estado == "OK", r.como_dict()
    assert q("SELECT nombre FROM landing.tb_empleados ORDER BY 1")[2][0] == "María Ñúñez"
    assert q("SELECT count(*), sum(importe) FROM landing.tb_polizas")[0][0] == 100
    import oracledb
    import pymssql
    with oracledb.connect(user="fin", password="fin", dsn="localhost:1521/FREEPDB1") as o:
        cur = o.cursor()
        cur.execute("SELECT count(*) FROM VENTAS_COPIA")
        assert cur.fetchone()[0] == 7
        cur.executemany("INSERT INTO POLIZAS VALUES (:1, 'CTA-N', :2, SYSDATE, NULL)", [(101, 1.11), (102, 2.22)])
        o.commit()
    with pymssql.connect(server="localhost", port="1433", user="sa", password="Prueba_Etl_2026!", database="rh_demo") as m:
        cur = m.cursor()
        cur.execute("SELECT count(*) FROM dbo.VENTAS_COPIA")
        assert cur.fetchone()[0] == 7
    r2 = motor.ejecutar_proceso("PRUEBA_PRC_MULTI", entidades=["PRUEBA_EXT_POLIZAS_ORA"])
    assert (r2.pasos[0].leidos, r2.pasos[0].nuevo_delta) == (2, "102")


def test_falla_y_reanudacion(motor):
    q("DROP TABLE IF EXISTS tabla_que_no_existe", db="ventas_demo")
    r = motor.ejecutar_proceso("PRUEBA_PRC_FALLA")
    assert [p.estado for p in r.pasos] == ["OK", "ERROR", "NO_EJECUTADO"]
    assert q("""SELECT e.codigo_error FROM control.etl_error e JOIN control.etl_ejecucion_detalle d USING (id_ejecucion_detalle)
                WHERE d.id_ejecucion = %s""", params=(r.id_ejecucion,)) == [("42P01",)]
    q("CREATE TABLE tabla_que_no_existe AS SELECT 1 AS x", db="ventas_demo")
    r2 = motor.ejecutar_proceso("PRUEBA_PRC_FALLA", reanudar=r.id_ejecucion)
    assert r2.estado == "OK"
    assert [p.clave_entidad for p in r2.pasos] == ["PRUEBA_F2_FALLA", "PRUEBA_F3_DESPUES"]


def test_bloqueo_se_registra_y_se_reintenta(motor):
    liberar = threading.Event()

    def bloquear():
        with psycopg.connect(host="localhost", dbname="etl_control", user="postgres", password="postgres",
                             application_name="prueba_bloqueadora") as c:
            c.execute("LOCK TABLE landing.tb_ventas_cabecera IN ACCESS EXCLUSIVE MODE")
            liberar.wait(3.5)
            c.rollback()

    hilo = threading.Thread(target=bloquear)
    hilo.start()
    time.sleep(0.5)
    r = motor.ejecutar_proceso("PRUEBA_PRC_VENTAS", entidades=["PRUEBA_EXT_VENTAS_CABECERA"])
    hilo.join()
    assert r.estado == "OK"
    assert r.pasos[0].intentos >= 2
    filas = q("SELECT aplicacion_bloqueadora, operacion FROM control.etl_bloqueo_log WHERE id_corrida = %s", params=(r.id_corrida,))
    assert ("prueba_bloqueadora", "TRUNCATE") in filas
    assert q("""SELECT count(*) FROM control.etl_ejecucion_detalle WHERE id_ejecucion = %s AND estado = 'ERROR'
                AND codigo_error = '55P03'""", params=(r.id_ejecucion,))[0][0] >= 1


def test_no_permite_dos_corridas_del_mismo_proceso(cfg, motor):
    otro = Motor(cfg)
    try:
        assert otro.control.intentar_bloqueo_proceso("PRUEBA_PRC_DEPENDIENTE")
        with pytest.raises(ProcesoEnEjecucion):
            motor.ejecutar_proceso("PRUEBA_PRC_DEPENDIENTE")
        assert motor.control.proceso_en_ejecucion("PRUEBA_PRC_DEPENDIENTE")
    finally:
        otro.close()
    assert not motor.control.proceso_en_ejecucion("PRUEBA_PRC_DEPENDIENTE")


def test_orquestador_dependencias_y_reintento_solo_en_fallas_transitorias(cfg):
    """El orquestador reintenta (reanudando) una falla de red, pero no un objeto inexistente, que fallaría igual."""
    from etl_motor.orquestador import Orquestador
    q("DROP TABLE IF EXISTS tabla_que_no_existe", db="ventas_demo")
    q("""UPDATE control.etl_conexion_propiedad SET valor_propiedad = '5499' WHERE nombre_propiedad = 'port'
         AND id_conexion = (SELECT id_conexion FROM control.etl_conexion WHERE clave_conexion = 'PRUEBA_CX_PG_RED')""")
    orq = Orquestador(cfg)
    try:
        orq.disparar("PRUEBA_PRC_VENTAS")
        orq.disparar("PRUEBA_PRC_FALLA")
        orq.disparar("PRUEBA_PRC_RED")
        limite = time.time() + 180
        arreglada = False
        while time.time() < limite:
            orq.tick()
            red = orq.estados["PRUEBA_PRC_RED"]
            if red.reintento_en and not arreglada:   # "se restablece la red" antes del reintento
                q("""UPDATE control.etl_conexion_propiedad SET valor_propiedad = '5432' WHERE nombre_propiedad = 'port'
                     AND id_conexion = (SELECT id_conexion FROM control.etl_conexion WHERE clave_conexion = 'PRUEBA_CX_PG_RED')""")
                arreglada = True
            dep, falla = orq.estados["PRUEBA_PRC_DEPENDIENTE"], orq.estados["PRUEBA_PRC_FALLA"]
            if (any(h.get("resultado") == "OK" for h in dep.historial) and any(h.get("resultado") == "OK" for h in red.historial)
                    and falla.historial and falla.corrida is None):
                break
            time.sleep(0.5)
        falla, dep, red = orq.estados["PRUEBA_PRC_FALLA"], orq.estados["PRUEBA_PRC_DEPENDIENTE"], orq.estados["PRUEBA_PRC_RED"]
        assert [h["resultado"] for h in falla.historial] == ["ERROR"], list(falla.historial)
        assert falla.historial[0]["reintentable"] is False and falla.reintento_en is None
        assert "OBJETO_NO_EXISTE" in falla.historial[0]["causas"][0]
        assert [h["resultado"] for h in red.historial] == ["ERROR", "OK"], list(red.historial)
        assert red.historial[1]["motivo"].startswith("reintento 1/1")
        obs = q("SELECT observaciones FROM control.etl_ejecucion WHERE id_ejecucion = %s", params=(red.historial[1]["id_ejecucion"],))[0][0]
        assert obs.startswith(f"Reanuda la ejecución {red.historial[0]['id_ejecucion']}")
        assert dep.historial[0]["motivo"] == "dependencia PRUEBA_PRC_VENTAS OK"
    finally:
        orq.control.close()


def _error_registrado(id_ejecucion):
    return q("""SELECT e.origen_error, e.codigo_error, e.mensaje_error, e.detalle_error FROM control.etl_error e
                JOIN control.etl_ejecucion_detalle d USING (id_ejecucion_detalle) WHERE d.id_ejecucion = %s""", params=(id_ejecucion,))


def _columnas_pg(tabla):
    return {x[0]: x[1] for x in q("""SELECT column_name, format_type(a.atttypid, a.atttypmod) FROM information_schema.columns c
        JOIN pg_attribute a ON a.attrelid = (c.table_schema || '.' || c.table_name)::regclass AND a.attname = c.column_name
        WHERE c.table_schema || '.' || c.table_name = %s ORDER BY ordinal_position""", params=(tabla,))}


def test_estructura_agrega_campos_faltantes_en_pg_y_oracle(motor):
    r = motor.ejecutar_proceso("PRUEBA_PRC_ESTRUCTURA")
    assert r.estado == "OK", r.como_dict()
    # PG -> PG: se copian los tipos exactos; el NULL sin tipo queda como varchar
    assert _columnas_pg("landing.tb_estructura") == {
        "id_venta": "integer", "fecha_venta": "date", "monto_total": "numeric(12,2)",
        "fecha_modificacion": "timestamp(6) without time zone", "sin_tipo": "character varying"}
    n = q("SELECT count(*) FROM ventas_cabecera", db="ventas_demo")[0][0]
    assert q("SELECT count(*), count(monto_total) FROM landing.tb_estructura")[0] == (n, n)
    pg = next(p for p in r.pasos if p.clave_entidad == "PRUEBA_EST_PG")
    assert any(a.startswith("campos agregados al destino: fecha_venta (date)") for a in pg.advertencias), pg.advertencias
    # SQL Server -> PG: tipos deducidos de los valores
    cols = _columnas_pg("landing.tb_empleados_parcial")
    assert list(cols) == ["id_empleado", "nombre", "salario", "alta", "activo"]
    assert cols["alta"].startswith("timestamp") and cols["activo"] == "boolean"
    assert q("SELECT count(*) FROM landing.tb_empleados_parcial WHERE salario IS NOT NULL")[0][0] == 3
    # PG -> Oracle
    import oracledb
    with oracledb.connect(user="fin", password="fin", dsn="localhost:1521/FREEPDB1") as o:
        cur = o.cursor()
        cur.execute("SELECT column_name, data_type, data_precision, data_scale FROM user_tab_columns "
                    "WHERE table_name = 'VENTAS_PARCIAL' ORDER BY column_id")
        cols = cur.fetchall()
        assert [c[0] for c in cols] == ["ID_VENTA", "MONTO_TOTAL", "FECHA_MODIFICACION", "SIN_TIPO"]
        assert cols[1][1:] == ("NUMBER", 12, 2) and cols[3][1] == "VARCHAR2"
        cur.execute("SELECT count(*) FROM VENTAS_PARCIAL WHERE MONTO_TOTAL IS NOT NULL")
        assert cur.fetchone()[0] == n


def test_estructura_en_modo_sugerir_falla_con_el_sql(motor):
    motor.m.columnas_faltantes = "sugerir"
    try:
        r = motor.ejecutar_proceso("PRUEBA_PRC_SUGERIR")
    finally:
        motor.m.columnas_faltantes = "agregar"
    d = r.pasos[0].diagnostico
    assert r.estado == "ERROR" and d["categoria"] == "ESTRUCTURA" and not d["reintentable"]
    assert "le faltan 1 campo(s): monto_total (numeric(12,2))" in d["causa"]
    assert d["sql_sugerido"] == ['ALTER TABLE "landing"."tb_estructura_sugerir" ADD COLUMN "monto_total" numeric(12,2)']
    origen, codigo, mensaje, detalle = _error_registrado(r.id_ejecucion)[0]
    assert origen == "ESTRUCTURA/ESTRUCTURA" and codigo == "ESTRUCTURA_DISTINTA"
    assert 'ALTER TABLE "landing"."tb_estructura_sugerir" ADD COLUMN "monto_total" numeric(12,2)' in detalle
    assert list(_columnas_pg("landing.tb_estructura_sugerir")) == ["id_venta"]   # no tocó el destino
    # validar reporta lo mismo sin ejecutar
    motor.m.columnas_faltantes = "sugerir"
    try:
        hallazgos = motor.validar("PRUEBA_PRC_SUGERIR")
    finally:
        motor.m.columnas_faltantes = "agregar"
    assert any(h["nivel"] == "ERROR" and 'ADD COLUMN "monto_total" numeric(12,2)' in h["detalle"] for h in hallazgos), hallazgos


def test_error_de_tipo_indica_columna_fila_y_valor(motor):
    r = motor.ejecutar_proceso("PRUEBA_PRC_TIPO_NUMERO")
    d = r.pasos[0].diagnostico
    assert d["categoria"] == "TIPO_DATO" and not d["reintentable"] and r.pasos[0].intentos == 1
    assert (d["columna"], d["fila"], d["valor"]) == ("codigo", 3, "X-12"), d
    assert "la columna codigo (destino integer" in d["causa"] and "'X-12'" in d["causa"]
    r = motor.ejecutar_proceso("PRUEBA_PRC_TIPO_LARGO")
    d = r.pasos[0].diagnostico
    assert d["categoria"] == "TIPO_DATO" and (d["columna"], d["fila"]) == ("clave", 4), d
    assert "el valor 'ABCDEFG' mide 7 caracteres y la columna admite 3" in d["causa"]
    assert d["sql_sugerido"] == ['ALTER TABLE "landing"."tb_tipo_largo" ALTER COLUMN "clave" TYPE varchar(7) USING "clave"::varchar(7)']


@pytest.mark.parametrize("motor_d", ["ORA", "MSSQL"])
def test_texto_largo_en_oracle_y_sqlserver(motor, motor_d):
    r = motor.ejecutar_proceso(f"PRUEBA_PRC_TIPO_LARGO_{motor_d}")
    d = r.pasos[0].diagnostico
    assert d["categoria"] == "TIPO_DATO" and not d["reintentable"], d
    assert d["columna"] and d["columna"].lower() == "clave", d
    assert d["fila"] == 4 and d["valor"] == "ABCDEFG", d
    assert "mide 7 caracteres y la columna admite 3" in d["causa"] and "7" in d["sql_sugerido"][0], d


def test_error_de_red_es_reintentable_y_sugiere_reanudar(motor):
    q("""UPDATE control.etl_conexion_propiedad SET valor_propiedad = '5499' WHERE nombre_propiedad = 'port'
         AND id_conexion = (SELECT id_conexion FROM control.etl_conexion WHERE clave_conexion = 'PRUEBA_CX_PG_RED')""")
    r = motor.ejecutar_proceso("PRUEBA_PRC_RED")
    p = r.pasos[0]
    assert p.diagnostico["categoria"] == "RED" and p.diagnostico["reintentable"]
    assert p.intentos == 3   # 1 + reintentos_tarea
    assert "PRUEBA_CX_PG_RED (localhost:5499)" in p.diagnostico["causa"]
    assert f"--proceso PRUEBA_PRC_RED --reanudar {r.id_ejecucion}" in p.diagnostico["sugerencia"]


def test_num_columnas_resta(motor):
    r = motor.ejecutar_proceso("PRUEBA_PRC_RESTA")
    assert r.estado == "OK", r.como_dict()
    cols = lambda t: [x[0] for x in q("SELECT column_name FROM information_schema.columns WHERE table_schema || '.' || table_name = %s "
                                      "ORDER BY ordinal_position", params=(t,))]
    # Con 1: la última columna (fecha_modificacion) no llega al destino, pero sigue sirviendo para el delta
    assert cols("landing.tb_resta") == ["id_venta", "monto_total"]
    assert r.pasos[0].nuevo_delta is not None
    # Con 2 en un SQL_TRANSFORM dentro de la misma base
    assert cols("mart.tb_resta") == ["id_venta", "monto_total"]
    assert q("SELECT count(*) FROM mart.tb_resta")[0][0] == q("SELECT count(*) FROM landing.tb_resta")[0][0] > 0


def test_notificaciones_simuladas(cfg, motor):
    from etl_motor.notificaciones import enviar_pendientes
    assert enviar_pendientes(cfg, motor.control, simular=True) == {"enviados": 0, "errores": 0}


def test_orquestador_toma_la_programacion_de_etl_proceso(cfg):
    """Un horario capturado en etl_proceso.programacion_cron se programa sin tocar el YAML ni reiniciar."""
    from etl_motor.orquestador import Orquestador
    orq = Orquestador(cfg)
    try:
        assert orq.estados["PRUEBA_PRC_DEPENDIENTE"].conf.depende_de == ["PRUEBA_PRC_VENTAS"]
        assert "PRUEBA_PRC_MULTI" not in orq.estados
        q("UPDATE control.etl_proceso SET programacion_cron = '30 3 * * *', timeout_min = 45 WHERE clave_proceso = 'PRUEBA_PRC_MULTI'")
        orq.recargar_bd()
        est = orq.estados["PRUEBA_PRC_MULTI"]
        assert (est.conf.cron, est.conf.timeout_min) == ("30 3 * * *", 45.0)
        assert (est.proxima.hour, est.proxima.minute) == (3, 30)
        q("UPDATE control.etl_proceso SET programacion_cron = 'cada hora' WHERE clave_proceso = 'PRUEBA_PRC_MULTI'")
        orq.recargar_bd()
        assert "PRUEBA_PRC_MULTI" not in orq.estados          # cron inválido: se ignora y se registra el error
        assert any(h["nivel"] == "ERROR" and "no es un cron válido" in h["detalle"]
                   for h in Motor(cfg).validar("PRUEBA_PRC_MULTI", probar_conexiones=False))
    finally:
        q("UPDATE control.etl_proceso SET programacion_cron = NULL, timeout_min = NULL WHERE clave_proceso = 'PRUEBA_PRC_MULTI'")
        orq.control.close()


def test_exportar_foto_y_pools_para_airflow(cfg, tmp_path):
    import json
    from etl_motor.control import Control
    from etl_motor.exportar import exportar
    ctl = Control(cfg.control)
    try:
        r = exportar(cfg, ctl, tmp_path / "foto.json", tmp_path / "pools.json")
        assert len(r["cambios"]) == 2 and not r["errores"]
        pools = json.loads((tmp_path / "pools.json").read_text())
        assert pools["etl_cx_prueba_cx_pg_ventas"]["slots"] == 2          # propiedad max_paralelo
        assert pools["etl_cx_prueba_cx_sql_rh"]["slots"] == 4             # por omisión
        foto = json.loads((tmp_path / "foto.json").read_text())
        dep = next(p for p in foto["procesos"] if p["clave_proceso"] == "PRUEBA_PRC_DEPENDIENTE")
        assert dep["programacion"]["depende_de"] == ["PRUEBA_PRC_VENTAS"]
        assert dep["configuraciones"][0]["pool"] == "etl_cx_prueba_cx_pg_ventas"
        # Sin cambios en la BD no se reescribe nada (Airflow no re-parsea de más)
        assert exportar(cfg, ctl, tmp_path / "foto.json", tmp_path / "pools.json")["cambios"] == []
    finally:
        ctl.close()
