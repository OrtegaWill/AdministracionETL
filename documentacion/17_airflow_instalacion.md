# 17. Instalar Airflow en Linux y programar los ETL de `etl_configuracion`

Manual de punta a punta para dejar **Apache Airflow 3.4.0** operativo en un servidor Linux y ejecutando las cargas que
define el esquema `control`. Se probó completo, copiando estos comandos, en un Ubuntu 24.04 limpio con systemd: servicios
sanos, DAGs generados desde la tabla, corrida por cron tomado de `programacion_cron`, proceso dependiente disparado al
terminar el anterior, error de tipo de dato que falla sin reintentar y un proceso nuevo dado de alta en la tabla que
apareció y corrió en menos de un minuto.

**¿Va a funcionar e integrarse con `etl_configuracion`?** Sí. Airflow no guarda la definición de las cargas: la fábrica
`etl_control_dags.py` lee `etl_proceso` y `etl_configuracion` y genera **un DAG por proceso activo**, con un grupo de
tareas por `orden_ejecucion` (mismo orden = en paralelo). Cada tarea llama al motor Python, que hace la carga, crea o
ajusta el destino, guarda checkpoint y deja todo en `etl_ejecucion`, `etl_ejecucion_detalle` y `etl_error`, igual que
el orquestador ligero. Un proceso nuevo dado de alta en la tabla aparece solo en Airflow en menos de un minuto.

El horario también sale de la tabla: con la migración `database/migraciones/2026-12-04_etl_proceso_programacion.sql`
(decisión de Will del 4 de diciembre), `etl_proceso` tiene `programacion_cron`, `depende_de`, `reintentos`,
`espera_reintento_min` y `timeout_min`. Dar de alta un proceso con su cron basta para que Airflow lo ejecute a su hora;
no hay que editar archivos ni reiniciar servicios.

## 17.1 Arquitectura

| Componente | Qué hace | Puerto |
|---|---|---|
| `airflow api-server` | Interfaz web y API (incluida la API que usan las tareas para reportar su estado) | 8080 |
| `airflow scheduler` | Decide qué corre y cuándo; con LocalExecutor también ejecuta las tareas | — |
| `airflow dag-processor` | Lee la carpeta de DAGs; aquí corre la fábrica que consulta el esquema control | — |
| `airflow triggerer` | Esperas diferidas (sensores asíncronos) | — |
| PostgreSQL `airflow_meta` | Estado propio de Airflow. **Base aparte, nunca el esquema control** | 5432 |
| Motor `etl_motor` | Hace las cargas; lo importan las tareas | — |

Red necesaria desde este servidor: a la BD de control (PostgreSQL) y a cada servidor de origen y destino configurado en
`etl_conexion` (PostgreSQL 5432, SQL Server 1433, Oracle 1521, o los puertos que usen).

## 17.2 Requisitos

- Ubuntu 24.04 LTS (o 22.04) o RHEL/Rocky/Alma 9. Se usan comandos de Ubuntu; la tabla de 17.4 da los equivalentes de RHEL.
- 4 vCPU, 8 GB de RAM y 50 GB de disco como punto de partida (LocalExecutor). Cada carga en paralelo es un proceso Python.
- Python 3.11, 3.12 o 3.13 (Ubuntu 24.04 trae 3.12; Airflow 3.4.0 admite 3.11 a 3.14).
- Acceso a internet (o a un espejo de PyPI) para instalar paquetes.
- Un usuario con `sudo`.

## 17.3 Paso 0. Columnas de programación en la BD de control

Una sola vez, con un usuario que pueda alterar `control.etl_proceso` (el script es idempotente y no crea tablas):

```bash
psql "host=<servidor_control> dbname=etl_control user=<dueño_del_esquema>" \
     -f database/migraciones/2026-12-04_etl_proceso_programacion.sql
```

