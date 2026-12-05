"""Entorno de pruebas de la PoC dlt (SOLO bases locales de prueba, nunca la BD real).

Contenedores: database/dev/docker-compose.yml (PostgreSQL 18 con el esquema control) y
src/etl-dlt/pruebas/docker-compose.yml (SQL Server 2022 y Oracle Free 23).
Crea orígenes en los tres motores, limpia destinos y registra metadatos con claves PRUEBA_DLT_.
"""
from __future__ import annotations

import os
import time
from pathlib import Path

import psycopg

PG = dict(host=os.getenv("PG_HOST", "localhost"), port=int(os.getenv("PG_PORT", 5432)), user="postgres", password="postgres")
MSSQL = dict(host=os.getenv("MSSQL_HOST", "localhost"), port=int(os.getenv("MSSQL_PORT", 1433)), user="sa",
             password=os.getenv("MSSQL_PASSWORD", "Prueba_Etl_2026!"))
ORA = dict(host=os.getenv("ORA_HOST", "localhost"), port=int(os.getenv("ORA_PORT", 1521)), service="FREEPDB1", user="fin", password="fin")
CONTROL_DSN = f"postgresql://{PG['user']}:{PG['password']}@{PG['host']}:{PG['port']}/etl_control"
MIGRACION = Path(__file__).resolve().parents[3] / "database" / "migraciones" / "2026-12-05_etl_dlt.sql"


def pg(db: str):
    return psycopg.connect(dbname=db, autocommit=True, **PG)


def mssql(db: str | None = None):
    import pymssql
    for _ in range(60):
        try:
            return pymssql.connect(server=MSSQL["host"], port=str(MSSQL["port"]), user=MSSQL["user"], password=MSSQL["password"],
                                   database=db or "master", autocommit=True)
        except Exception:
            time.sleep(3)
    raise RuntimeError("SQL Server no respondió")


def oracle():
    import oracledb
    for _ in range(100):
        try:
            return oracledb.connect(user=ORA["user"], password=ORA["password"], dsn=f"{ORA['host']}:{ORA['port']}/{ORA['service']}")
        except Exception:
            time.sleep(3)
    raise RuntimeError("Oracle no respondió")


def ora_drop(cur, *tablas):
    for t in tablas:
        cur.execute(f"BEGIN EXECUTE IMMEDIATE 'DROP TABLE {t} PURGE'; EXCEPTION WHEN OTHERS THEN NULL; END;")


# ------------------------------------------------------------------------------------------------ orígenes
def preparar_pg():
    with pg("postgres") as c:
        if not c.execute("SELECT 1 FROM pg_database WHERE datname = 'ventas_dlt'").fetchone():
            c.execute("CREATE DATABASE ventas_dlt")
    with pg("ventas_dlt") as c:
        c.execute("""
        DROP TABLE IF EXISTS public.ventas, public.clientes, public.volumen;
        CREATE TABLE public.ventas (id_venta int PRIMARY KEY, fecha_venta date, id_cliente int, monto numeric(12,2),
                                    fecha_modificacion timestamp(6));
        INSERT INTO public.ventas VALUES
          (1,'2026-11-01',10,100.50,'2026-11-01 10:00:00'),(2,'2026-11-02',10,200.00,'2026-11-02 10:00:00'),
          (3,'2026-11-03',20,50.25,'2026-11-03 10:00:00'),(4,'2026-11-04',30,75.00,'2026-11-04 10:00:00.123456'),
          (5,'2026-11-05',20,10.00,'2026-11-05 10:00:00');
        -- nombres "difíciles": acentos, ñ, espacios, camelCase, y una columna siempre NULL
        CREATE TABLE public.clientes ("ID_CLIENTE" int, "Nombre Completo" varchar(100), "Año" int, "montoTotal" numeric(14,4),
                                      "fecha-alta" timestamptz, activo boolean, notas text);
        INSERT INTO public.clientes VALUES
          (10,'Ana Pérez',2020,1500.1234,'2020-01-15 08:00:00-06',true,NULL),
          (20,'José Ñúñez',2021,99999999.9999,'2021-06-01 12:30:00+00',false,NULL),
          (30,'Luisa "Lu" O''Neil',2019,0,'2019-03-20 00:00:00-06',true,NULL);
        CREATE TABLE public.volumen (id bigint PRIMARY KEY, cuenta varchar(30), importe numeric(14,2), fecha timestamp(6),
                                     activo boolean, descripcion text, cantidad int, factor double precision);
        """)


