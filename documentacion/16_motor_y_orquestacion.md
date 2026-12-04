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
| `auto_crear_destino` | Si el destino no existe, lo crea (ver 16.4). Con `motor.crear_destino_si_no_existe: true` (por defecto) lo crea aunque este campo sea false; si ambos son false, error `DESTINO_NO_EXISTE` con el `CREATE TABLE` sugerido |
| Columnas | Se cargan por **nombre** (sin distinguir mayúsculas). Campos del origen que no existen en el destino: se agregan (ver 16.4) |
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
| `etl_error` | Cada fallo con `origen_error` = `ETAPA/CATEGORIA` (p. ej. `ESCRITURA_DESTINO/TIPO_DATO`), SQLSTATE o código del motor, `mensaje_error` = causa en lenguaje claro y `detalle_error` = causa + qué hacer + SQL sugerido + error original + traza (ver 16.5) |
| `etl_checkpoint` | Nuevo delta por paso OK |
| `etl_notificacion` | Fila `PENDIENTE` al terminar si el proceso tiene `enviar_correo` y correos activos (`TO:a; CC:b`) |
| `etl_bloqueo_log` | Destinos PostgreSQL: quién bloqueó la carga (pid, usuario, aplicación, consulta), detectado con `pg_blocking_pids` |

Para evitar dos corridas del mismo proceso se usa un **advisory lock de sesión** de PostgreSQL (no crea objetos y se
libera solo si el motor muere). Al tomarlo, las ejecuciones `EN_PROCESO` del mismo usuario que quedaron colgadas se cierran
como ERROR.

Además: log JSON por línea con rotación diaria en `logs/etl-motor.log` y `logs/orquestador.log`, y la salida completa de
cada corrida del orquestador en `logs/corridas/`.

**Programación (decisión de Will, 2026-12-04):** `etl_proceso` gana las columnas `programacion_cron`, `depende_de`,
`reintentos`, `espera_reintento_min` y `timeout_min` (script idempotente
`database/migraciones/2026-12-04_etl_proceso_programacion.sql`, también en `database/dev/init`). El orquestador ligero
relee la tabla cada `intervalo_recarga_bd_seg` (60 s) y la fábrica de Airflow en cada parseo, así que un proceso nuevo
con su cron queda programado sin editar archivos. Lo que quede en NULL se toma de `orquestador.procesos` del YAML. Un cron
inválido se ignora para ese proceso y `validar` lo reporta.

## 16.4 Estructura del destino

Antes de escribir, el motor compara las columnas que devuelve la consulta de origen (ya sin `num_columnas_resta`) con las
del destino:

| Situación | Qué hace |
|---|---|
| El destino no existe | Lo crea con `CREATE TABLE` (si `auto_crear_destino` o `crear_destino_si_no_existe`). SQL_TRANSFORM dentro de la misma BD usa `CREATE TABLE ... AS SELECT` |
| Existe y le faltan campos del origen | Según `motor.columnas_faltantes`: **agregar** (por defecto) ejecuta `ALTER TABLE ... ADD` y lo anota en las advertencias del detalle; **sugerir** falla la carga con categoría `ESTRUCTURA` y el `ALTER TABLE` exacto; **omitir** carga los campos comunes y deja el SQL en las advertencias |
| Tipo distinto entre origen y destino | Advertencia con el `ALTER` para alinearlo (no cambia el tipo solo) |
| Columna NOT NULL en el destino que no viene del origen | Advertencia (la carga fallará con `RESTRICCION` si no tiene default) |

Tipos: se toman de lo que declara el driver (PostgreSQL: tipo exacto como `numeric(12,2)`, `varchar(7)`, `timestamp(6)`;
Oracle: tipo, precisión, escala y tamaño; SQL Server no los declara y se deducen de los valores). PostgreSQL → PostgreSQL
copia el tipo exacto. **Si un campo no tiene tipo definido** (p. ej. `NULL AS campo` o una columna sin valores) queda como
`varchar` en PostgreSQL, `NVARCHAR(MAX)` en SQL Server y `VARCHAR2(4000)` en Oracle.

`python -m etl_motor validar --proceso X` hace la misma comparación sin escribir y lista el SQL sugerido.

## 16.5 Diagnóstico de errores

Cada error se clasifica con el código del motor (SQLSTATE de PostgreSQL, ORA-, número de SQL Server) y el momento en que
ocurrió (conectar origen, leer, estructura, limpiar destino, escribir, transformación, procedimiento):

| Categoría | Ejemplos | ¿Reintenta? | Qué informa |
|---|---|---|---|
| RED | conexión rechazada, host no resuelve, conexión cortada, ORA-12170/03113, MSSQL 20009 | Sí | Conexión y servidor (`host:puerto`), intentos hechos y el comando exacto `--reanudar <id>` |
| SERVIDOR_NO_DISPONIBLE | arrancando, sin conexiones libres | Sí | Igual que RED |
| TIMEOUT | statement/query timeout | Sí | Sugerencia de `statement_timeout_seg` |
| BLOQUEO | lock timeout, deadlock | Sí | Remite a `etl_bloqueo_log` |
| TIPO_DATO | `invalid input syntax`, texto demasiado largo, ORA-01722/12899, MSSQL 245/8152/2628 | No | **Columna, fila de la carga y valor** que falló, tipos de origen y destino, y el `ALTER` para ampliar o cambiar el tipo |
| ESTRUCTURA | columna inexistente, estructura distinta | No | Campos faltantes y `ALTER TABLE ... ADD` |
| OBJETO_NO_EXISTE | tabla o vista inexistente | No | Si es origen o destino, y el `CREATE TABLE` sugerido |
| RESTRICCION | NOT NULL, duplicado, llave foránea | No | Columna y `ALTER` para permitir nulos cuando aplica |
| PERMISOS / AUTENTICACION / SINTAXIS / CONFIGURACION | | No | Qué corregir y dónde (propiedad de conexión, `query_origen`, `GRANT` sugerido) |