| Columna | Ejemplo | Significado |
|---|---|---|
| `programacion_cron` | `0 2 * * *` | Cron de 5 campos (minuto hora día mes día_semana) en la zona horaria del orquestador. NULL = sin horario propio |
| `depende_de` | `PRC_INGESTION_VENTAS, PRC_CATALOGOS` | Procesos previos. Sin cron: corre cuando todos terminan OK. Con cron: a su hora espera su OK del día |
| `reintentos` | `2` | Reintentos de cada tarea ante fallas transitorias (NULL = 2) |
| `espera_reintento_min` | `10` | Espera antes del primer reintento; se duplica en cada intento (NULL = 10) |
| `timeout_min` | `120` | Tiempo máximo de cada tarea (NULL = sin límite) |

Si una columna queda en NULL se usa `orquestador.procesos.<clave>` de `motor.yaml`, si existe. Si la migración aún no se
aplicó, todo funciona igual leyendo solo el YAML.

```sql
UPDATE control.etl_proceso SET programacion_cron = '0 2 * * *', reintentos = 2, timeout_min = 120
WHERE clave_proceso = 'PRC_INGESTION_VENTAS';
UPDATE control.etl_proceso SET depende_de = 'PRC_INGESTION_VENTAS' WHERE clave_proceso = 'PRC_MART_VENTAS';
```

## 17.4 Paso 1. Paquetes del sistema

```bash
sudo apt-get update
sudo apt-get install -y python3 python3-venv python3-dev build-essential git curl tzdata \
                        postgresql postgresql-contrib libpq-dev
sudo timedatectl set-timezone America/Mexico_City   # opcional: logs en hora local
```

| Ubuntu | RHEL / Rocky / Alma 9 |
|---|---|
| `python3 python3-venv python3-dev` | `python3.12 python3.12-devel` |
| `build-essential` | `gcc gcc-c++ make` |
| `postgresql postgresql-contrib` | `postgresql-server postgresql-contrib` + `postgresql-setup --initdb` |
| `libpq-dev` | `libpq-devel` |

No hace falta instalar clientes de SQL Server ni de Oracle: `pymssql` trae FreeTDS en su paquete y `oracledb` funciona en
modo *thin*, sin Oracle Client.

## 17.5 Paso 2. Usuario y carpetas

```bash
sudo useradd --system --create-home --home-dir /opt/airflow --shell /bin/bash airflow
sudo mkdir -p /opt/airflow/{dags,logs,plugins} /opt/etl/config /opt/etl/logs /etc/airflow
sudo chown -R airflow:airflow /opt/airflow /opt/etl
```

## 17.6 Paso 3. Base de metadatos de Airflow

Airflow necesita su propia base. Puede estar en este mismo servidor (como aquí) o en otro servidor PostgreSQL; lo que no
debe hacer es usar la base o el esquema `control`.

```bash
sudo systemctl enable --now postgresql
sudo -u postgres psql -v ON_ERROR_STOP=1 <<'SQL'
CREATE USER airflow WITH PASSWORD 'Airflow_Meta_2026';
CREATE DATABASE airflow_meta OWNER airflow ENCODING 'UTF8';
SQL
```

## 17.7 Paso 4. Instalar Airflow

Airflow se instala con su archivo de *constraints* para que todas las dependencias queden en versiones probadas juntas.
`PY` debe coincidir con la versión de Python del servidor.

```bash
sudo -u airflow bash <<'EOF'
set -e
AIRFLOW_VERSION=3.4.0
PY=$(python3 -c 'import sys; print(f"{sys.version_info[0]}.{sys.version_info[1]}")')
CONSTRAINTS="https://raw.githubusercontent.com/apache/airflow/constraints-${AIRFLOW_VERSION}/constraints-${PY}.txt"
python3 -m venv /opt/airflow/venv
/opt/airflow/venv/bin/pip install --upgrade pip
/opt/airflow/venv/bin/pip install "apache-airflow[postgres]==${AIRFLOW_VERSION}" apache-airflow-providers-fab \
     --constraint "${CONSTRAINTS}"
echo "${CONSTRAINTS}" > /opt/airflow/constraints.url
EOF
sudo -u airflow /opt/airflow/venv/bin/airflow version
```

