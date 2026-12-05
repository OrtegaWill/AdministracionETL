# etl-dlt (prueba de concepto)

Carga genérica origen → destino con [dlt](https://dlthub.com/) guiada por **una fila** de `control.etl_configuracion`.
Orígenes y destinos: PostgreSQL, SQL Server y Oracle, en cualquier combinación.

```bash
pip install -e ".[pruebas]"            # SQL Server como destino necesita además "ODBC Driver 18 for SQL Server"
psql -f ../../database/migraciones/2026-12-05_etl_dlt.sql     # esquema etl_dlt (bitácora)
python -m etl_dlt --control postgresql://usuario:clave@host/etl_control --entidad EXT_VENTAS
python -m etl_dlt --control ... --id 12 --staging            # replace atómico (insert-from-staging)
```

```python
from etl_dlt import cargar, Opciones
r = cargar(dsn_control, id_configuracion=12)                  # r.estado, r.filas_cargadas, r.delta_nuevo, r.error...
```

Hallazgos, decisiones y comparativo contra el motor actual:
[`documentacion/18_poc_dlt.md`](../../documentacion/18_poc_dlt.md).

## Pruebas

```bash
docker compose -f ../../database/dev/docker-compose.yml up -d     # PostgreSQL 18 con el esquema control
docker compose -f pruebas/docker-compose.yml up -d                # SQL Server 2022 y Oracle Free 23
python -m pytest pruebas -v                                       # 30 pruebas (unitarias + integración)
python -m pruebas.benchmark --filas 1000000 --motor-yaml ../etl-motor/pruebas/integracion/motor.prueba.yaml
```

Las pruebas solo tocan bases locales y metadatos con claves `PRUEBA_DLT_`.