Ejemplo real de las pruebas (`ejecutar` lo imprime así y queda igual en `etl_error.detalle_error`):

```text
Categoría: TIPO_DATO (no reintentable), etapa ESCRITURA_DESTINO, código 22P02
Causa: Error de tipo de datos al escribir en el destino "landing"."tb_tipo_numero": la columna codigo
       (destino integer; origen text) recibió el valor 'X-12' en la fila 3 de la carga que no cabe en ese tipo.
Qué hacer: Corrige el dato en el origen o convierte la columna en query_origen (CAST) al tipo del destino; o, si el
           destino está mal definido, cambia su tipo (SQL sugerido). No se reintenta: fallaría igual.
SQL sugerido:
  ALTER TABLE "landing"."tb_tipo_numero" ALTER COLUMN "codigo" TYPE text USING "codigo"::text;
```

El resultado JSON de cada paso (`RESULTADO {...}` y API del orquestador) trae `diagnostico` con `categoria`, `causa`,
`sugerencia`, `sql_sugerido`, `reintentable`, `etapa`, `codigo`, `columna`, `fila` y `valor`.

## 16.6 Reintentos

| Nivel | Dónde se configura | Qué repite |
|---|---|---|
| Paso | `motor.reintentos_tarea`, `espera_reintento_seg`, `factor_espera` | El mismo paso, **solo si el diagnóstico es reintentable** (red, servidor no disponible, timeout, bloqueo) |
| Proceso (orquestador ligero) | `etl_proceso.reintentos` y `espera_reintento_min` (o `orquestador.procesos.<clave>` del YAML si son NULL) | **Reanuda** la ejecución fallida (omite los pasos ya OK), solo si todos los pasos fallidos son reintentables; si no, registra la causa y no reintenta |
| Tarea (Airflow) | Los mismos valores (`etl_proceso` o YAML) pasan a `retries` / `retry_delay` | La tarea del paso fallido; un error no reintentable termina con `AirflowFailException` (sin reintentos) |

## 16.7 Uso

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

Paralelismo y crecimiento en Airflow: `python -m etl_motor exportar-airflow --foto F --pools P` escribe una foto JSON de
los metadatos (la fábrica la lee si `ETL_AIRFLOW_FOTO` apunta a ella, así no consulta la BD en cada parseo) y un pool por
conexión de origen (`etl_cx_<clave>`) con tamaño = propiedad `max_paralelo` de la conexión en `etl_conexion_propiedad`
(o `motor.max_paralelo_por_conexion`, 4). Cada tarea ocupa un lugar del pool de su origen. Instalación con timer de
systemd en `17_airflow_instalacion.md`, paso 9.

Airflow: copiar `orquestacion/airflow/etl_control_dags.py` a la carpeta de DAGs, instalar `etl-motor` en el entorno de
Airflow y definir `ETL_MOTOR_CONFIG`. Probado con Airflow 3.4 (`airflow dags test`), compatible con 2.x.

## 16.8 Pruebas

`pruebas/test_unitarias.py` (sin BD) y `pruebas/integracion/test_integracion.py` (PostgreSQL 18, SQL Server 2022 y Oracle
23 Free en Docker; `ETL_PRUEBAS_INTEGRACION=1`). Cubren: delta con `:LAST_DELTA` y checkpoint, hook `sp_sync_tabla`,
pasos en paralelo, auto-creación de destino, SQL_TRANSFORM en la misma BD, SQL Server y Oracle como origen y destino,
delta numérico en Oracle, falla y reanudación, bloqueo registrado en `etl_bloqueo_log` con reintento, exclusión de
corridas simultáneas, orquestador con dependencia y reintento solo de fallas de red, campos faltantes agregados en
PostgreSQL y Oracle (incluido SQL Server como origen), modo `sugerir` con el `ALTER` exacto, errores de tipo con
columna/fila/valor, texto demasiado largo en PostgreSQL, Oracle y SQL Server y falla de red reintentable (39 pruebas).

```bash
docker compose -f database/dev/docker-compose.yml up -d
docker compose -f src/etl-motor/pruebas/integracion/docker-compose.yml up -d
cd src/etl-motor && ETL_PRUEBAS_INTEGRACION=1 python -m pytest -q
```

## 16.9 Supuestos a confirmar

| Id | Supuesto | Si no es así |
|---|---|---|
| M1 | SQL_TRANSFORM con la misma conexión = `INSERT ... SELECT` dentro de la BD | Cambiar la regla en `_fase_carga` |
| M2 | El checkpoint se guarda solo con filas nuevas y solo si el paso completo terminó OK | — |
| M3 | `enviar_correo` encola en OK y en ERROR (`notificar_en`); `enviar_correo_diario` aún no genera resumen diario | Añadir un comando de resumen diario |
| M5 | Los marcadores se sustituyen por literales de texto (`'2026-01-01 00:00:00'`), que PostgreSQL, SQL Server y Oracle convierten al comparar | Usar parámetros enlazados si algún origen lo exige |