Paquetes que quedan instalados y para qué sirven:

| Paquete | Para qué |
|---|---|
| `apache-airflow==3.4.0` | Airflow |
| `apache-airflow-providers-postgres` (extra `[postgres]`) | Conexión de Airflow a su base `airflow_meta` |
| `apache-airflow-providers-fab` | Inicio de sesión con usuarios y roles en la interfaz web |
| `psycopg[binary]`, `PyYAML`, `croniter` | Motor: BD de control y PostgreSQL, configuración, cron |
| `pymssql` | Motor: SQL Server |
| `oracledb` | Motor: Oracle (modo thin) |

## 17.8 Paso 5. Instalar el motor de cargas

Copia la carpeta `src/etl-motor` del repositorio al servidor, en `/opt/etl/etl-motor`. Con git (el repositorio es
privado: usa un token de acceso o una llave de despliegue):

```bash
sudo -u airflow git clone https://github.com/OrtegaWill/AdministracionETL.git /opt/etl/repo
sudo -u airflow ln -s /opt/etl/repo/src/etl-motor /opt/etl/etl-motor
```

o sin git, desde tu equipo: `scp -r src/etl-motor usuario@servidor:/tmp/` y luego
`sudo mv /tmp/etl-motor /opt/etl/ && sudo chown -R airflow:airflow /opt/etl/etl-motor`.

Instálalo en el mismo entorno de Airflow, con las mismas *constraints*:

```bash
sudo -u airflow bash -c '/opt/airflow/venv/bin/pip install "/opt/etl/etl-motor[todos]" --constraint "$(cat /opt/airflow/constraints.url)"'
sudo -u airflow /opt/airflow/venv/bin/python -c "import etl_motor, psycopg, pymssql, oracledb; print('motor OK')"
```

## 17.9 Paso 6. Configuración del motor (`motor.yaml`)

Parte del ejemplo `config/motor.ejemplo.yaml`. Lo mínimo es la conexión a la BD de control. La sección
`orquestador.procesos` es opcional: solo es respaldo para las columnas de programación que queden en NULL.

```bash
sudo -u airflow tee /opt/etl/config/motor.yaml > /dev/null <<'YAML'
control:
  host: 10.0.0.10            # servidor de la BD de control
  port: 5432
  database: etl_control
  user: etl_motor
  password: "CambiaEsta"     # texto plano, como el resto del proyecto (o variable ETL_CONTROL_PASSWORD)
  application_name: etl-motor-airflow

motor:
  usuario_ejecucion: airflow          # queda en etl_ejecucion.usuario_ejecucion
  directorio_logs: /opt/etl/logs
  reintentos_tarea: 2                 # reintentos dentro de la tarea, solo fallas de red/timeout/bloqueo
  espera_reintento_seg: 30
  lock_timeout_seg: 60
  crear_destino_si_no_existe: true
  columnas_faltantes: agregar         # agregar | sugerir | omitir

orquestador:
  zona_horaria: America/Mexico_City   # zona de programacion_cron
  procesos: {}                        # opcional: respaldo si una columna de programación está en NULL
YAML
sudo chmod 640 /opt/etl/config/motor.yaml
```

Prueba la conexión y los metadatos antes de seguir (no escribe nada):

```bash
sudo -u airflow env ETL_MOTOR_CONFIG=/opt/etl/config/motor.yaml \
     /opt/airflow/venv/bin/python -m etl_motor validar --proceso PRC_INGESTION_VENTAS
```

## 17.10 Paso 7. Configuración de Airflow

Toda la configuración va en un archivo de variables de entorno que leen los cuatro servicios. Genera primero las llaves
(deben ser **las mismas** para todos los componentes):

