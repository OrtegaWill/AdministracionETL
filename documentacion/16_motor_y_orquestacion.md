# 16. Motor de cargas (Python) y orquestación

Componente nuevo y **separado** de la app de administración: `src/etl-motor/`. La app sigue administrando y validando
metadatos; el motor los **ejecuta**. Ambos comparten solo la BD de control.

## 16.1 Piezas

| Pieza | Qué hace | Dónde |
|---|---|---|
| Motor | Ejecuta un proceso (`clave_proceso`) leyendo `etl_configuracion`: extrae, carga, corre los procedimientos y guarda checkpoint y trazabilidad | `etl_motor/motor.py` |
| Orquestador ligero | Programación cron, dependencias entre procesos, reintentos con reanudación, timeouts y API HTTP | `etl_motor/orquestador.py` |
| Fábrica de DAGs de Airflow | Alternativa: un DAG por proceso activo, generado desde la BD | `orquestacion/airflow/etl_control_dags.py` |
| Notificaciones | Envía por SMTP la cola `etl_notificacion` (opcional) | `etl_motor/notificaciones.py` |

Motores soportados como origen, destino o conexión de procedimientos: **PostgreSQL** (psycopg 3), **SQL Server** (pymssql)
y **Oracle** (python-oracledb en modo thin, sin cliente instalado). `tipo_conexion` distinto (S3, MYSQL...) se rechaza con
`CNX_TIPO_NO_SOPORTADO`.

## 16.2 Cómo interpreta el motor cada columna

| Metadato | Comportamiento |
|---|---|
| `etl_proceso.activo` | Proceso inactivo = no se ejecuta (`PRC_INACTIVO`) |
| `etl_configuracion.activo` | Solo se ejecutan configuraciones activas |
| `orden_ejecucion` | Se agrupa por orden; el mismo orden corre en paralelo (`max_paralelo`), un orden espera al anterior. Si un paso falla, los órdenes siguientes quedan `NO_EJECUTADO` (salvo `continuar_en_error`) |
| `etl_conexion_propiedad` | Mismos alias que la app: `database`/`db_name`/`dbname`, `user`/`usuario`, `password`, `service_name`/`sid`, `instance`. Propiedad duplicada: gana la última y se anota advertencia |
| `etl_conexion.activo` | Conexión inactiva = error de configuración del paso (`CNX_INACTIVA`) |
| `query_origen` | Si existe, se usa tal cual. Marcadores: `:LAST_DELTA`, `:ID_EJECUCION`, `:ID_CORRIDA`, `:ID_CONFIGURACION`, `:FECHA_EJECUCION` (se sustituyen por literales; los casts `::tipo` no se tocan) |
| `esquema_origen` + `objeto_origen` | Sin query: `SELECT * FROM esquema.objeto` |
| `tipo_carga` DELTA / INCREMENTAL | Toma el checkpoint vigente (D5: el más reciente). Sin `:LAST_DELTA` en la query, filtra `expresion_delta > checkpoint`. Sin checkpoint previo usa `delta_inicial` (YAML) |
| `tipo_carga` FULL / COMPLETA / APPEND | Sin filtro. FULL/COMPLETA sin `pre_truncate` deja advertencia (posibles duplicados) |
| `expresion_delta` | Si es una columna del resultado, el nuevo delta es su máximo leído; si es una expresión, se calcula `MAX(expresion)` sobre la misma consulta |
| `pre_truncate` | Limpia el destino **dentro de la misma transacción** que la carga (en Oracle se usa `DELETE` porque `TRUNCATE` confirma la transacción) |
| `batch_size` | Tamaño del lote de lectura y escritura (PostgreSQL destino usa `COPY`) |
| `auto_crear_destino` | Si el destino no existe, lo crea con tipos inferidos de los datos; si es false, error `DESTINO_NO_EXISTE` |
| Columnas | Se cargan por **nombre** (sin distinguir mayúsculas). Columnas del origen sin destino se omiten con advertencia |
| `tipo_tarea` SQL_TRANSFORM | a) `query_origen` es DML (INSERT/UPDATE/MERGE/CALL...): se ejecuta en el destino. b) Misma conexión origen y destino: `INSERT INTO destino (...) SELECT ...` dentro de la BD. c) Conexiones distintas: se mueve como una extracción |
| `ejecuta_procedure` + `etl_configuracion_procedure` | Tras la carga, en orden, cada procedimiento activo en su conexión con `parametros_ejecucion` como parámetros con nombre. En PostgreSQL se inyectan `p_id_ejecucion`, `p_id_configuracion` y `p_id_corrida` si la rutina los declara (así funciona `control.sp_sync_tabla`). Valores `":ID_CORRIDA"` en el JSON se sustituyen |
| `num_columnas_resta` | N = las N últimas columnas de la consulta de origen no pasan al destino (definición de Will, 2026-12-03). Vale para extracciones y SQL_TRANSFORM, también al auto-crear el destino. La columna de `expresion_delta` puede estar entre las restadas y sigue sirviendo para el checkpoint. N negativo o que deje la consulta sin columnas = error `CFG_COLUMNAS_RESTA` |

