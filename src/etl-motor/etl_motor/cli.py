"""Línea de comandos: python -m etl_motor <comando>.

Códigos de salida: 0 OK, 1 ERROR en la carga, 2 error de configuración, 3 proceso ya en ejecución.
"""
from __future__ import annotations

import argparse
import json
import logging
import sys

from . import configuracion, registro
from .errores import ErrorConfiguracion, ProcesoEnEjecucion

log = logging.getLogger("etl_motor")


def _tabla(filas: list[dict]) -> str:
    if not filas:
        return "(sin filas)"
    cols = list(filas[0])
    anchos = {c: min(60, max(len(c), *(len(str(f.get(c, ""))) for f in filas))) for c in cols}
    lineas = ["  ".join(c.ljust(anchos[c]) for c in cols), "  ".join("-" * anchos[c] for c in cols)]
    lineas += ["  ".join(str(f.get(c, ""))[:60].ljust(anchos[c]) for c in cols) for f in filas]
    return "\n".join(lineas)


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="etl_motor", description="Motor y orquestador de cargas definido por control.etl_configuracion")
    ap.add_argument("--config", help="Ruta del YAML (por defecto ETL_MOTOR_CONFIG o config/motor.yaml)")
    ap.add_argument("--nivel-log", default="INFO")
    sub = ap.add_subparsers(dest="comando", required=True)

    e = sub.add_parser("ejecutar", help="Ejecuta un proceso completo (o algunas entidades)")
    e.add_argument("--proceso", required=True, help="clave_proceso")
    e.add_argument("--entidades", help="clave_entidad separadas por coma (opcional)")
    e.add_argument("--reanudar", type=int, help="id_ejecucion fallida: repite solo los pasos que no terminaron OK")
    e.add_argument("--observaciones")
    e.add_argument("--json", action="store_true", help="Imprime una línea final 'RESULTADO {json}' (la usa el orquestador)")

    p = sub.add_parser("plan", help="Muestra los pasos en orden, sin ejecutar")
    p.add_argument("--proceso", required=True)

    v = sub.add_parser("validar", help="Revisión previa sin escribir: metadatos, drivers, conectividad y destinos")
    v.add_argument("--proceso", required=True)
    v.add_argument("--sin-conectar", action="store_true", help="No intenta conectarse a orígenes/destinos")

    c = sub.add_parser("probar-conexion", help="Abre y cierra una conexión de etl_conexion")
    c.add_argument("clave_conexion")

    sub.add_parser("orquestador", help="Inicia el orquestador (programación, dependencias, reintentos y API)")

    x = sub.add_parser("exportar-airflow", help="Escribe la foto de metadatos y los cupos por conexión para Airflow")
    x.add_argument("--foto", help="Ruta del JSON que lee la fábrica de DAGs (ETL_AIRFLOW_FOTO)")
    x.add_argument("--pools", help="Ruta del JSON para 'airflow pools import'")

    n = sub.add_parser("notificar", help="Envía por SMTP las notificaciones PENDIENTE")
    n.add_argument("--simular", action="store_true")

    a = ap.parse_args(argv)
    cfg = configuracion.cargar(a.config)
    registro.configurar(cfg.motor.directorio_logs, "orquestador" if a.comando == "orquestador" else "etl-motor", a.nivel_log)

    if a.comando == "exportar-airflow":
        from pathlib import Path
        from .control import Control
        from .exportar import exportar
        ctl = Control(cfg.control)
        try:
            r = exportar(cfg, ctl, Path(a.foto) if a.foto else None, Path(a.pools) if a.pools else None)
        finally:
            ctl.close()
        for e in r["errores"]:
            log.error("Proceso %s omitido en la foto: %s", e["proceso"], e["error"])
        print(json.dumps(r, ensure_ascii=False))
        return 0  # un proceso mal configurado no debe frenar la actualización de los demás

    if a.comando == "orquestador":
        from .orquestador import Orquestador
        Orquestador(cfg).correr()
        return 0

    from .motor import Motor
    motor = Motor(cfg)
    try:
        if a.comando == "ejecutar":
            entidades = [x.strip() for x in a.entidades.split(",")] if a.entidades else None
            try:
                res = motor.ejecutar_proceso(a.proceso, entidades, a.reanudar, a.observaciones)
            except ProcesoEnEjecucion as ex:
                log.warning(str(ex))
                if a.json:
                    print("RESULTADO " + json.dumps({"estado": "OMITIDO", "mensaje": str(ex)}), flush=True)
                return 3
            except ErrorConfiguracion as ex:
                log.error(str(ex))
                if a.json:
                    print("RESULTADO " + json.dumps({"estado": "ERROR_CONFIG", "mensaje": str(ex)}), flush=True)
                return 2
            print(_tabla([{"orden": i + 1, "entidad": p.clave_entidad, "estado": p.estado, "leidos": p.leidos,
                           "insertados": p.insertados, "intentos": p.intentos, "delta": p.nuevo_delta or "",
                           "detalle": p.mensaje or "; ".join(p.advertencias)} for i, p in enumerate(res.pasos)]))
            for p in res.pasos:
                if p.diagnostico:
                    d = p.diagnostico
                    print(f"\n--- Diagnóstico de {p.clave_entidad} ---")
                    print(f"Categoría: {d['categoria']} ({'reintentable' if d['reintentable'] else 'no reintentable'}), etapa {d['etapa']}"
                          + (f", código {d['codigo']}" if d.get("codigo") else ""))
                    print(f"Causa: {d['causa']}")
                    if d.get("sugerencia"):
                        print(f"Qué hacer: {d['sugerencia']}")
                    if d.get("sql_sugerido"):
                        print("SQL sugerido:\n  " + ";\n  ".join(d["sql_sugerido"]) + ";")
            print(f"\nEjecución {res.id_ejecucion} ({res.id_corrida}): {res.estado} - {res.mensaje}")
            if a.json:
                print("RESULTADO " + json.dumps(res.como_dict(), default=str), flush=True)
            return 0 if res.estado == "OK" else 1
        if a.comando == "plan":
            print(_tabla(motor.plan(a.proceso)))
            return 0
        if a.comando == "validar":
            hallazgos = motor.validar(a.proceso, not a.sin_conectar)
            print(_tabla(hallazgos))
            return 2 if any(h["nivel"] == "ERROR" for h in hallazgos) else 0
        if a.comando == "probar-conexion":
            from . import dialectos
            cx = motor.control.conexion_por_clave(a.clave_conexion)
            d = dialectos.para_tipo(cx.tipo_conexion, cx.clave_conexion)
            d.conectar(cx.propiedades, cx.clave_conexion, "etl-motor:prueba").close()
            print(f"Conexión {cx.clave_conexion} ({d.nombre}) OK")
            return 0
        if a.comando == "notificar":
            from .notificaciones import enviar_pendientes
            print(enviar_pendientes(cfg, motor.control, a.simular))
            return 0
    except ErrorConfiguracion as ex:
        log.error(str(ex))
        return 2
    finally:
        motor.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