```bash
FERNET=$(/opt/airflow/venv/bin/python -c "from cryptography.fernet import Fernet; print(Fernet.generate_key().decode())")
SECRETO=$(openssl rand -hex 32)
JWT=$(openssl rand -hex 32)
sudo tee /etc/airflow/airflow.env > /dev/null <<EOF
AIRFLOW_HOME=/opt/airflow
PATH=/opt/airflow/venv/bin:/usr/local/bin:/usr/bin:/bin
ETL_MOTOR_CONFIG=/opt/etl/config/motor.yaml
PYTHONUNBUFFERED=1

AIRFLOW__DATABASE__SQL_ALCHEMY_CONN=postgresql+psycopg2://airflow:Airflow_Meta_2026@localhost:5432/airflow_meta
AIRFLOW__CORE__EXECUTOR=LocalExecutor
AIRFLOW__CORE__DAGS_FOLDER=/opt/airflow/dags
AIRFLOW__CORE__LOAD_EXAMPLES=False
AIRFLOW__CORE__DEFAULT_TIMEZONE=America/Mexico_City
AIRFLOW__CORE__DAGS_ARE_PAUSED_AT_CREATION=False
AIRFLOW__CORE__PARALLELISM=16
AIRFLOW__CORE__MAX_ACTIVE_TASKS_PER_DAG=8
AIRFLOW__CORE__FERNET_KEY=${FERNET}
AIRFLOW__CORE__AUTH_MANAGER=airflow.providers.fab.auth_manager.fab_auth_manager.FabAuthManager
AIRFLOW__CORE__EXECUTION_API_SERVER_URL=http://localhost:8080/execution/
AIRFLOW__API__HOST=0.0.0.0
AIRFLOW__API__PORT=8080
AIRFLOW__API__SECRET_KEY=${SECRETO}
AIRFLOW__API_AUTH__JWT_SECRET=${JWT}
AIRFLOW__DAG_PROCESSOR__REFRESH_INTERVAL=60
AIRFLOW__DAG_PROCESSOR__MIN_FILE_PROCESS_INTERVAL=60
AIRFLOW__SCHEDULER__ENABLE_HEALTH_CHECK=True
EOF
sudo chown root:airflow /etc/airflow/airflow.env && sudo chmod 640 /etc/airflow/airflow.env
```

| Variable | Por qué |
|---|---|
| `EXECUTOR=LocalExecutor` | Las tareas corren en este servidor, en paralelo. Con más carga se pasa a CeleryExecutor (17.18) |
| `DAGS_ARE_PAUSED_AT_CREATION=False` | Un proceso nuevo en `etl_proceso` empieza a correr en su horario sin activarlo a mano. Pon `True` si prefieres revisarlo antes |
| `PARALLELISM` / `MAX_ACTIVE_TASKS_PER_DAG` | Cargas simultáneas en total y por proceso. Súbelo según CPU y lo que aguanten los orígenes |
| `FERNET_KEY`, `SECRET_KEY`, `JWT_SECRET` | Iguales en todos los servicios; si cambian, las tareas no pueden reportar su estado |
| `MIN_FILE_PROCESS_INTERVAL=60` | Cada cuánto se relee la fábrica, es decir, cuánto tarda un proceso nuevo de la tabla en aparecer |
| `AUTH_MANAGER=...FabAuthManager` | Usuarios y contraseñas para la interfaz. Es de Airflow; no afecta a la app de administración |

Crea la base de Airflow y el usuario administrador:

```bash
sudo -u airflow bash -c 'set -a; . /etc/airflow/airflow.env; set +a; airflow db migrate'
sudo -u airflow bash -c 'set -a; . /etc/airflow/airflow.env; set +a; airflow users create --role Admin \
     --username admin --password "Admin_2026" --firstname Admin --lastname ETL --email admin@example.com'
```