**Checkpoint:** se escribe en `etl_checkpoint` solo cuando el paso completo terminó OK (carga + procedimientos) y hubo
filas. Si un procedimiento falla, al reanudar se vuelve a cargar el mismo delta y no se pierden filas.

**`sp_sync_tabla`** captura sus propias excepciones y solo marca su detalle en ERROR. El motor revisa los detalles que el
procedimiento creó y, si alguno quedó en ERROR, lo trata como fallo del paso y lo registra en `etl_error`.

## 16.3 Trazabilidad (solo tablas existentes)

| Tabla | Qué escribe el motor |
|---|---|
| `etl_ejecucion` | Una fila por corrida: `EN_PROCESO` → `OK`/`ERROR`, `usuario_ejecucion`, `host_ejecucion`, resumen en `observaciones` |
| `etl_ejecucion_detalle` | Una fila por intento de cada paso (`EXTRACCION` / `SQL_TRANSFORM`) y por procedimiento (`SINCRONIZACION`), con métricas y `duracion_min` en **milisegundos** (igual que el SP) |
| `etl_error` | Cada fallo con `origen_error` (CARGA, PROCEDURE, CONFIGURACION), SQLSTATE o código del motor y traza |
| `etl_checkpoint` | Nuevo delta por paso OK |
| `etl_notificacion` | Fila `PENDIENTE` al terminar si el proceso tiene `enviar_correo` y correos activos (`TO:a; CC:b`) |
| `etl_bloqueo_log` | Destinos PostgreSQL: quién bloqueó la carga (pid, usuario, aplicación, consulta), detectado con `pg_blocking_pids` |

Para evitar dos corridas del mismo proceso se usa un **advisory lock de sesión** de PostgreSQL (no crea objetos y se
libera solo si el motor muere). Al tomarlo, las ejecuciones `EN_PROCESO` del mismo usuario que quedaron colgadas se cierran
como ERROR.

Además: log JSON por línea con rotación diaria en `logs/etl-motor.log` y `logs/orquestador.log`, y la salida completa de
cada corrida del orquestador en `logs/corridas/`.

## 16.4 Reintentos

| Nivel | Dónde se configura | Qué repite |
|---|---|---|
| Paso | `motor.reintentos_tarea`, `espera_reintento_seg`, `factor_espera` | El mismo paso, solo ante errores transitorios (deadlock, lock timeout, timeout, caída de conexión). Un error de SQL o de metadatos no se reintenta |
| Proceso (orquestador ligero) | `orquestador.procesos.<clave>.reintentos`, `espera_reintento_min`, `factor_espera` | **Reanuda** la ejecución fallida: crea una ejecución nueva que omite los pasos ya OK (`--reanudar <id_ejecucion>`) |
| Tarea (Airflow) | Los mismos valores del YAML pasan a `retries` / `retry_delay` | La tarea del paso fallido |

