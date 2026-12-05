# 18. Prueba de concepto: carga genérica con dlt

Fecha: 2026-12-05 · Código: `src/etl-dlt/` · Migración: `database/migraciones/2026-12-05_etl_dlt.sql`
Versiones probadas: dlt 1.33.0, SQLAlchemy 2.1, PostgreSQL 18, SQL Server 2022, Oracle Free 23.

## 18.1 Resumen

Se construyó una sola función, `cargar(dsn_control, id_configuracion)`, que toma una fila de `control.etl_configuracion`
(conexión origen, consulta, destino, tipo de carga, `num_columnas_resta`, `pre_truncate`, `expresion_delta`,
`auto_crear_destino`) y carga con dlt de cualquier origen a cualquier destino entre PostgreSQL, SQL Server y Oracle.
Las 9 combinaciones probadas funcionan y hay 30 pruebas automáticas en verde contra contenedores reales de los tres motores.

**Recomendación: convivir, no reemplazar.** El motor actual (`src/etl-motor`, PR #6) es entre 1.4 y 2.4 veces más rápido,
usa menos de la mitad de memoria y cubre cosas que dlt no hace (SQL_TRANSFORM, procedimientos asociados, monitor de
bloqueos, diagnóstico con SQL sugerido para estructura). dlt rinde cuando el destino o el patrón de carga es algo que el
motor no tiene: data lake o nube (Parquet, BigQuery, Snowflake, DuckDB), merge/upsert y SCD2, o fuentes REST. Ver 18.7.

## 18.2 Qué hace la función

1. Lee la configuración, sus conexiones y el último checkpoint de `control.etl_checkpoint`.
2. Arma el SELECT igual que el motor: `query_origen` libre (con `:LAST_DELTA`, `:ID_EJECUCION`, `:ID_CONFIGURACION`,
   `:FECHA_EJECUCION`) u `objeto_origen`. En DELTA/INCREMENTAL sin marcador envuelve la consulta:
   `SELECT * FROM (consulta) t WHERE expresion_delta > checkpoint`.
3. Abre el cursor del origen con SQLAlchemy (psycopg, pymssql, oracledb) y lee el primer lote para fijar tipos.
4. Quita las `num_columnas_resta` últimas columnas. El delta se calcula sobre **todas** las columnas, así que la columna
   del delta puede ser una de las que se restan (probado).
5. Entrega lotes Arrow a dlt, que crea la tabla, agrega columnas nuevas y carga:
   `pre_truncate = true` → `replace`; si no → `append`.
6. Solo si todo salió bien guarda el nuevo checkpoint. Registra en `etl_ejecucion`, `etl_ejecucion_detalle`,
   `etl_error` (para que el monitoreo actual vea estas cargas) y en la tabla nueva `etl_dlt.carga`.

`tipo_tarea = SQL_TRANSFORM` se rechaza con un error claro: dlt mueve datos entre conexiones y no ejecuta SQL dentro
de la BD; eso lo sigue haciendo el motor.

## 18.3 Decisiones tomadas

| Tema | Decisión | Por qué |
|---|---|---|
| Checkpoint | Manda `control.etl_checkpoint`; no se usa `dlt.sources.incremental` | La pantalla edita el checkpoint (D5) y el delta puede estar en una columna restada; el estado de dlt viviría en otra tabla y podría contradecirlo. Se probó editar el checkpoint a mano y la siguiente carga parte de ahí. |
| Estado local de dlt | Directorio temporal por corrida, `restore_from_destination = false` | Un paquete fallido que dlt reintentara en la siguiente corrida duplicaría datos, porque el checkpoint no avanzó y se vuelve a extraer. |
| Nombres de columnas | Se **normalizan** con una convención propia (`etl_dlt.nombres`): minúsculas, se conservan acentos y ñ, cualquier otro carácter → `_`. Ej.: `"Nombre Completo"` → `nombre_completo`, `"Año"` → `año`, `montoTotal` → `montototal` | Es lo que hace el motor de BD con un identificador sin comillas, igual que el motor actual. El `snake_case` de dlt convierte `Año` en `a_o` y `montoTotal` en `monto_total`. Respetar nombres tal cual (`direct`) obliga a usar comillas en PostgreSQL. En Oracle quedan en MAYÚSCULAS. |
| Tablas destino existentes con otro caso | Se respetan y se llenan (p. ej. `ID_VENTA` creado por un DBA en SQL Server) | Requirió un parche: ver 18.5. |
| Columnas `_dlt_load_id` y `_dlt_id` | **No** se agregan por omisión (`Opciones(columnas_dlt=True)` las activa) | Las tablas destino quedan iguales a las del motor; la trazabilidad va en `etl_dlt.carga.load_id`, que enlaza con `_dlt_loads`. |
| Tablas `_dlt_loads` y `_dlt_version` | Se dejan: dlt las crea en cada esquema destino y no se pueden apagar | Son dos tablas pequeñas por esquema. `_dlt_pipeline_state` no aparece porque no se usa el estado de dlt. Antes de cada corrida se borra la fila de la configuración en `_dlt_version` (ver 18.5). |
| Columnas sin tipo | Texto (`varchar` / `nvarchar(max)` / `VARCHAR2(4000)`) | Pedido de Will. Si después llegan números, se cargan como texto. |
| Tipos | Decimales `numeric(38, escala)`; `NUMBER(p,0)` de Oracle con p ≤ 18 → `bigint`; fecha sin zona se queda sin zona | Por omisión dlt infería `numeric(7,2)` con los datos del primer lote (el siguiente valor grande fallaría) y convertía `timestamp` a `timestamptz`. |
| Replace | `truncate-and-insert` (igual que `pre_truncate`); `--staging` usa `insert-from-staging` | Ver riesgo en 18.5. |
| Bitácora | Esquema nuevo `etl_dlt` con la tabla `etl_dlt.carga` | Will autorizó crear objetos (2026-12-05). Guarda load_id, filas, columnas omitidas, delta anterior y nuevo, advertencias, SQL de origen y diagnóstico JSON. |

## 18.4 Errores descriptivos

dlt envuelve todo en `PipelineStepFailed(step=extract|normalize|load)`. `etl_dlt/errores.py` desenvuelve hasta la causa
raíz del driver y devuelve etapa, código, causa en español, qué hacer, SQL sugerido y si es reintentable. Probado:

| Caso | Etapa / código | Mensaje (resumido) |
|---|---|---|
| Columna inexistente en la consulta | `LECTURA_ORIGEN / COLUMNA_NO_EXISTE` | error de consulta al leer de PRUEBA_DLT_PG_VENTAS: column "no_existe" does not exist |
| Puerto cerrado | `CONEXION_ORIGEN / SIN_CONEXION` (reintentable) | Verifica host, puerto y servicio… |
| Destino no existe y `auto_crear_destino = false` | `ESTRUCTURA / DESTINO_NO_EXISTE` | Activa auto_crear_destino o créala a mano |
| Dato más largo que la columna (SQL Server) | `ESCRITURA_DESTINO / DESBORDE_TIPO` | SQL sugerido: `ALTER TABLE dbo.CLAVE_CORTA ALTER COLUMN CUENTA NVARCHAR(4000)` |
| Texto en una columna numérica (PostgreSQL) | `ESCRITURA_DESTINO / CONVERSION_TIPO` | column "monto" is of type numeric but expression is of type character varying |
| `num_columnas_resta` ≥ columnas | `PREPARACION / CFG_COLUMNAS_RESTA` | deja sin columnas una consulta de 2 columnas (id_venta, monto) |
| `SQL_TRANSFORM` | `PREPARACION / TAREA_NO_SOPORTADA` | Ejecuta esta configuración con el motor actual |

El diagnóstico del motor actual es más rico: compara la estructura antes de cargar, propone el DDL completo y muestra la
fila que falló. Con dlt el error llega después de escribir los archivos intermedios, sin la fila culpable.

## 18.5 Problemas de dlt encontrados (y cómo quedaron)

1. **Oracle no es destino oficial.** Con el destino genérico `sqlalchemy`: (a) exige una base en la URL y no acepta
   `service_name`; (b) guarda el texto como CLOB y después compara esas columnas en `_dlt_version`/`_dlt_loads`
   (`ORA-22848`); (c) mapea timestamp a `DATE`, que pierde microsegundos (y con ello la precisión del delta) y la zona;
   (d) solo acepta archivos parquet. Corregido con el punto de extensión oficial `register_dialect_capabilities`
   (texto → `VARCHAR2(4000)`, timestamp → `TIMESTAMP(6)`) y el DSN en `connect_args`. **Límite**: texto de más de 4000
   bytes no cabe en Oracle salvo `MAX_STRING_SIZE=EXTENDED`.
2. **SQL Server con tabla destino en MAYÚSCULAS** (creada por un DBA): dlt la busca en `INFORMATION_SCHEMA` en minúsculas,
   la intercalación CI la encuentra como `VENTAS_DESTINO` y dlt falla con `AssertionError: Table name VENTAS_DESTINO not in
   expected tables`. Corregido pidiendo `LOWER(table_name)` (parche de 10 líneas en `conexiones.py`).
3. **Esquema cacheado.** dlt guarda su esquema en `_dlt_version`; si el hash no cambió no vuelve a mirar el destino. Si
   alguien borra la tabla o una columna, la carga falla (`DELETE FROM fin.volumen: ORA-00942`). Se borra la fila de la
   configuración en `_dlt_version` antes de cada corrida y dlt compara contra el catálogo. Prueba:
   `test_tabla_borrada_por_fuera_se_recrea`.
4. **Replace no atómico por omisión.** Con `truncate-and-insert` dlt vacía la tabla antes de cargar; si la carga falla,
   **el destino queda vacío** (probado). El motor trunca e inserta en una transacción. `insert-from-staging` lo evita
   (la tabla queda intacta, probado) a cambio de un esquema `<destino>_staging`.
5. **Compresión gzip de archivos intermedios**: era 45 % del tiempo con 1 M de filas. Se apagó.
6. dlt reintenta 5 veces los errores que el driver de SQL Server marca como transitorios, aunque sean de datos
   (truncamiento): el error tarda unos 5 s en llegar.
7. Con 0 filas no se invoca dlt (no hay tipos que inferir). Diferencia con el motor: con `pre_truncate` y 0 filas el
   motor vacía el destino y la PoC lo deja como estaba (queda en las advertencias).

## 18.6 Rendimiento

1 000 000 de filas (8 columnas: bigint, varchar, numeric, timestamp, boolean, text, int, double) desde PostgreSQL.
Mismo equipo y contenedores, un proceso por corrida; "fría" incluye crear la tabla. Script: `pruebas/benchmark.py`.

| Caso | Herramienta | Fría (s) | Caliente (s) | Filas/s (caliente) | Memoria máx. |
|---|---|---:|---:|---:|---:|
| PG → PG | motor | 3.6 | 3.5 | 283 000 | 155 MB |
| PG → PG | dlt | 5.1 | 5.1 | 196 000 | 351 MB |
| PG → SQL Server | motor | 140 | 119 | 8 400 | 158 MB |
| PG → SQL Server | dlt | 238 | 199 | 5 000 | 384 MB |
| PG → Oracle | motor | 5.1 | 6.4 | 156 000 | 172 MB |
| PG → Oracle | dlt | 10.9 | 12.2 | 82 000 | 399 MB |

El motor escribe directo (COPY en PostgreSQL, INSERT multi-fila en SQL Server, `executemany` en Oracle). dlt escribe
archivos intermedios (extract → normalize → load) y en SQL Server y Oracle termina en INSERT, por eso es más lento.
Ninguno usa carga masiva nativa en SQL Server (BCP), que sería la mejora de fondo para ambos.

## 18.7 Qué gana y qué pierde

**Gana con dlt**

- Destinos que el motor no tiene, con el mismo código: DuckDB, Parquet/Delta/Iceberg en S3/Azure/GCS, BigQuery, Snowflake,
  Databricks, Synapse, ClickHouse.
- `merge` (upsert por llave), `scd2` y `insert-from-staging` (replace atómico) listos para usar.
- Contratos de esquema (`freeze`, `discard_row`, `evolve`) para bloquear columnas nuevas o cambios de tipo.
- Linaje por carga (`_dlt_loads`, `load_id`) y fuentes REST/API ya hechas.
- Mantenimiento de una comunidad grande para tipos y drivers.

**Pierde con dlt**

- Rendimiento (1.4–2.4× más lento) y memoria (≈2.3×).
- Oracle como destino necesita parches propios y tiene el límite de 4000 bytes.
- No hace SQL_TRANSFORM, procedimientos asociados (`etl_configuracion_procedure`), monitor de bloqueos ni reintentos con
  diagnóstico; eso seguiría en el motor.
- Diagnóstico menos preciso (el error llega después de los archivos intermedios).
- Más piezas a operar: tablas `_dlt_*` en cada esquema destino, archivos temporales, ODBC Driver 18 en el servidor y
  parches sobre internos de dlt que pueden romperse al actualizar (fijar versión `<2`).

## 18.8 Recomendación

Mantener el motor actual como camino principal para PostgreSQL, SQL Server y Oracle, y usar dlt solo donde aporta algo
que el motor no tiene:

1. Un destino de nube o data lake (Parquet en S3/Azure, BigQuery, Snowflake, DuckDB).
2. Configuraciones que necesiten merge/upsert por llave o historia SCD2.
3. Fuentes REST/API.

Para convivir, ahora que se pueden crear objetos, la propuesta es una columna nueva `etl_configuracion.motor_carga`
(`MOTOR` por omisión | `DLT`) y, si se usa merge, `llave_merge`. El orquestador llamaría a `etl_motor` o a `etl_dlt.cargar`
según esa columna; ambos escriben en las mismas tablas de trazabilidad y en el mismo checkpoint. No se implementó en
esta PoC: queda a decisión de Will.