## 17.11 Paso 8. Publicar la fábrica de DAGs

```bash
sudo -u airflow cp /opt/etl/etl-motor/orquestacion/airflow/etl_control_dags.py /opt/airflow/dags/
sudo -u airflow bash -c 'set -a; . /etc/airflow/airflow.env; set +a; airflow dags list-import-errors --local; airflow dags list --local'
```

Debe aparecer un DAG `etl_<clave_proceso>` por cada proceso activo con configuraciones activas, por ejemplo
`etl_prc_ingestion_ventas`, y `No data found` en errores de importación. `--local` parsea la carpeta en ese momento;
sin `--local` la lista sale de la base de Airflow y queda vacía hasta que arranque el `dag-processor` (paso 10).

Cómo se traduce cada metadato:

| En la tabla / YAML | En Airflow |
|---|---|
| `etl_proceso` activo con configuraciones activas | Un DAG `etl_<clave_proceso>` (etiquetas `etl-motor`, `control`) |
| `etl_configuracion` activa | Una tarea con el nombre de `clave_entidad` |
| `orden_ejecucion` | Las tareas del mismo orden corren en paralelo; cada orden espera al anterior |
| `etl_proceso.programacion_cron` | `schedule` del DAG |
| `etl_proceso.depende_de` (sin cron) | El DAG corre cuando los procesos de los que depende terminan OK (Assets) |
| `etl_proceso.reintentos`, `espera_reintento_min`, `timeout_min` | `retries`, `retry_delay` con backoff exponencial y `execution_timeout` de cada tarea |
| Cron inválido en `programacion_cron` | Ese DAG no se genera (los demás sí); el log del dag-processor y `validar` dicen por qué |
| Error no reintentable (tipo de dato, estructura, permisos...) | La tarea falla sin reintentar y el log muestra la causa y el SQL sugerido |
| Proceso sin cron ni dependencia | DAG sin horario: solo corre al dispararlo a mano |

Además, cada DAG tiene `iniciar` (abre `etl_ejecucion`) y `finalizar` (la cierra en OK o ERROR y encola la notificación).

## 17.12 Paso 9. Foto de metadatos y cupos por conexión

Con muchos procesos, la fábrica no debe consultar la BD de control en cada parseo (lo pide la guía de Airflow). Un timer
de systemd genera cada minuto una **foto JSON** de `etl_proceso` y `etl_configuracion`, y los **cupos por conexión**: cada
carga ocupa un lugar del pool `etl_cx_<clave_conexion>` de su conexión de origen, para no saturar un mismo servidor.

El tamaño de cada cupo es la propiedad `max_paralelo` de la conexión (una fila más en `etl_conexion_propiedad`); sin ella,
`motor.max_paralelo_por_conexion` del YAML (4 por omisión):

```sql
INSERT INTO control.etl_conexion_propiedad (id_conexion, nombre_propiedad, valor_propiedad)
SELECT id_conexion, 'max_paralelo', '6' FROM control.etl_conexion WHERE clave_conexion = 'CX_SQL_ERP';
```

```bash
echo 'ETL_AIRFLOW_FOTO=/opt/airflow/etl_foto.json' | sudo tee -a /etc/airflow/airflow.env > /dev/null
sudo tee /etc/systemd/system/etl-exportar.service > /dev/null <<'UNIDAD'
[Unit]
Description=etl-motor: foto de metadatos y pools para Airflow
After=network-online.target

[Service]
Type=oneshot
User=airflow
Group=airflow
EnvironmentFile=/etc/airflow/airflow.env
WorkingDirectory=/opt/airflow
ExecStart=/opt/airflow/venv/bin/python -m etl_motor exportar-airflow --pools /opt/airflow/etl_pools.json
ExecStart=/opt/airflow/venv/bin/airflow pools import /opt/airflow/etl_pools.json
ExecStart=/opt/airflow/venv/bin/python -m etl_motor exportar-airflow --foto /opt/airflow/etl_foto.json
UNIDAD
sudo tee /etc/systemd/system/etl-exportar.timer > /dev/null <<'UNIDAD'
[Unit]
Description=etl-motor: actualizar la foto para Airflow cada minuto

[Timer]
OnBootSec=30
OnUnitActiveSec=60
AccuracySec=5

[Install]
WantedBy=timers.target
UNIDAD
sudo systemctl daemon-reload
sudo systemctl start etl-exportar.service
sudo systemctl enable --now etl-exportar.timer
sudo -u airflow bash -c 'set -a; . /etc/airflow/airflow.env; set +a; airflow pools list'
```

