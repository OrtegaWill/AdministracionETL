"""Prepara el entorno de pruebas de integración (SOLO bases locales de prueba).

- PostgreSQL (database/dev): crea la BD origen `ventas_demo` y, en `etl_control`
  (que hace de DWH, igual que en producción donde el esquema control vive en el DWH),
  los esquemas landing/staging/mart de prueba.
- SQL Server y Oracle (contenedores de pruebas/integracion/docker-compose.yml): tablas de origen.
- Metadatos de prueba en control.* con claves PRUEBA_ (se borran y recrean en cada corrida).

Nunca ejecutar contra la BD real.
"""
from __future__ import annotations

import json
import os
from pathlib import Path
import time

import psycopg

PG = dict(host=os.getenv("PG_HOST", "localhost"), port=int(os.getenv("PG_PORT", 5432)), user="postgres", password="postgres")
MSSQL = dict(host=os.getenv("MSSQL_HOST", "localhost"), port=os.getenv("MSSQL_PORT", "1433"), user="sa",
             password=os.getenv("MSSQL_PASSWORD", "Prueba_Etl_2026!"))
ORA = dict(host=os.getenv("ORA_HOST", "localhost"), port=int(os.getenv("ORA_PORT", 1521)), service="FREEPDB1", user="fin", password="fin")


def pg(db: str, autocommit=True):
    return psycopg.connect(dbname=db, autocommit=autocommit, **PG)


def preparar_pg_origen():
    with pg("postgres") as c:
        if not c.execute("SELECT 1 FROM pg_database WHERE datname = 'ventas_demo'").fetchone():
            c.execute("CREATE DATABASE ventas_demo")
    with pg("ventas_demo") as c:
        c.execute("""
        DROP TABLE IF EXISTS public.ventas_cabecera, public.ventas_detalle;
        CREATE TABLE public.ventas_cabecera (id_venta int PRIMARY KEY, fecha_venta date, id_cliente int, monto_total numeric(12,2),
                                             fecha_modificacion timestamp(6));
        INSERT INTO public.ventas_cabecera VALUES
          (1,'2026-11-01',10,100.50,'2026-11-01 10:00:00'),(2,'2026-11-02',10,200.00,'2026-11-02 10:00:00'),
          (3,'2026-11-03',20,50.25,'2026-11-03 10:00:00'),(4,'2026-11-04',30,75.00,'2026-11-04 10:00:00.123456'),
          (5,'2026-11-05',20,10.00,'2026-11-05 10:00:00');
        CREATE TABLE public.ventas_detalle (id_detalle int, id_venta int, producto text, cantidad int, precio numeric(10,2),
                                            activo boolean, creado timestamptz);
        INSERT INTO public.ventas_detalle
          SELECT g, (g % 5) + 1, 'Producto ' || g, g % 7, (g % 13) * 1.5, g % 2 = 0, '2026-11-01'::timestamptz + g * interval '1 minute'
          FROM generate_series(1, 2500) g;
        """)


def preparar_pg_dwh():
    with pg("etl_control") as c:
        c.execute("""
        DROP SCHEMA IF EXISTS landing CASCADE; DROP SCHEMA IF EXISTS staging CASCADE; DROP SCHEMA IF EXISTS mart CASCADE;
        CREATE SCHEMA landing; CREATE SCHEMA staging; CREATE SCHEMA mart;
        CREATE TABLE landing.tb_ventas_cabecera (id_venta int, fecha_venta date, id_cliente int, monto_total numeric(12,2),
                                                 fecha_modificacion timestamp(6));
        CREATE TABLE staging.tb_ventas_cabecera (id_venta int PRIMARY KEY, fecha_venta date, id_cliente int, monto_total numeric(12,2),
                                                 fecha_modificacion timestamp(6), fec_carga timestamp, fec_actualizacion timestamp);
        CREATE TABLE landing.tb_paso_ok (n int);
        -- Estructura: destinos que ya existen con menos campos que el origen
        CREATE TABLE landing.tb_estructura (id_venta int);
        CREATE TABLE landing.tb_estructura_sugerir (id_venta int);
        CREATE TABLE landing.tb_empleados_parcial (id_empleado int, nombre varchar(100));
        -- Tipos de datos: columnas que no admiten lo que llega del origen
        CREATE TABLE landing.tb_tipo_numero (id int, codigo int);
        CREATE TABLE landing.tb_tipo_largo (id int, clave varchar(3));
        """)


