"""Comparativo de rendimiento: PoC dlt vs motor actual (src/etl-motor, PR #6), con el mismo origen y volumen.

    python -m pruebas.benchmark --filas 1000000 [--motor-yaml ../etl-motor/pruebas/integracion/motor.prueba.yaml]

Cada corrida va en un proceso aparte para medir la memoria máxima (RSS) de esa carga sola. El destino se borra antes
de la primera corrida ("fría": incluye crear la tabla) y la segunda reusa la tabla ("caliente": truncate + insert).
"""
from __future__ import annotations

import argparse
import json
import resource
import subprocess
import sys
import time

from . import preparar as P

CASOS = [("PRUEBA_DLT_VOL_PG_PG", "PG→PG"), ("PRUEBA_DLT_VOL_PG_SQL", "PG→SQL Server"), ("PRUEBA_DLT_VOL_PG_ORA", "PG→Oracle")]


def _borrar_destinos():
    with P.pg("etl_control") as c:
        c.execute("DROP TABLE IF EXISTS dlt_landing.tb_volumen, dlt_landing.tb_volumen_motor")
    m = P.mssql("rh_dlt")
    m.cursor().execute("IF OBJECT_ID('dbo.VOLUMEN') IS NOT NULL DROP TABLE dbo.VOLUMEN; "
                       "IF OBJECT_ID('dbo.VOLUMEN_MOTOR') IS NOT NULL DROP TABLE dbo.VOLUMEN_MOTOR;")
    m.close()
    o = P.oracle()
    P.ora_drop(o.cursor(), "VOLUMEN", "VOLUMEN_MOTOR")
    o.close()


def _config_motor(entidad: str) -> int:
    """Copia de la configuración con destino *_MOTOR para que cada herramienta tenga su propia tabla."""
    with P.pg("etl_control") as c:
        c.execute("DELETE FROM control.etl_configuracion WHERE clave_entidad = %s", (entidad + "_MOTOR",))
        return c.execute("""INSERT INTO control.etl_configuracion (id_proceso, clave_entidad, descripcion, activo, orden_ejecucion,
                id_conexion_origen, esquema_origen, objeto_origen, query_origen, id_conexion_destino, esquema_destino, objeto_destino,
                tipo_carga, pre_truncate, batch_size, expresion_delta, num_columnas_resta, tipo_tarea, auto_crear_destino)
            SELECT id_proceso, clave_entidad || '_MOTOR', descripcion, activo, orden_ejecucion + 100, id_conexion_origen, esquema_origen,
                   objeto_origen, query_origen, id_conexion_destino, esquema_destino, objeto_destino || '_motor', tipo_carga, pre_truncate,
                   batch_size, expresion_delta, num_columnas_resta, tipo_tarea, auto_crear_destino
            FROM control.etl_configuracion WHERE clave_entidad = %s RETURNING id_configuracion""", (entidad,)).fetchone()[0]


def _una(herramienta: str, entidad: str, yaml: str | None) -> dict:
    if herramienta == "dlt":
        from etl_dlt import cargar
        t0 = time.perf_counter()     # se mide la carga, no el import
        r = cargar(P.CONTROL_DSN, clave_entidad=entidad)
        out = {"estado": r.estado, "filas": r.filas_cargadas, "error": (r.error or {}).get("causa")}
    else:
        from etl_motor.configuracion import cargar as cargar_cfg
        from etl_motor.motor import Motor
        t0 = time.perf_counter()
        m = Motor(cargar_cfg(yaml))
        try:
            id_cfg = _config_motor(entidad)
            c = m.iniciar_corrida("PRUEBA_DLT_PRC")
            paso = m.ejecutar_paso(m.control.configuracion(id_cfg), c["id_ejecucion"], c["id_corrida"])
            out = {"estado": paso.estado, "filas": paso.insertados, "error": paso.mensaje if paso.estado != "OK" else None}
        finally:
            m.close()
    out["segundos"] = round(time.perf_counter() - t0, 2)
    out["rss_mb"] = round(resource.getrusage(resource.RUSAGE_SELF).ru_maxrss / 1024, 1)
    return out


def _subproceso(herramienta, entidad, yaml) -> dict:
    cmd = [sys.executable, "-m", "pruebas.benchmark", "--una", herramienta, entidad] + (["--motor-yaml", yaml] if yaml else [])
    p = subprocess.run(cmd, capture_output=True, text=True)
    linea = [x for x in p.stdout.splitlines() if x.startswith("{")]
    return json.loads(linea[-1]) if linea else {"estado": "ERROR", "error": p.stderr[-800:]}


def main(argv=None):
    a = argparse.ArgumentParser()
    a.add_argument("--filas", type=int, default=1_000_000)
    a.add_argument("--motor-yaml")
    a.add_argument("--casos", default="PG_PG,PG_SQL,PG_ORA")
    a.add_argument("--una", nargs=2, metavar=("HERRAMIENTA", "ENTIDAD"))
    x = a.parse_args(argv)
    if x.una:
        print(json.dumps(_una(x.una[0], x.una[1], x.motor_yaml), ensure_ascii=False))
        return
    P.preparar_volumen(x.filas)
    _borrar_destinos()
    herramientas = ["dlt"] + (["motor"] if x.motor_yaml else [])
    filas = []
    for entidad, nombre in CASOS:
        if entidad.removeprefix("PRUEBA_DLT_VOL_") not in x.casos.split(","):
            continue
        for h in herramientas:
            for vuelta in ("fría", "caliente"):
                r = _subproceso(h, entidad, x.motor_yaml)
                r.update(caso=nombre, herramienta=h, vuelta=vuelta)
                filas.append(r)
                print(json.dumps(r, ensure_ascii=False), flush=True)
    print("\n| Caso | Herramienta | Vuelta | Filas | Segundos | Filas/s | RSS máx (MB) |\n|---|---|---|---:|---:|---:|---:|")
    for r in filas:
        fs = int(r["filas"] / r["segundos"]) if r.get("filas") and r.get("segundos") else 0
        print(f"| {r['caso']} | {r['herramienta']} | {r['vuelta']} | {r.get('filas', 0):,} | {r.get('segundos', '-')} | {fs:,} | "
              f"{r.get('rss_mb', '-')} |" + (f" {r['error'][:80]}" if r.get("error") else ""))


if __name__ == "__main__":
    main()