Los pools se crean primero y la foto después, así ningún DAG nuevo apunta a un pool que todavía no existe. Si la foto
falta, la fábrica vuelve a consultar la BD directamente (sin cupos por conexión). Si deja de actualizarse más de 15
minutos, el log del dag-processor lo advierte.

## 17.13 Paso 10. Servicios systemd

```bash
for SVC in api-server scheduler dag-processor triggerer; do
sudo tee /etc/systemd/system/airflow-${SVC}.service > /dev/null <<EOF
[Unit]
Description=Apache Airflow ${SVC}
After=network-online.target postgresql.service
Wants=network-online.target

[Service]
User=airflow
Group=airflow
EnvironmentFile=/etc/airflow/airflow.env
WorkingDirectory=/opt/airflow
ExecStart=/opt/airflow/venv/bin/airflow ${SVC}
Restart=on-failure
RestartSec=10
KillMode=mixed
TimeoutStopSec=120

[Install]
WantedBy=multi-user.target
EOF
done
sudo systemctl daemon-reload
sudo systemctl enable --now airflow-api-server airflow-scheduler airflow-dag-processor airflow-triggerer
systemctl --no-pager status 'airflow-*' | grep -E 'airflow-|Active:'
```

Abre `http://<servidor>:8080` e inicia sesión con el usuario del paso 7. Si hay firewall:
`sudo ufw allow 8080/tcp` (Ubuntu) o `sudo firewall-cmd --permanent --add-port=8080/tcp && sudo firewall-cmd --reload` (RHEL). Para revisar que todo está sano: `curl http://localhost:8080/api/v2/monitor/health`.

**Importante:** si antes usabas el orquestador ligero (`python -m etl_motor orquestador`), apágalo. Si los dos están
activos, cada proceso se lanzaría dos veces (el segundo se omite por el bloqueo, pero queda ruido en los logs).

## 17.14 Paso 11. Verificar de punta a punta

```bash
sudo -u airflow bash -c 'set -a; . /etc/airflow/airflow.env; set +a; airflow dags trigger etl_prc_ingestion_ventas'
sudo -u airflow bash -c 'set -a; . /etc/airflow/airflow.env; set +a; airflow dags list-runs etl_prc_ingestion_ventas'
```

En la interfaz, el DAG pasa por `iniciar` → tareas por orden → `finalizar`. En la BD de control:

```sql
SELECT id_ejecucion, estado, fecha_inicio, fecha_fin, usuario_ejecucion, observaciones
FROM control.etl_ejecucion ORDER BY id_ejecucion DESC LIMIT 5;

SELECT d.id_ejecucion, c.clave_entidad, d.estado, d.registros_leidos, d.registros_insertados, d.mensaje
FROM control.etl_ejecucion_detalle d JOIN control.etl_configuracion c USING (id_configuracion)
ORDER BY d.id_ejecucion_detalle DESC LIMIT 10;
```

La ejecución aparece con `usuario_ejecucion = airflow` y observaciones `Airflow`, y se ve igual en el Monitoreo de la app.

## 17.15 Alta de un ETL nuevo (operación diaria)

