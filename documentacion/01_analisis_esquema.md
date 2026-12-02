# 01. Análisis del esquema `control`

> Estado: **Fase 1, análisis**. Fuentes: `ddl_control.sql` y `documentacion_tecnica_esquema_control.md`.
> El DDL se cargó en un PostgreSQL 18 local para comprobar cada observación de este documento.

## 1.1 Inventario

12 tablas, 1 función de trigger, 1 procedimiento almacenado, 12 secuencias declaradas.

| Dominio | Tabla | PK | Política propuesta |
|---|---|---|---|
| Catálogo | `etl_conexion` | `id_conexion` bigserial | Configuración (CRUD + replicación) |
| Catálogo | `etl_conexion_propiedad` | `id_propiedad` bigserial | Configuración |
| Catálogo | `etl_proceso` | `id_proceso` bigserial | Configuración |
| Catálogo | `etl_proceso_correo` | `id_proceso_correo` bigserial | Configuración |
| Configuración | `etl_configuracion` | `id_configuracion` bigserial | Configuración |
| Configuración | `etl_configuracion_procedure` | `id_configuracion_procedure` bigserial | Configuración |
| Operativa | `etl_ejecucion` | `id_ejecucion` bigserial | Solo lectura |
| Operativa | `etl_ejecucion_detalle` | `id_ejecucion_detalle` bigserial | Solo lectura |
| Operativa | `etl_error` | `id_error` bigserial | Solo lectura |
| Operativa | `etl_checkpoint` | `id_checkpoint` bigserial | Lectura + edición controlada (ver decisión D5) |
| Operativa | `etl_notificacion` | `id_notificacion` bigserial | Solo lectura |
| Operativa | `etl_bloqueo_log` | `id_bloqueo` IDENTITY ALWAYS | Solo lectura |

## 1.2 Detalle por tabla

### `etl_conexion`
| Columna | Tipo | Nulo | Default | Notas |
|---|---|---|---|---|
| id_conexion | bigserial | no | secuencia | PK |
| clave_conexion | varchar(50) | no | | **UNIQUE** `etl_conexion_clave_conexion_key` |
| nombre | varchar(150) | no | | |
| tipo_conexion | varchar(30) | no | | Sin CHECK. La documentación cita `POSTGRESQL, ORACLE, MYSQL, SQLSERVER, S3, etc.` |
| activo | bool | no | true | |
| descripcion | text | sí | | |
| fecha_alta | timestamptz | sí | CURRENT_TIMESTAMP | auditoría |
| usuario_alta | varchar(100) | sí | CURRENT_USER | auditoría |
| fecha_modificacion / usuario_modificacion | timestamptz / varchar(100) | sí | | los llena el trigger |

Trigger `trg_auditoria_modificacion` BEFORE UPDATE.

### `etl_conexion_propiedad`
| Columna | Tipo | Nulo | Notas |
|---|---|---|---|
| id_propiedad | bigserial | no | PK |
| id_conexion | int8 | no | **FK** `fk_conexion_propiedad` → `etl_conexion` (sin ON DELETE, es decir NO ACTION) |
| nombre_propiedad | varchar(100) | no | Sin UNIQUE con `id_conexion`: la BD **permite propiedades duplicadas** |
| valor_propiedad | text | sí | Incluye credenciales en texto plano |
| columnas de auditoría | | | igual que `etl_conexion`, con trigger |

Índice `idx_conexion_propiedad (id_conexion)`.

### `etl_proceso`
| Columna | Tipo | Nulo | Default | Notas |
|---|---|---|---|---|
| id_proceso | bigserial | no | | PK |
| clave_proceso | varchar(50) | no | | **UNIQUE** |
| nombre | varchar(200) | no | | |
| descripcion | text | sí | | |
| activo | bool | no | true | |
| fecha_creacion | timestamp | no | CURRENT_TIMESTAMP | |
| fecha_actualizacion | timestamp | sí | | **Ningún trigger la mantiene** (ver I-6) |
| enviar_correo | bool | no | false | |
| enviar_correo_diario | bool | no | false | |
| fecha_alta, usuario_alta, fecha_modificacion, usuario_modificacion | | | | auditoría, con trigger |