def preparar_mssql():
    import pymssql
    for _ in range(60):
        try:
            c = pymssql.connect(server=MSSQL["host"], port=MSSQL["port"], user=MSSQL["user"], password=MSSQL["password"], autocommit=True)
            break
        except Exception:
            time.sleep(3)
    else:
        raise RuntimeError("SQL Server no respondió")
    cur = c.cursor()
    cur.execute("IF DB_ID('rh_demo') IS NULL CREATE DATABASE rh_demo")
    c.close()
    c = pymssql.connect(server=MSSQL["host"], port=MSSQL["port"], user=MSSQL["user"], password=MSSQL["password"], database="rh_demo", autocommit=True)
    cur = c.cursor()
    cur.execute("""
    IF OBJECT_ID('dbo.EMPLEADOS') IS NOT NULL DROP TABLE dbo.EMPLEADOS;
    IF OBJECT_ID('dbo.VENTAS_COPIA') IS NOT NULL DROP TABLE dbo.VENTAS_COPIA;
    IF OBJECT_ID('dbo.TIPO_LARGO') IS NOT NULL DROP TABLE dbo.TIPO_LARGO;
    CREATE TABLE dbo.TIPO_LARGO (ID INT, CLAVE NVARCHAR(3));
    CREATE TABLE dbo.EMPLEADOS (ID_EMPLEADO INT PRIMARY KEY, NOMBRE NVARCHAR(100), SALARIO DECIMAL(12,2), ALTA DATETIME2, ACTIVO BIT);
    INSERT INTO dbo.EMPLEADOS VALUES (1,N'Ana Pérez',25000.50,'2020-01-15',1),(2,N'Luis Gómez',18000,'2021-06-01',1),(3,N'María Ñúñez',30000,'2019-03-20',0);
    IF OBJECT_ID('dbo.sp_marca') IS NOT NULL DROP PROCEDURE dbo.sp_marca;
    """)
    cur.execute("CREATE PROCEDURE dbo.sp_marca @texto NVARCHAR(100) AS BEGIN UPDATE dbo.EMPLEADOS SET NOMBRE = NOMBRE WHERE 1 = 0; END")
    c.close()


def preparar_oracle():
    import oracledb
    for _ in range(100):
        try:
            c = oracledb.connect(user=ORA["user"], password=ORA["password"], dsn=f"{ORA['host']}:{ORA['port']}/{ORA['service']}")
            break
        except Exception:
            time.sleep(3)
    else:
        raise RuntimeError("Oracle no respondió")
    cur = c.cursor()
    for t in ("POLIZAS", "VENTAS_COPIA"):
        cur.execute(f"BEGIN EXECUTE IMMEDIATE 'DROP TABLE {t} PURGE'; EXCEPTION WHEN OTHERS THEN NULL; END;")
    cur.execute("BEGIN EXECUTE IMMEDIATE 'DROP TABLE VENTAS_PARCIAL PURGE'; EXCEPTION WHEN OTHERS THEN NULL; END;")
    cur.execute("CREATE TABLE VENTAS_PARCIAL (ID_VENTA NUMBER(10))")
    cur.execute("BEGIN EXECUTE IMMEDIATE 'DROP TABLE TIPO_LARGO PURGE'; EXCEPTION WHEN OTHERS THEN NULL; END;")
    cur.execute("CREATE TABLE TIPO_LARGO (ID NUMBER(10), CLAVE VARCHAR2(3))")
    cur.execute("CREATE TABLE POLIZAS (ID_POLIZA NUMBER(10) PRIMARY KEY, CUENTA VARCHAR2(30), IMPORTE NUMBER(14,2), FECHA DATE, NOTA CLOB)")
    cur.executemany("INSERT INTO POLIZAS VALUES (:1, :2, :3, TO_DATE(:4,'YYYY-MM-DD'), :5)",
                    [(i, f"CTA-{i:04d}", i * 10.5, f"2026-11-{(i % 28) + 1:02d}", f"nota {i}") for i in range(1, 101)])
    c.commit()
    c.close()