1. Da de alta el proceso en `etl_proceso` con su `programacion_cron` (o `depende_de`) y sus configuraciones en `etl_configuracion`, desde la app o con SQL.
2. Valida sin escribir: `python -m etl_motor validar --proceso <CLAVE>` (cron, dependencias, conexiones, consulta, destino, campos faltantes y SQL sugerido).
3. En un máximo de `MIN_FILE_PROCESS_INTERVAL` (60 s) aparece el DAG `etl_<clave>` y, como no se crea pausado, corre en su horario. Para probarlo antes: `airflow dags trigger etl_<clave>`.

No hay que editar archivos ni reiniciar servicios: cambiar `programacion_cron` en la tabla cambia el horario en el siguiente parseo.

Desactivar un proceso o una configuración en la tabla lo quita de Airflow en el siguiente parseo; su historial queda.

## 17.16 Operación

| Tarea | Comando |
|---|---|
| Ver logs de un servicio | `journalctl -u airflow-scheduler -f` |
| Logs de cada tarea | Interfaz web, o `/opt/airflow/logs/dag_id=.../` |
| Logs del motor | `/opt/etl/logs/etl-motor.log` (JSON por línea) |
| Reiniciar todo | `sudo systemctl restart 'airflow-*'` |
| Actualizar el motor | `git -C /opt/etl/repo pull`, repetir la instalación del paso 5, copiar de nuevo `etl_control_dags.py` y `sudo systemctl restart airflow-scheduler airflow-dag-processor` |
| Reanudar una ejecución fallida sin Airflow | `python -m etl_motor ejecutar --proceso <CLAVE> --reanudar <id_ejecucion>` |
| Respaldar el estado de Airflow | `pg_dump airflow_meta` (la BD de control se respalda aparte, como hoy) |
| Depurar historial viejo de Airflow | `airflow db clean --clean-before-timestamp "$(date -d '-90 days' +%F)" --yes` |

## 17.17 Problemas frecuentes

| Síntoma | Causa y solución |
|---|---|
| No aparece ningún DAG `etl_*` | `airflow dags list-import-errors --local`. Casi siempre es `ETL_MOTOR_CONFIG` mal puesto o sin red a la BD de control. La fábrica registra el error en el log del dag-processor sin tumbar los demás DAGs |
| Las tareas quedan en `queued` o fallan con 401/403 | `JWT_SECRET` o `SECRET_KEY` distintos entre servicios, o `EXECUTION_API_SERVER_URL` no apunta al api-server |
| `ModuleNotFoundError: etl_motor` | El motor se instaló en otro Python. Repite el paso 5 con `/opt/airflow/venv/bin/pip` |
| La tarea falla sin reintentar | Es un error no transitorio (tipo de dato, estructura, permisos). El log y `etl_error.detalle_error` traen la causa, la columna, la fila y el SQL sugerido |
| La tarea reintenta y sigue fallando | Falla de red o servidor caído. Revisa la conexión indicada en el mensaje (host y puerto) |
| Un proceso nuevo no corre solo | `programacion_cron` y `depende_de` están en NULL, el cron no es válido (`validar` lo dice) o quedó en pausa en la interfaz |
| `PRC_EN_EJECUCION` / tarea omitida | Ya hay otra corrida del mismo proceso (también desde el orquestador ligero o la CLI) |

## 17.18 Crecer

- **Más cargas en paralelo en un servidor:** subir `PARALLELISM` y `MAX_ACTIVE_TASKS_PER_DAG`, y la RAM.
- **Varios servidores:** CeleryExecutor (`pip install "apache-airflow[celery,postgres]==3.4.0"` con las mismas constraints, un Redis y `airflow celery worker` como servicio en cada nodo). Todos los workers necesitan el motor, `motor.yaml` y red a orígenes y destinos.
- **Cientos de procesos:** ya cubierto por la foto del paso 9: el parseo no consulta la BD de control.
- **Un origen lento o delicado:** bájale `max_paralelo` a esa conexión; las demás no se frenan.