### `etl_proceso_correo`
| Columna | Tipo | Nulo | Default | Notas |
|---|---|---|---|---|
| id_proceso_correo | bigserial | no | | PK |
| id_proceso | int8 | no | | **FK** `fk_etl_proceso_correo` → `etl_proceso` |
| correo | varchar(250) | no | | Sin validación de formato en BD |
| tipo | varchar(10) | no | 'TO' | **CHECK** `TO, CC, BCC` |
| activo | bool | no | true | |
| fecha_creacion | timestamp | no | now() | |

Índice **UNIQUE** `ux_etl_proceso_correo (id_proceso, lower(correo), tipo)`: el mismo correo puede estar como TO y como CC en el mismo proceso, pero no dos veces con el mismo tipo (sin distinguir mayúsculas). Sin trigger ni columnas de modificación.

### `etl_configuracion`
| Columna | Tipo | Nulo | Default | Notas |
|---|---|---|---|---|
| id_configuracion | bigserial | no | | PK |
| id_proceso | int8 | no | | **FK** → `etl_proceso` |
| clave_entidad | varchar(100) | no | | **UNIQUE** `uq_configuracion_entidad (id_proceso, clave_entidad)` |
| descripcion | text | sí | | |
| activo | bool | no | true | |
| orden_ejecucion | int4 | no | | Sin UNIQUE: dos tareas pueden tener el mismo orden |
| id_conexion_origen | int8 | no | | **FK** → `etl_conexion` |
| esquema_origen | varchar(200) | sí | | |
| objeto_origen | varchar(300) | sí | | |
| query_origen | text | sí | | El ejemplo usa el marcador `:LAST_DELTA` |
| id_conexion_destino | int8 | no | | **FK** → `etl_conexion` |
| esquema_destino | varchar(200) | sí | | |
| objeto_destino | varchar(300) | **no** | | |
| tipo_carga | varchar(20) | no | | **CHECK** `FULL, DELTA, APPEND, COMPLETA, INCREMENTAL` |
| pre_truncate | bool | no | false | |
| batch_size | int4 | sí | 50000 | |
| observaciones | text | sí | | |
| expresion_delta | varchar | sí | | |
| num_columnas_resta | int4 | sí | | **No documentada** (ver I-9) |
| ejecuta_procedure | bool | no | false | |
| tipo_tarea | varchar(30) | no | 'EXTRACCION' | **CHECK** `EXTRACCION, SQL_TRANSFORM` |
| auto_crear_destino | bool | no | false | |
| columnas de auditoría | | | | con trigger |

### `etl_configuracion_procedure`
| Columna | Tipo | Nulo | Default | Notas |
|---|---|---|---|---|
| id_configuracion_procedure | bigserial | no | | PK |
| id_configuracion | int8 | no | | **FK ON DELETE CASCADE** → `etl_configuracion` |
| orden_ejecucion | int4 | no | 1 | **UNIQUE** `ux_etl_config_procedure_orden (id_configuracion, orden_ejecucion)` |
| id_conexion | int8 | no | | **FK** → `etl_conexion` |
| objeto_ejecucion | varchar(200) | no | | p. ej. `control.sp_sync_tabla` |
| parametros_ejecucion | jsonb | sí | | La BD ya garantiza JSON válido |
| activo | bool | no | true | |
| observaciones | varchar(500) | sí | | |

Sin columnas de auditoría ni trigger.

### `etl_ejecucion`
`id_ejecucion` bigserial PK, `id_corrida` uuid NOT NULL (**sin UNIQUE**), `id_proceso` int8 NOT NULL (**sin FK**), `fecha_inicio` timestamp NOT NULL default now, `fecha_fin`, `estado` varchar(20) NOT NULL (**sin CHECK**; documentados `EN_PROCESO, OK, ERROR`), `usuario_ejecucion`, `host_ejecucion`, `observaciones`.

