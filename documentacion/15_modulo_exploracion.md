# 15. Módulo de Exploración ETL

> Agregado el 2026-12-03 a pedido de Will. Cambia la decisión W4: PostgreSQL sigue siendo la **conexión principal** (esquema `control`), y SQL Server, Oracle y PostgreSQL se usan además como **conexiones secundarias**, solo para las consultas de `etl_configuracion`.

## Qué hace

Desde un registro de `etl_configuracion` (o desde una conexión suelta) el módulo:

1. **Ejecuta la consulta configurada** (`query_origen`) sobre la conexión origen del registro. Si la configuración no tiene consulta, propone `SELECT * FROM esquema_origen.objeto_origen` (más `WHERE expresion_delta > :LAST_DELTA` si es delta).
2. **Permite reescribirla** en un editor y **guardarla** de nuevo en `etl_configuracion.query_origen`, con control de concurrencia (`xmin`) y la versión anterior en la bitácora.
3. **Diagnostica la conexión**: si falla, muestra el error del motor clasificado (credenciales, base o servicio inexistente, host inalcanzable, puerto cerrado, timeout, certificado TLS, parámetros incompletos) y ofrece **Revisar y actualizar parámetros**, que abre el formulario de la conexión. Al guardar, vuelve a probar y, si la consulta había fallado por conexión, la ejecuta otra vez.
4. **Explora el esquema**: lista esquemas y tablas/vistas (con filas estimadas y comentarios) y muestra el **DDL** de la tabla elegida, con su lista de columnas (tipo, nulo, default, PK).

## Dónde está

- Menú **Configuración ETL → Exploración ETL** (`/#/exploracion`).
- Botón **Explorar** en la ficha de una configuración (`?configuracion=ID`) y en la ficha de una conexión (`?conexion=ID`).
- Con una configuración se puede alternar entre su conexión **Origen** (ejecutar y guardar la consulta) y **Destino** (solo explorar tablas y DDL).

## Motores y parámetros

| `tipo_conexion` | Driver | Propiedades usadas (`etl_conexion_propiedad`) |
|---|---|---|
| `POSTGRESQL` (`POSTGRES`, `PG`) | Npgsql | `host`, `port` (5432), `database`/`db_name`/`dbname`, `user`, `password`, `sslmode` |
| `SQLSERVER` (`MSSQL`) | Microsoft.Data.SqlClient 7.1 | `host`, `port`, `instance`, `database`/`db_name`, `user`, `password`, `encrypt` (por defecto opcional), `trust_server_certificate` (por defecto `true`) |
| `ORACLE` | Oracle.ManagedDataAccess.Core 23.26 | `host`, `port` (1521), `service_name` o `sid`, `user`, `password`; o `data_source`/`tns` con el descriptor completo |

Los alias de las reglas por tipo (`config/reglas-tipo-conexion.json`) también se aceptan. Los demás tipos (S3, MySQL…) se muestran como "no se puede explorar". Las credenciales se leen de la BD en texto plano (W3) y **no se devuelven a la interfaz**.

## Protecciones

- **Solo lectura** (`Exploracion:SoloLectura`, por defecto `true`):
  - la sentencia debe empezar con `SELECT`, `WITH`, `VALUES`, `TABLE`, `SHOW` o `EXPLAIN`;
  - corre dentro de una transacción `READ ONLY` (PostgreSQL y Oracle) que **siempre se revierte** (los tres motores).
- **Límites**: máximo de filas por consulta (200 por defecto, tope 5000), timeout de conexión (10 s) y de consulta (60 s). Se configuran en `appsettings.json → Exploracion`.
- **Parámetros** `:NOMBRE`: se detectan fuera de cadenas y comentarios (`::tipo` no cuenta). `:LAST_DELTA` se propone con el `valor_delta` del último checkpoint. Los números se sustituyen tal cual y el resto como literal entre comillas.
- **Bitácora**: cada prueba de conexión (`EXPLORAR_PROBAR`), ejecución (`EXPLORAR_EJECUTAR`, con el SQL, filas y tiempo) y cambio de consulta (`EDITAR_QUERY`, con antes y después) queda en el log de archivo. No se crean tablas ni objetos en ninguna BD (W2).
- Los fallos de la BD secundaria no se confunden con la BD principal: la API responde 200 con `ok: false` y el error clasificado, nunca `BD_NO_DISPONIBLE`.

## API

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/api/exploracion/configuraciones/{id}` | Contexto: consulta guardada y sugerida, conexiones origen/destino (resumen sin credenciales, faltantes, avisos), parámetros detectados |
| PUT | `/api/exploracion/configuraciones/{id}/query` | `{ queryOrigen, version }` guarda `query_origen` (409 si otro administrador la cambió) |
| POST | `/api/exploracion/conexiones/{id}/probar` | Abre la conexión y devuelve la versión del servidor o el error clasificado |
| POST | `/api/exploracion/conexiones/{id}/consulta` | `{ sql, maxFilas, parametros, idConfiguracion }` → columnas, filas, truncado, ms, SQL ejecutado |
| GET | `/api/exploracion/conexiones/{id}/esquemas` | Esquemas visibles para el usuario de la conexión |
| GET | `/api/exploracion/conexiones/{id}/tablas?esquema=` | Tablas y vistas del esquema |
| GET | `/api/exploracion/conexiones/{id}/ddl?esquema=&tabla=` | Columnas y DDL |

Forma del error: `{ codigo, etapa: CONFIGURACION|CONEXION|CONSULTA, mensaje, detalle, sugerencia, revisarParametros, faltantes, codigoMotor }`.

## Cómo se obtiene el DDL

- **PostgreSQL**: reconstruido desde `pg_catalog` (columnas, identidad, defaults, constraints con `pg_get_constraintdef`, índices con `pg_get_indexdef`, comentarios; vistas con `pg_get_viewdef`).
- **SQL Server**: reconstruido desde `sys.*` (identidad, defaults, PK/UNIQUE, CHECK, FK, índices; vistas con `OBJECT_DEFINITION`). Requiere SQL Server 2017+ (`STRING_AGG`).
- **Oracle**: `DBMS_METADATA.GET_DDL` (más índices propios y comentarios). Si el usuario no tiene privilegios para el objeto de otro esquema (ORA-31603), se reconstruye desde `ALL_TAB_COLUMNS`, `ALL_CONSTRAINTS` e `ALL_INDEXES`.

En todos los casos no incluye permisos ni triggers.

## Pruebas

- `tests/EtlControl.Integration.Tests/ExploracionTests.cs` (19 casos) usa la propia BD de pruebas como conexión secundaria PostgreSQL: contexto y `:LAST_DELTA`, consulta con parámetros y límite, bloqueo de escrituras (filtro y `READ ONLY`), errores de SQL, credenciales y puerto, parámetros incompletos, tipo no soportado, esquemas/tablas/DDL y guardado con concurrencia.
- SQL Server 2022 y Oracle Free 23 se probaron a mano en contenedores (ejecución, tablas, DDL por catálogo y por `DBMS_METADATA` y su respaldo, y la clasificación de errores de credenciales, servicio, puerto y base inexistente).
