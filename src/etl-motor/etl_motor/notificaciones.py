"""Envío de la cola control.etl_notificacion por SMTP.

El motor solo ENCOLA (estado PENDIENTE). Este módulo es el "servicio de
notificaciones": arma el cuerpo con el detalle de la ejecución y marca
ENVIADO / ERROR. Si ya existe otro servicio que consume la cola, no hace falta
ejecutarlo.
"""
from __future__ import annotations

import logging
import smtplib
from email.message import EmailMessage

from .configuracion import Configuracion
from .control import Control

log = logging.getLogger("etl_motor.notificaciones")


def _cuerpo(control: Control, n: dict) -> str:
    lineas = [f"Proceso: {n['clave_proceso']} - {n['nombre_proceso']}",
              f"Ejecución: {n['id_ejecucion']}  Corrida: {n['id_corrida']}",
              f"Estado: {n['estado_ejecucion']}  Inicio: {n['fecha_inicio']}  Fin: {n['fecha_fin']}", "",
              "Pasos:"]
    for d in control.resumen_ejecucion(n["id_ejecucion"]):
        lineas.append(f"  - {d['clave_entidad']} [{d['tipo_detalle']}] {d['estado']}: leídos {d['registros_leidos'] or 0}, "
                      f"insertados {d['registros_insertados'] or 0}, actualizados {d['registros_actualizados'] or 0}, "
                      f"{(d['duracion_min'] or 0) / 1000:.1f}s")
        if d["mensaje"]:
            lineas.append(f"      {d['mensaje']}")
        if d["errores"]:
            lineas.append(f"      Errores: {d['errores']}")
    return "\n".join(lineas)


def enviar_pendientes(cfg: Configuracion, control: Control, simular: bool = False) -> dict:
    enviados = errores = 0
    for n in control.notificaciones_pendientes():
        para, cc, bcc = [], [], []
        for parte in (n["destinatarios"] or "").split(";"):
            parte = parte.strip()
            if not parte:
                continue
            tipo, _, correo = parte.partition(":") if ":" in parte else ("TO", "", parte)
            {"CC": cc, "BCC": bcc}.get(tipo.upper(), para).append(correo.strip())
        msg = EmailMessage()
        msg["Subject"] = n["asunto"] or f"[ETL] ejecución {n['id_ejecucion']}"
        msg["From"] = cfg.smtp.remitente
        msg["To"] = ", ".join(para)
        if cc:
            msg["Cc"] = ", ".join(cc)
        msg.set_content(_cuerpo(control, n))
        if simular:
            log.info("SIMULADO %s -> %s\n%s", msg["Subject"], para + cc + bcc, msg.get_content())
            continue
        try:
            if not cfg.smtp.host:
                raise RuntimeError("smtp.host no está configurado")
            with smtplib.SMTP(cfg.smtp.host, cfg.smtp.port, timeout=30) as s:
                if cfg.smtp.starttls:
                    s.starttls()
                if cfg.smtp.user:
                    s.login(cfg.smtp.user, cfg.smtp.password or "")
                s.send_message(msg, to_addrs=para + cc + bcc)
            control.marcar_notificacion(n["id_notificacion"], "ENVIADO")
            enviados += 1
        except Exception as e:
            control.marcar_notificacion(n["id_notificacion"], "ERROR", str(e)[:2000])
            errores += 1
            log.error("Notificación %s no enviada: %s", n["id_notificacion"], e)
    return {"enviados": enviados, "errores": errores}