### `etl_ejecucion_detalle`
`id_ejecucion` y `id_configuracion` NOT NULL **sin FK**. `tipo_detalle` con **CHECK** `EXTRACCION, SINCRONIZACION, SQL_TRANSFORM`, default `EXTRACCION`. Métricas `registros_*` (default 0, salvo `registros_sin_cambios`), `filas_afectadas`, `duracion_min` float8 (**el SP guarda milisegundos**), `codigo_error`, `mensaje`. `estado` sin CHECK (el SP usa `EN_PROCESO, OK, ERROR`).

### `etl_error`
`id_ejecucion_detalle` NOT NULL **sin FK**. `fecha_error`, `origen_error` varchar(30), `codigo_error`, `mensaje_error`, `detalle_error`.

### `etl_checkpoint`
`id_configuracion` NOT NULL **sin FK**, `id_ejecucion` NOT NULL con **FK** `fk_checkpoint_ejecucion`, `valor_delta` varchar(1000), `fecha_actualizacion` timestamp. Sin UNIQUE por configuración: puede haber varios checkpoints por configuración (historial).

### `etl_notificacion`
`id_ejecucion` con **FK** → `etl_ejecucion`. **CHECK** `tipo_notificacion = 'EMAIL'`, **CHECK** `estado IN (PENDIENTE, ENVIADO, ERROR)` default `PENDIENTE`. `destinatarios` es texto libre (no referencia a `etl_proceso_correo`).

### `etl_bloqueo_log`
`id_bloqueo` **GENERATED ALWAYS AS IDENTITY**. `id_corrida` varchar(100) (en `etl_ejecucion` es `uuid`). Datos técnicos del bloqueo (pids, usuario, IP `inet`, consultas, `wait_event`). Índices por `id_corrida` y `fecha_deteccion DESC`.

## 1.3 Objetos programables

- **`fn_auditoria_modificacion()`**: trigger BEFORE UPDATE que asigna `fecha_modificacion = CURRENT_TIMESTAMP` y `usuario_modificacion = CURRENT_USER`. Está en `etl_conexion`, `etl_conexion_propiedad`, `etl_proceso` y `etl_configuracion`. Consecuencia: el usuario registrado es **el rol de PostgreSQL con el que se conecta la app**, no la persona.
- **`sp_sync_tabla(p_id_configuracion, p_id_ejecucion, p_tabla_landing, p_tabla_staging, p_pk)`**: UPSERT dinámico Landing → Staging. Inserta en `etl_ejecucion_detalle` con `tipo_detalle = 'SINCRONIZACION'` y actualiza métricas. Se invoca desde `etl_configuracion_procedure` pasando en `parametros_ejecucion` las llaves `p_tabla_landing`, `p_tabla_staging`, `p_pk`; los parámetros `p_id_configuracion` y `p_id_ejecucion` los inyecta el motor en tiempo de ejecución (inferido del ejemplo de la documentación). **La plataforma nunca lo ejecuta.**

## 1.4 Inconsistencias encontradas y qué prevalece

