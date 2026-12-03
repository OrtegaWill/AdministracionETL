# etl-motor

Motor de cargas origen → destino guiado por `control.etl_configuracion`, con orquestador ligero (cron, dependencias,
reintentos, API) y fábrica de DAGs para Airflow. PostgreSQL, SQL Server y Oracle.

```bash
pip install -e ".[todos]"
cp config/motor.ejemplo.yaml config/motor.yaml     # conexión a la BD de control y programación
python -m etl_motor validar  --proceso PRC_INGESTION_VENTAS
python -m etl_motor ejecutar --proceso PRC_INGESTION_VENTAS
python -m etl_motor orquestador
```

Manual completo: [`documentacion/15_motor_y_orquestacion.md`](../../documentacion/15_motor_y_orquestacion.md).

No crea tablas ni objetos en la BD de control: la trazabilidad va a las tablas existentes (`etl_ejecucion`,
`etl_ejecucion_detalle`, `etl_error`, `etl_checkpoint`, `etl_notificacion`, `etl_bloqueo_log`) y la programación vive en
el YAML.