def preparar_volumen(filas: int):
    with pg("ventas_dlt") as c:
        c.execute("TRUNCATE public.volumen")
        c.execute("""INSERT INTO public.volumen
                     SELECT g, 'CTA-' || lpad((g %% 9999)::text, 4, '0'), (g %% 100000) / 100.0,
                            '2026-01-01'::timestamp + g * interval '1 second', g %% 2 = 0, 'Descripción del movimiento ' || g,
                            (g %% 1000)::int, g / 7.0
                     FROM generate_series(1, %s) g""", (filas,))


def preparar_mssql():
    c = mssql()
    c.cursor().execute("IF DB_ID('rh_dlt') IS NULL CREATE DATABASE rh_dlt")
    c.close()
    c = mssql("rh_dlt")
    cur = c.cursor()
    cur.execute("""
    IF OBJECT_ID('dbo.EMPLEADOS') IS NOT NULL DROP TABLE dbo.EMPLEADOS;
    IF OBJECT_ID('dbo.VENTAS_DESTINO') IS NOT NULL DROP TABLE dbo.VENTAS_DESTINO;
    IF OBJECT_ID('dbo.CLAVE_CORTA') IS NOT NULL DROP TABLE dbo.CLAVE_CORTA;
    CREATE TABLE dbo.EMPLEADOS (ID_EMPLEADO INT PRIMARY KEY, NOMBRE NVARCHAR(100), SALARIO DECIMAL(12,2), ALTA DATETIME2,
                                ACTIVO BIT, ACTUALIZADO DATETIME2);
    INSERT INTO dbo.EMPLEADOS VALUES (1,N'Ana Pérez',25000.50,'2020-01-15',1,'2026-11-01 09:00'),
                                     (2,N'Luis Gómez',18000,'2021-06-01',1,'2026-11-02 09:00'),
                                     (3,N'María Ñúñez',30000,'2019-03-20',0,'2026-11-03 09:00');
    -- destino existente creado por un DBA en MAYÚSCULAS y con menos columnas que el origen
    CREATE TABLE dbo.VENTAS_DESTINO (ID_VENTA INT, FECHA_VENTA DATE);
    -- destino existente con una columna demasiado corta para el dato del origen
    CREATE TABLE dbo.CLAVE_CORTA (ID_VENTA INT, CUENTA NVARCHAR(3));
    """)
    c.close()


def preparar_oracle():
    c = oracle()
    cur = c.cursor()
    ora_drop(cur, "POLIZAS", "CLIENTES_ORA", "EMPLEADOS_ORA", "VENTAS_ORA")
    cur.execute("CREATE TABLE POLIZAS (ID_POLIZA NUMBER(10) PRIMARY KEY, CUENTA VARCHAR2(30), IMPORTE NUMBER(14,2), "
                "FECHA DATE, NOTA CLOB, FACTOR NUMBER)")
    cur.executemany("INSERT INTO POLIZAS VALUES (:1, :2, :3, TO_DATE(:4,'YYYY-MM-DD'), :5, :6)",
                    [(i, f"CTA-{i:04d}", i * 10.5, f"2026-11-{(i % 28) + 1:02d}", f"nota {i} ñ", i / 3) for i in range(1, 101)])
    c.commit()
    # tablas _dlt_* de corridas anteriores en el esquema FIN
    cur.execute("SELECT table_name FROM user_tables WHERE table_name LIKE '\\_dlt%' ESCAPE '\\'")
    ora_drop(cur, *[f'"{r[0]}"' for r in cur.fetchall()])
    c.close()