MIGRACIONES = Path(__file__).resolve().parents[4] / "database" / "migraciones"


def aplicar_migraciones():
    """Migraciones del esquema control decididas por Will (p. ej. columnas de programación en etl_proceso)."""
    with pg("etl_control") as c:
        for f in sorted(MIGRACIONES.glob("*.sql")):
            c.execute(f.read_text(encoding="utf-8"))


def preparar_metadatos():
    with pg("etl_control") as c:
        c.execute("""
        DELETE FROM control.etl_error WHERE id_ejecucion_detalle IN (SELECT d.id_ejecucion_detalle FROM control.etl_ejecucion_detalle d
            JOIN control.etl_ejecucion e ON e.id_ejecucion = d.id_ejecucion JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso
            WHERE p.clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_checkpoint WHERE id_configuracion IN (SELECT c.id_configuracion FROM control.etl_configuracion c
            JOIN control.etl_proceso p ON p.id_proceso = c.id_proceso WHERE p.clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_notificacion WHERE id_ejecucion IN (SELECT e.id_ejecucion FROM control.etl_ejecucion e
            JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso WHERE p.clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_bloqueo_log WHERE id_corrida IN (SELECT e.id_corrida::text FROM control.etl_ejecucion e
            JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso WHERE p.clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_ejecucion_detalle WHERE id_ejecucion IN (SELECT e.id_ejecucion FROM control.etl_ejecucion e
            JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso WHERE p.clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_ejecucion WHERE id_proceso IN (SELECT id_proceso FROM control.etl_proceso WHERE clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_configuracion WHERE id_proceso IN (SELECT id_proceso FROM control.etl_proceso WHERE clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_proceso_correo WHERE id_proceso IN (SELECT id_proceso FROM control.etl_proceso WHERE clave_proceso LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_proceso WHERE clave_proceso LIKE 'PRUEBA\\_%';
        DELETE FROM control.etl_conexion_propiedad WHERE id_conexion IN (SELECT id_conexion FROM control.etl_conexion WHERE clave_conexion LIKE 'PRUEBA\\_%');
        DELETE FROM control.etl_conexion WHERE clave_conexion LIKE 'PRUEBA\\_%';
        """)
        conexiones = {
            "PRUEBA_CX_PG_VENTAS": ("POSTGRESQL", dict(host=PG["host"], port=PG["port"], database="ventas_demo", user="postgres", password="postgres",
                                                        max_paralelo=2)),  # cupo de cargas simultáneas en Airflow
            "PRUEBA_CX_PG_DWH": ("POSTGRESQL", dict(host=PG["host"], port=PG["port"], db_name="etl_control", user="postgres", password="postgres")),
            "PRUEBA_CX_SQL_RH": ("SQLSERVER", dict(host=MSSQL["host"], port=MSSQL["port"], database="rh_demo", user="sa", password=MSSQL["password"])),
            "PRUEBA_CX_ORA_FIN": ("ORACLE", dict(host=ORA["host"], port=ORA["port"], service_name=ORA["service"], user="fin", password="fin")),
            # Puerto cerrado a propósito: simula una falla de red (connection refused)
            "PRUEBA_CX_PG_RED": ("POSTGRESQL", dict(host=PG["host"], port=5499, database="ventas_demo", user="postgres", password="postgres")),
        }
        ids = {}
        for clave, (tipo, props) in conexiones.items():
            ids[clave] = c.execute("""INSERT INTO control.etl_conexion (clave_conexion, nombre, tipo_conexion, activo, descripcion)
                                      VALUES (%s, %s, %s, true, 'PRUEBA integración etl-motor') RETURNING id_conexion""",
                                   (clave, clave, tipo)).fetchone()[0]
            for k, v in props.items():
                c.execute("INSERT INTO control.etl_conexion_propiedad (id_conexion, nombre_propiedad, valor_propiedad) VALUES (%s,%s,%s)",
                          (ids[clave], k, str(v)))

        def proceso(clave, correo=False):
            pid = c.execute("""INSERT INTO control.etl_proceso (clave_proceso, nombre, descripcion, activo, enviar_correo)
                               VALUES (%s, %s, 'PRUEBA etl-motor', true, %s) RETURNING id_proceso""", (clave, clave, correo)).fetchone()[0]
            if correo:
                c.execute("INSERT INTO control.etl_proceso_correo (id_proceso, correo, tipo) VALUES (%s,'equipo@prueba.local','TO'),(%s,'lider@prueba.local','CC')",
                          (pid, pid))
            return pid

        def config(pid, entidad, orden, o, eo, oo, q, d, ed, od, carga, trunc=False, delta=None, proc=False, tarea="EXTRACCION",
                   auto=False, lote=1000):
            return c.execute("""INSERT INTO control.etl_configuracion (id_proceso, clave_entidad, descripcion, activo, orden_ejecucion,
                    id_conexion_origen, esquema_origen, objeto_origen, query_origen, id_conexion_destino, esquema_destino, objeto_destino,
                    tipo_carga, pre_truncate, batch_size, expresion_delta, ejecuta_procedure, tipo_tarea, auto_crear_destino)
                    VALUES (%s,%s,'PRUEBA',true,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s) RETURNING id_configuracion""",
                             (pid, entidad, orden, ids[o], eo, oo, q, ids[d], ed, od, carga, trunc, lote, delta, proc, tarea, auto)).fetchone()[0]

        # 1) PG -> PG con delta, hook sp_sync_tabla, carga en paralelo con auto-creación y SQL_TRANSFORM en la misma BD
        p1 = proceso("PRUEBA_PRC_VENTAS", correo=True)
        cab = config(p1, "PRUEBA_EXT_VENTAS_CABECERA", 1, "PRUEBA_CX_PG_VENTAS", "public", "ventas_cabecera",
                     "SELECT id_venta, fecha_venta, id_cliente, monto_total, fecha_modificacion FROM public.ventas_cabecera "
                     "WHERE fecha_modificacion > :LAST_DELTA", "PRUEBA_CX_PG_DWH", "landing", "tb_ventas_cabecera", "DELTA",
                     trunc=True, delta="fecha_modificacion", proc=True)
        c.execute("""INSERT INTO control.etl_configuracion_procedure (id_configuracion, orden_ejecucion, id_conexion, objeto_ejecucion,
                     parametros_ejecucion, activo) VALUES (%s, 1, %s, 'control.sp_sync_tabla', %s, true)""",
                  (cab, ids["PRUEBA_CX_PG_DWH"], json.dumps({"p_tabla_landing": "landing.tb_ventas_cabecera",
                                                            "p_tabla_staging": "staging.tb_ventas_cabecera", "p_pk": "id_venta"})))
        config(p1, "PRUEBA_EXT_VENTAS_DETALLE", 1, "PRUEBA_CX_PG_VENTAS", "public", "ventas_detalle", None,
               "PRUEBA_CX_PG_DWH", "landing", "tb_ventas_detalle", "FULL", trunc=True, auto=True, lote=700)
        config(p1, "PRUEBA_TRF_RESUMEN_CLIENTE", 2, "PRUEBA_CX_PG_DWH", "staging", "tb_ventas_cabecera",
               "SELECT id_cliente, count(*) AS ventas, sum(monto_total) AS monto FROM staging.tb_ventas_cabecera GROUP BY id_cliente",
               "PRUEBA_CX_PG_DWH", "mart", "tb_resumen_cliente", "FULL", trunc=True, tarea="SQL_TRANSFORM", auto=True)

        # 2) Motores secundarios: SQL Server y Oracle como origen y como destino
        p2 = proceso("PRUEBA_PRC_MULTI")
        config(p2, "PRUEBA_EXT_EMPLEADOS_MSSQL", 1, "PRUEBA_CX_SQL_RH", "dbo", "EMPLEADOS", None,
               "PRUEBA_CX_PG_DWH", "landing", "tb_empleados", "COMPLETA", trunc=True, auto=True)
        config(p2, "PRUEBA_EXT_POLIZAS_ORA", 1, "PRUEBA_CX_ORA_FIN", "FIN", "POLIZAS", None,
               "PRUEBA_CX_PG_DWH", "landing", "tb_polizas", "INCREMENTAL", delta="ID_POLIZA", auto=True, lote=30)
        config(p2, "PRUEBA_PG_A_MSSQL", 2, "PRUEBA_CX_PG_DWH", "staging", "tb_ventas_cabecera", None,
               "PRUEBA_CX_SQL_RH", "dbo", "VENTAS_COPIA", "FULL", trunc=True, auto=True, proc=False)
        c.execute("""INSERT INTO control.etl_configuracion_procedure (id_configuracion, orden_ejecucion, id_conexion, objeto_ejecucion,
                     parametros_ejecucion, activo) SELECT id_configuracion, 1, %s, 'dbo.sp_marca', '{"texto": ":ID_CORRIDA"}', true
                     FROM control.etl_configuracion WHERE clave_entidad = 'PRUEBA_PG_A_MSSQL'""", (ids["PRUEBA_CX_SQL_RH"],))
        c.execute("UPDATE control.etl_configuracion SET ejecuta_procedure = true WHERE clave_entidad = 'PRUEBA_PG_A_MSSQL'")
        config(p2, "PRUEBA_PG_A_ORACLE", 2, "PRUEBA_CX_PG_DWH", "staging", "tb_ventas_cabecera", None,
               "PRUEBA_CX_ORA_FIN", "FIN", "VENTAS_COPIA", "FULL", trunc=True, auto=True)

        # 3) Falla y reanudación: el paso 2 apunta a una tabla de origen que aún no existe
        p3 = proceso("PRUEBA_PRC_FALLA")
        config(p3, "PRUEBA_F1_OK", 1, "PRUEBA_CX_PG_VENTAS", None, None, "SELECT 1 AS n", "PRUEBA_CX_PG_DWH", "landing", "tb_paso_ok", "APPEND")
        config(p3, "PRUEBA_F2_FALLA", 2, "PRUEBA_CX_PG_VENTAS", "public", "tabla_que_no_existe", None,
               "PRUEBA_CX_PG_DWH", "landing", "tb_falla", "FULL", trunc=True, auto=True)
        config(p3, "PRUEBA_F3_DESPUES", 3, "PRUEBA_CX_PG_VENTAS", None, None, "SELECT 3 AS n", "PRUEBA_CX_PG_DWH", "landing", "tb_paso_ok", "APPEND")

        # 5) num_columnas_resta: las N columnas finales del origen no pasan al destino
        p5 = proceso("PRUEBA_PRC_RESTA")
        r1 = config(p5, "PRUEBA_RESTA_DELTA", 1, "PRUEBA_CX_PG_VENTAS", None, None,
                    "SELECT id_venta, monto_total, fecha_modificacion FROM public.ventas_cabecera WHERE fecha_modificacion > :LAST_DELTA",
                    "PRUEBA_CX_PG_DWH", "landing", "tb_resta", "DELTA", trunc=True, delta="fecha_modificacion", auto=True)
        r2 = config(p5, "PRUEBA_RESTA_TRANSFORM", 2, "PRUEBA_CX_PG_DWH", None, None,
                    "SELECT id_venta, monto_total, 'tecnica' AS col_tecnica_1, 0 AS col_tecnica_2 FROM landing.tb_resta",
                    "PRUEBA_CX_PG_DWH", "mart", "tb_resta", "FULL", trunc=True, tarea="SQL_TRANSFORM", auto=True)
        c.execute("UPDATE control.etl_configuracion SET num_columnas_resta = 1 WHERE id_configuracion = %s", (r1,))
        c.execute("UPDATE control.etl_configuracion SET num_columnas_resta = 2 WHERE id_configuracion = %s", (r2,))

        # 6) Estructura: el destino existe pero le faltan campos (PG->PG, SQL Server->PG, PG->Oracle) y tipos sin definir
        p6 = proceso("PRUEBA_PRC_ESTRUCTURA")
        config(p6, "PRUEBA_EST_PG", 1, "PRUEBA_CX_PG_VENTAS", None, None,
               "SELECT id_venta, fecha_venta, monto_total, fecha_modificacion, NULL AS sin_tipo FROM public.ventas_cabecera",
               "PRUEBA_CX_PG_DWH", "landing", "tb_estructura", "FULL", trunc=True)
        config(p6, "PRUEBA_EST_MSSQL", 1, "PRUEBA_CX_SQL_RH", "dbo", "EMPLEADOS", None,
               "PRUEBA_CX_PG_DWH", "landing", "tb_empleados_parcial", "FULL", trunc=True)
        config(p6, "PRUEBA_EST_ORA", 1, "PRUEBA_CX_PG_VENTAS", None, None,
               "SELECT id_venta, monto_total, fecha_modificacion, NULL AS sin_tipo FROM public.ventas_cabecera",
               "PRUEBA_CX_ORA_FIN", "FIN", "VENTAS_PARCIAL", "FULL", trunc=True)
        p7 = proceso("PRUEBA_PRC_SUGERIR")
        config(p7, "PRUEBA_EST_SUGERIR", 1, "PRUEBA_CX_PG_VENTAS", None, None,
               "SELECT id_venta, monto_total FROM public.ventas_cabecera", "PRUEBA_CX_PG_DWH", "landing", "tb_estructura_sugerir", "FULL", trunc=True)

        # 7) Errores de tipo de datos (deben decir columna, fila y valor) y de red (reintentable)
        p8 = proceso("PRUEBA_PRC_TIPO_NUMERO")
        config(p8, "PRUEBA_TIPO_NUMERO", 1, "PRUEBA_CX_PG_VENTAS", None, None,
               "SELECT n AS id, CASE WHEN n = 3 THEN 'X-12' ELSE n::text END AS codigo FROM generate_series(1, 5) n",
               "PRUEBA_CX_PG_DWH", "landing", "tb_tipo_numero", "FULL", trunc=True)
        p9 = proceso("PRUEBA_PRC_TIPO_LARGO")
        config(p9, "PRUEBA_TIPO_LARGO", 1, "PRUEBA_CX_PG_VENTAS", None, None,
               "SELECT n AS id, CASE WHEN n = 4 THEN 'ABCDEFG' ELSE 'AB' END AS clave FROM generate_series(1, 5) n",
               "PRUEBA_CX_PG_DWH", "landing", "tb_tipo_largo", "FULL", trunc=True)
        for motor_d, cx_d, esq in (("ORA", "PRUEBA_CX_ORA_FIN", "FIN"), ("MSSQL", "PRUEBA_CX_SQL_RH", "dbo")):
            px = proceso(f"PRUEBA_PRC_TIPO_LARGO_{motor_d}")
            config(px, f"PRUEBA_TIPO_LARGO_{motor_d}", 1, "PRUEBA_CX_PG_VENTAS", None, None,
                   "SELECT n AS id, CASE WHEN n = 4 THEN 'ABCDEFG' ELSE 'AB' END AS clave FROM generate_series(1, 5) n",
                   cx_d, esq, "TIPO_LARGO", "FULL", trunc=True)
        p10 = proceso("PRUEBA_PRC_RED")
        config(p10, "PRUEBA_RED", 1, "PRUEBA_CX_PG_RED", None, None, "SELECT 10 AS n",
               "PRUEBA_CX_PG_DWH", "landing", "tb_paso_ok", "APPEND")
        # Programación desde la tabla (columnas de etl_proceso): reintentos del proceso
        c.execute("UPDATE control.etl_proceso SET reintentos = 1, espera_reintento_min = 0.02 WHERE id_proceso = %s", (p10,))

        # 4) Dependencia para el orquestador
        p4 = proceso("PRUEBA_PRC_DEPENDIENTE")
        c.execute("UPDATE control.etl_proceso SET depende_de = 'PRUEBA_PRC_VENTAS' WHERE id_proceso = %s", (p4,))
        config(p4, "PRUEBA_DEP_1", 1, "PRUEBA_CX_PG_VENTAS", None, None, "SELECT 4 AS n", "PRUEBA_CX_PG_DWH", "landing", "tb_paso_ok", "APPEND")


def main():
    preparar_pg_origen()
    preparar_pg_dwh()
    if os.getenv("SIN_MSSQL") != "1":
        preparar_mssql()
    if os.getenv("SIN_ORACLE") != "1":
        preparar_oracle()
    aplicar_migraciones()
    preparar_metadatos()
    print("Entorno de pruebas listo")


if __name__ == "__main__":
    main()