| # | Hallazgo | Evidencia | Qué prevalece / cómo se trata |
|---|---|---|---|
| I-1 | El script crea los triggers **antes** que la función `fn_auditoria_modificacion`; al ejecutarlo tal cual, los 4 triggers fallan. | Probado en PG 18 local. | Solo afecta la instalación desde el script. La BD local lo carga con la función primero. Hay que confirmar que en la BD real los triggers existen (la app lo verifica al conectarse). |
| I-2 | Secuencias duplicadas: el script declara `CREATE SEQUENCE ..._seq` y además las columnas `bigserial` crean las suyas (`..._seq1`). En `etl_configuracion` es al revés (`..._seq1` declarada, `_seq` creada). | `pg_get_serial_sequence` en la BD local. | La app **nunca** usa nombres de secuencia: inserta sin ID y lee el generado con `RETURNING`. |
| I-3 | `etl_bloqueo_log` usa IDENTITY ALWAYS; el resto `bigserial`. | DDL | Irrelevante para la app (no inserta en esa tabla). |
| I-4 | Relaciones documentadas sin FK física: `etl_ejecucion.id_proceso`, `etl_ejecucion_detalle.id_ejecucion`, `etl_ejecucion_detalle.id_configuracion`, `etl_error.id_ejecucion_detalle`, `etl_checkpoint.id_configuracion`. | DDL vs documentación. | Se tratan como **dependencias lógicas** (ver 03). La app las valida y las muestra, pero no asume que la BD las garantice. |
| I-5 | `etl_bloqueo_log.id_corrida` es varchar(100) y `etl_ejecucion.id_corrida` es uuid. | DDL | Relación lógica con conversión `id_corrida::text`. |
| I-6 | `etl_proceso` tiene dos juegos de fechas (`fecha_creacion`/`fecha_actualizacion` timestamp y `fecha_alta`/`fecha_modificacion` timestamptz). El trigger solo mantiene `fecha_modificacion`. | DDL | La app muestra `fecha_alta`/`fecha_modificacion` como auditoría y **no toca** `fecha_actualizacion` (no inventar su uso). Pendiente P-3. |
| I-7 | `duracion_min` se llama "minutos" pero `sp_sync_tabla` guarda **milisegundos**; la documentación lo reconoce. | SP y doc | La UI la muestra como "duración (ms)" y avisa que otros pasos del motor podrían usar otra unidad (P-4). |
| I-8 | La documentación usa `db_name` al describir propiedades y `database` en el ejemplo de inserción. | doc §2 vs Paso 1 | No hay nombre canónico. El JSON de reglas admite **alias** (`database` ≈ `db_name`). Pendiente P-1. |
| I-9 | `num_columnas_resta` no está documentada. | DDL | Se muestra y se edita sin reglas, con ayuda "sin documentar". Pendiente P-2. |
| I-10 | El ejemplo del Paso 5 busca la configuración solo por `clave_entidad`, que únicamente es única **dentro del proceso**. | doc | La app siempre resuelve por `(id_proceso, clave_entidad)`. |
| I-11 | El comentario del SP dice que `p_id_configuracion` es "identificador de la ejecución". | SP | Error de comentario; el código lo usa como configuración. No afecta. |
| I-12 | `tipo_carga` admite `FULL`/`COMPLETA` y `DELTA`/`INCREMENTAL`; no se documenta si son sinónimos. | CHECK | La app acepta los 5 valores. Las ayudas tratan `DELTA` e `INCREMENTAL` igual solo si se confirma (D6). |
| I-13 | `tipo_detalle` admite `SINCRONIZACION`, pero `tipo_tarea` no. | CHECK | Coherente: la sincronización la registra el SP, no es un tipo de tarea configurable. |
| I-14 | `etl_proceso_correo` y `etl_configuracion_procedure` no tienen columnas de auditoría ni trigger. | DDL | Los cambios en esas tablas solo quedan en el log de archivo de la app. |
| I-15 | `ON DELETE CASCADE` de `etl_configuracion` a `etl_configuracion_procedure`. | DDL | Borrar una configuración borra sus procedimientos sin aviso de la BD. La app lo advierte y lo lista antes de confirmar. |
| I-16 | Fechas mezcladas `timestamp` y `timestamptz`. | DDL | La API devuelve ambas sin convertir zona y la UI indica cuáles no tienen zona horaria. |
| I-17 | `CREATE SCHEMA ... AUTHORIZATION dwdidtbdpr_owner` fija un rol concreto. | DDL | Solo afecta la instalación local; se crea el rol vacío. |

## 1.5 Flujo de registro de un proceso ETL (según la documentación)

```mermaid
sequenceDiagram
  participant A as Administrador
  participant C as etl_conexion(+propiedad)
  participant P as etl_proceso(+correo)
  participant F as etl_configuracion
  participant S as etl_configuracion_procedure
  A->>C: 1. Conexión origen y destino (si no existen) + propiedades
  A->>P: 2. Proceso
  A->>P: 3. Destinatarios de correo
  A->>F: 4. Tarea (proceso, origen, destino, carga, delta, ejecuta_procedure)
  A->>S: 5. Procedimientos post-extracción (si ejecuta_procedure)
  Note over F,S: El motor ETL externo luego escribe en ejecucion, detalle, checkpoint, error, notificacion y bloqueo_log
```
