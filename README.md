# ETL Control Manager

Plataforma web para administrar los metadatos del framework ETL (esquema `control` de PostgreSQL): catálogos, configuraciones, replicación inteligente, diagnóstico de dependencias y un asistente para crear flujos ETL completos.

**Estado: Fase 2 (prototipo navegable en `src/frontend`, con datos DEMO en memoria).** La conexión real a PostgreSQL llega en la Fase 3.

- Documentación: [`documentacion/`](documentacion/) (empieza por [`00_resumen_fase1.md`](documentacion/00_resumen_fase1.md))
- Base de datos local de desarrollo: [`database/dev/`](database/dev/)
- Motor de cargas y orquestación en Python: [`src/etl-motor/`](src/etl-motor/) (manual en [`16_motor_y_orquestacion.md`](documentacion/16_motor_y_orquestacion.md))
- Instalar Airflow en Linux y programar los ETL: [`17_airflow_instalacion.md`](documentacion/17_airflow_instalacion.md)

Stack previsto: Angular + Angular Material, ASP.NET Core (.NET 10 LTS) + EF Core/Npgsql, PostgreSQL 18.
