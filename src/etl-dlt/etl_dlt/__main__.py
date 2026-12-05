"""python -m etl_dlt --control postgresql://... (--id N | --entidad CLAVE) [--columnas-dlt] [--staging]"""
import argparse
import json
import logging
import os
import sys
from dataclasses import asdict

from .carga import Opciones, cargar


def main(argv=None) -> int:
    p = argparse.ArgumentParser(prog="etl_dlt", description="Carga una etl_configuracion con dlt (PoC)")
    p.add_argument("--control", default=os.getenv("ETL_CONTROL_DSN"), help="DSN de la BD de control (o ETL_CONTROL_DSN)")
    g = p.add_mutually_exclusive_group(required=True)
    g.add_argument("--id", type=int, help="id_configuracion")
    g.add_argument("--entidad", help="clave_entidad")
    p.add_argument("--columnas-dlt", action="store_true", help="agrega _dlt_load_id/_dlt_id a la tabla destino")
    p.add_argument("--staging", action="store_true", help="replace atómico (insert-from-staging)")
    a = p.parse_args(argv)
    if not a.control:
        p.error("falta --control o ETL_CONTROL_DSN")
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s")
    op = Opciones(columnas_dlt=a.columnas_dlt, estrategia_replace="insert-from-staging" if a.staging else "truncate-and-insert")
    r = cargar(a.control, id_configuracion=a.id, clave_entidad=a.entidad, opciones=op)
    print(json.dumps(asdict(r), ensure_ascii=False, indent=2, default=str))
    return 0 if r.estado == "OK" else 1


if __name__ == "__main__":
    sys.exit(main())