## 16.5 Uso

```bash
cd src/etl-motor
pip install -e ".[todos]"                 # o solo [sqlserver] / [oracle]
cp config/motor.ejemplo.yaml config/motor.yaml

python -m etl_motor plan --proceso PRC_INGESTION_VENTAS        # pasos en orden, checkpoint vigente
python -m etl_motor validar --proceso PRC_INGESTION_VENTAS     # sin escribir: drivers, conexiones, destinos
python -m etl_motor ejecutar --proceso PRC_INGESTION_VENTAS    # corrida completa
python -m etl_motor ejecutar --proceso PRC_INGESTION_VENTAS --entidades EXT_VENTAS_CABECERA
python -m etl_motor ejecutar --proceso PRC_INGESTION_VENTAS --reanudar 1234
python -m etl_motor probar-conexion CX_PG_DWH
python -m etl_motor orquestador                                 # servicio: cron + dependencias + reintentos + API
python -m etl_motor notificar [--simular]                       # envía la cola etl_notificacion por SMTP
```

Códigos de salida de `ejecutar`: 0 OK, 1 error en algún paso, 2 error de configuración, 3 el proceso ya está corriendo.
Sirven también para cron del sistema, Programador de tareas de Windows, Control-M, etc.

API del orquestador (sin autenticación, escucha en 127.0.0.1 por defecto):

| Método | Ruta | Uso |
|---|---|---|
| GET | `/salud` | Vivo |
| GET | `/procesos` | Programación, próxima corrida, en curso, reintento pendiente, historial reciente y última ejecución en BD |
| POST | `/procesos/{clave}/ejecutar?entidades=A,B` | Disparo manual |
| POST | `/procesos/{clave}/reanudar/{id_ejecucion}` | Reanudar una ejecución fallida |
| POST | `/recargar` | Releer el YAML (también se relee solo al cambiar el archivo) |

Airflow: copiar `orquestacion/airflow/etl_control_dags.py` a la carpeta de DAGs, instalar `etl-motor` en el entorno de
Airflow y definir `ETL_MOTOR_CONFIG`. Probado con Airflow 3.4 (`airflow dags test`), compatible con 2.x.

## 16.6 Pruebas

`pruebas/test_unitarias.py` (sin BD) y `pruebas/integracion/test_integracion.py` (PostgreSQL 18, SQL Server 2022 y Oracle
23 Free en Docker; `ETL_PRUEBAS_INTEGRACION=1`). Cubren: delta con `:LAST_DELTA` y checkpoint, hook `sp_sync_tabla`,
pasos en paralelo, auto-creación de destino, SQL_TRANSFORM en la misma BD, SQL Server y Oracle como origen y destino,
delta numérico en Oracle, falla y reanudación, bloqueo registrado en `etl_bloqueo_log` con reintento, exclusión de
corridas simultáneas y orquestador con dependencia y reintento.

```bash
docker compose -f database/dev/docker-compose.yml up -d
docker compose -f src/etl-motor/pruebas/integracion/docker-compose.yml up -d
cd src/etl-motor && ETL_PRUEBAS_INTEGRACION=1 python -m pytest -q
```

## 16.7 Supuestos a confirmar

| Id | Supuesto | Si no es así |
|---|---|---|
| M1 | SQL_TRANSFORM con la misma conexión = `INSERT ... SELECT` dentro de la BD | Cambiar la regla en `_fase_carga` |
| M2 | El checkpoint se guarda solo con filas nuevas y solo si el paso completo terminó OK | — |
| M3 | `enviar_correo` encola en OK y en ERROR (`notificar_en`); `enviar_correo_diario` aún no genera resumen diario | Añadir un comando de resumen diario |
| M5 | Los marcadores se sustituyen por literales de texto (`'2026-01-01 00:00:00'`), que PostgreSQL, SQL Server y Oracle convierten al comparar | Usar parámetros enlazados si algún origen lo exige |