def preparar_destinos():
    with pg("etl_control") as c:
        c.execute("DROP SCHEMA IF EXISTS dlt_landing CASCADE; DROP SCHEMA IF EXISTS dlt_landing_staging CASCADE; "
                  "CREATE SCHEMA dlt_landing;")
        c.execute("CREATE TABLE dlt_landing.tb_existente (id_venta int, monto numeric(12,2))")
        c.execute("INSERT INTO dlt_landing.tb_existente VALUES (100, 1.00), (200, 2.00)")
        c.execute(MIGRACION.read_text(encoding="utf-8"))


# ------------------------------------------------------------------------------------------------ metadatos
def preparar_metadatos() -> dict[str, int]:
    with pg("etl_control") as c:
        c.execute("""
        DELETE FROM etl_dlt.carga WHERE clave_entidad LIKE 'PRUEBA\\_DLT\\_%';
        DELETE FROM control.etl_error WHERE id_ejecucion_detalle IN (SELECT d.id_ejecucion_detalle FROM control.etl_ejecucion_detalle d
            JOIN control.etl_ejecucion e ON e.id_ejecucion = d.id_ejecucion JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso
            WHERE p.clave_proceso LIKE 'PRUEBA\\_DLT\\_%');
        DELETE FROM control.etl_checkpoint WHERE id_configuracion IN (SELECT c.id_configuracion FROM control.etl_configuracion c
            JOIN control.etl_proceso p ON p.id_proceso = c.id_proceso WHERE p.clave_proceso LIKE 'PRUEBA\\_DLT\\_%');
        DELETE FROM control.etl_ejecucion_detalle WHERE id_ejecucion IN (SELECT e.id_ejecucion FROM control.etl_ejecucion e
            JOIN control.etl_proceso p ON p.id_proceso = e.id_proceso WHERE p.clave_proceso LIKE 'PRUEBA\\_DLT\\_%');
        DELETE FROM control.etl_ejecucion WHERE id_proceso IN (SELECT id_proceso FROM control.etl_proceso WHERE clave_proceso LIKE 'PRUEBA\\_DLT\\_%');
        DELETE FROM control.etl_configuracion WHERE id_proceso IN (SELECT id_proceso FROM control.etl_proceso WHERE clave_proceso LIKE 'PRUEBA\\_DLT\\_%');
        DELETE FROM control.etl_proceso WHERE clave_proceso LIKE 'PRUEBA\\_DLT\\_%';
        DELETE FROM control.etl_conexion_propiedad WHERE id_conexion IN (SELECT id_conexion FROM control.etl_conexion WHERE clave_conexion LIKE 'PRUEBA\\_DLT\\_%');
        DELETE FROM control.etl_conexion WHERE clave_conexion LIKE 'PRUEBA\\_DLT\\_%';
        """)
        cxs = {
            "PRUEBA_DLT_PG_VENTAS": ("POSTGRESQL", dict(host=PG["host"], port=PG["port"], database="ventas_dlt", user="postgres", password="postgres")),
            "PRUEBA_DLT_PG_DWH": ("POSTGRESQL", dict(host=PG["host"], port=PG["port"], db_name="etl_control", user="postgres", password="postgres")),
            "PRUEBA_DLT_SQL_RH": ("SQLSERVER", dict(host=MSSQL["host"], port=MSSQL["port"], database="rh_dlt", user="sa", password=MSSQL["password"])),
            "PRUEBA_DLT_ORA_FIN": ("ORACLE", dict(host=ORA["host"], port=ORA["port"], service_name=ORA["service"], user="fin", password="fin")),
            "PRUEBA_DLT_PG_RED": ("POSTGRESQL", dict(host=PG["host"], port=5499, database="ventas_dlt", user="postgres", password="postgres")),
        }
        ids = {}
        for clave, (tipo, props) in cxs.items():
            ids[clave] = c.execute("""INSERT INTO control.etl_conexion (clave_conexion, nombre, tipo_conexion, activo, descripcion)
                                      VALUES (%s, %s, %s, true, 'PRUEBA PoC dlt') RETURNING id_conexion""", (clave, clave, tipo)).fetchone()[0]
            for k, v in props.items():
                c.execute("INSERT INTO control.etl_conexion_propiedad (id_conexion, nombre_propiedad, valor_propiedad) VALUES (%s,%s,%s)",
                          (ids[clave], k, str(v)))
        pid = c.execute("""INSERT INTO control.etl_proceso (clave_proceso, nombre, descripcion, activo, enviar_correo)
                           VALUES ('PRUEBA_DLT_PRC', 'PRUEBA_DLT_PRC', 'PoC dlt', true, false) RETURNING id_proceso""").fetchone()[0]
        cfg: dict[str, int] = {}

        def config(entidad, o, eo, oo, q, d, ed, od, carga, trunc=False, delta=None, resta=None, auto=True, lote=1000, tarea="EXTRACCION"):
            cfg[entidad] = c.execute("""INSERT INTO control.etl_configuracion (id_proceso, clave_entidad, descripcion, activo, orden_ejecucion,
                    id_conexion_origen, esquema_origen, objeto_origen, query_origen, id_conexion_destino, esquema_destino, objeto_destino,
                    tipo_carga, pre_truncate, batch_size, expresion_delta, num_columnas_resta, tipo_tarea, auto_crear_destino)
                    VALUES (%s,%s,'PRUEBA dlt',true,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s) RETURNING id_configuracion""",
                                     (pid, entidad, len(cfg) + 1, ids[o], eo, oo, q, ids[d], ed, od, carga, trunc, lote, delta, resta,
                                      tarea, auto)).fetchone()[0]

        V, DWH, RH, FIN = "PRUEBA_DLT_PG_VENTAS", "PRUEBA_DLT_PG_DWH", "PRUEBA_DLT_SQL_RH", "PRUEBA_DLT_ORA_FIN"
        # Consultas libres + num_columnas_resta: las 2 últimas (columna de auditoría y un cálculo) no pasan
        config("PRUEBA_DLT_CLIENTES", V, None, None,
               'SELECT "ID_CLIENTE", "Nombre Completo", "Año", "montoTotal", "fecha-alta", activo, notas, '
               "now() AS fec_extraccion, 'x' AS marca FROM public.clientes", DWH, "dlt_landing", "tb_clientes", "FULL", trunc=True, resta=2)
        # DELTA con :LAST_DELTA; la columna del delta es la última y se resta (num_columnas_resta=1)
        config("PRUEBA_DLT_VENTAS_DELTA", V, None, None,
               "SELECT id_venta, fecha_venta, id_cliente, monto, fecha_modificacion FROM public.ventas WHERE fecha_modificacion > :LAST_DELTA",
               DWH, "dlt_landing", "tb_ventas_delta", "DELTA", delta="fecha_modificacion", resta=1, lote=2)
        # DELTA sin marcador: se envuelve con WHERE expresion_delta > checkpoint
        config("PRUEBA_DLT_VENTAS_OBJ", V, "public", "ventas", None, DWH, "dlt_landing", "tb_ventas_obj", "INCREMENTAL",
               delta="fecha_modificacion")
        config("PRUEBA_DLT_EMPLEADOS_SQL_PG", RH, "dbo", "EMPLEADOS", None, DWH, "dlt_landing", "tb_empleados", "FULL", trunc=True)
        config("PRUEBA_DLT_POLIZAS_ORA_PG", FIN, None, None, "SELECT ID_POLIZA, CUENTA, IMPORTE, FECHA, NOTA, FACTOR FROM POLIZAS",
               DWH, "dlt_landing", "tb_polizas", "FULL", trunc=True, lote=40)
        # Destino SQL Server ya existente en MAYÚSCULAS con menos columnas (evolución de esquema)
        config("PRUEBA_DLT_VENTAS_PG_SQL", V, "public", "ventas", None, RH, "dbo", "VENTAS_DESTINO", "FULL", trunc=True)
        config("PRUEBA_DLT_CLIENTES_PG_ORA", V, None, None,
               'SELECT "ID_CLIENTE", "Nombre Completo", "Año", "montoTotal", "fecha-alta", activo, notas FROM public.clientes',
               FIN, None, "CLIENTES_ORA", "FULL", trunc=True)
        config("PRUEBA_DLT_EMPLEADOS_SQL_ORA", RH, None, None, "SELECT * FROM dbo.EMPLEADOS WHERE ACTUALIZADO > :LAST_DELTA",
               FIN, "FIN", "EMPLEADOS_ORA", "DELTA", delta="ACTUALIZADO")
        config("PRUEBA_DLT_POLIZAS_ORA_SQL", FIN, None, "POLIZAS", None, RH, "dbo", "POLIZAS_DESDE_ORA", "FULL", trunc=True)
        # ---- errores
        config("PRUEBA_DLT_ERR_COLUMNA", V, None, None, "SELECT id_venta, no_existe FROM public.ventas", DWH, "dlt_landing", "tb_err", "FULL")
        config("PRUEBA_DLT_ERR_RED", "PRUEBA_DLT_PG_RED", "public", "ventas", None, DWH, "dlt_landing", "tb_err", "FULL")
        config("PRUEBA_DLT_ERR_SIN_DESTINO", V, "public", "ventas", None, DWH, "dlt_landing", "tb_no_existe", "FULL", auto=False)
        config("PRUEBA_DLT_ERR_LARGO", V, None, None, "SELECT id_venta, 'CTA-' || id_venta AS cuenta FROM public.ventas",
               RH, "dbo", "CLAVE_CORTA", "FULL", trunc=True)
        config("PRUEBA_DLT_ERR_RESTA", V, None, None, "SELECT id_venta, monto FROM public.ventas", DWH, "dlt_landing", "tb_err", "FULL", resta=2)
        config("PRUEBA_DLT_ERR_TRANSFORM", DWH, None, None, "SELECT 1 AS n", DWH, "dlt_landing", "tb_err", "FULL", tarea="SQL_TRANSFORM")
        # Replace que falla al escribir: ¿el destino queda vacío? (truncate-and-insert vs insert-from-staging)
        config("PRUEBA_DLT_ERR_ATOMICO", V, None, None, "SELECT id_venta, 'abc' AS monto FROM public.ventas", DWH, "dlt_landing",
               "tb_existente", "FULL", trunc=True)
        # Con columnas de trazabilidad de dlt (_dlt_load_id, _dlt_id)
        config("PRUEBA_DLT_CLIENTES_TRAZA", V, "public", "clientes", None, DWH, "dlt_landing", "tb_clientes_traza", "FULL", trunc=True)
        # ---- volumen (comparativo de rendimiento)
        config("PRUEBA_DLT_VOL_PG_PG", V, "public", "volumen", None, DWH, "dlt_landing", "tb_volumen", "FULL", trunc=True, lote=50000)
        config("PRUEBA_DLT_VOL_PG_SQL", V, "public", "volumen", None, RH, "dbo", "VOLUMEN", "FULL", trunc=True, lote=50000)
        config("PRUEBA_DLT_VOL_PG_ORA", V, "public", "volumen", None, FIN, "FIN", "VOLUMEN", "FULL", trunc=True, lote=50000)
        return cfg


def main():
    preparar_pg()
    preparar_mssql()
    preparar_oracle()
    preparar_destinos()
    ids = preparar_metadatos()
    print("Entorno de pruebas dlt listo:", len(ids), "configuraciones")


if __name__ == "__main__":
    main()
