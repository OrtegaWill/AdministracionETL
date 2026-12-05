# 07. API backend

> Estado: **Fases 3 y 4 implementadas**: catálogos, configuración, monitoreo, dashboard y ajustes (Fase 3) y la sección "Inteligencia" (Fase 4: diagnóstico, dependencias, replicación y comparador). Con la API en ejecución, el contrato completo está en `/openapi/v1.json` (entorno Development).

Base: `/api`. JSON. Errores en formato `application/problem+json` con `codigo` (p. ej. `UNIQUE_CLAVE_CONEXION`, `CONCURRENCIA`, `REGLA_CFG-001`) y lista de hallazgos cuando aplica. Encabezado opcional `X-Operador` (D1) que se escribe en el log de auditoría.

## Catálogos y configuración (CRUD)

Patrón común para `conexiones`, `conexiones/{id}/propiedades`, `procesos`, `procesos/{id}/correos`, `configuraciones`, `configuraciones/{id}/procedimientos`:

| Método | Ruta | Notas |
|---|---|---|
| GET | `/api/{recurso}?pagina&tamano&buscar&orden&filtros` | Listado paginado con búsqueda y filtros |
| GET | `/api/{recurso}/{id}` | Detalle + relacionados + `version` (xmin) |
| POST | `/api/{recurso}` | Alta; corre reglas y devuelve hallazgos |
| PUT | `/api/{recurso}/{id}` | Edición con `version` (409 si cambió) |
| PATCH | `/api/{recurso}/{id}/activo` | Activar/desactivar con análisis de impacto |
| GET | `/api/{recurso}/{id}/impacto` | Dependientes (03 §3.4) |
| DELETE | `/api/{recurso}/{id}?confirmacion=...` | Eliminación controlada (04 §4.8) |
| GET | `/api/lookups/{recurso}?buscar` | Para selectores con búsqueda |

## Inteligencia

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/api/diagnostico/global` | Hallazgos de todas las configuraciones, procesos y conexiones + conteo por estado. El frontend lo carga junto con los catálogos |
| GET | `/api/diagnostico/configuraciones/{id}` | Diagnóstico de una configuración (incluye su proceso y sus conexiones) |
| GET | `/api/diagnostico/procesos/{id}` | Diagnóstico del proceso y de cada una de sus configuraciones |
| GET | `/api/diagnostico/conexiones/{id}` | Diagnóstico de una conexión vista sola |
| GET | `/api/dependencias/esquema` | Relaciones R1–R9 y L1–L6 y orden topológico de inserción (03) |
| GET | `/api/dependencias/grafo?tipo=proceso\|conexion&id` | Nodos (con severidad y ruta) y aristas (con la relación R/L) |
| GET | `/api/replicacion/alcances` | Alcances válidos por tabla |
| POST | `/api/replicacion/plan` | Genera el plan desde `{tabla, id, alcance, idProcesoDestino?, crearInactivo}` |
| POST | `/api/replicacion/validar` | Re-valida un plan editado: campo a campo, UNIQUE y diagnóstico del plan como si estuviera guardado |
| POST | `/api/replicacion/ejecutar` | Re-valida y ejecuta en una transacción; 422 `PLAN_INVALIDO` si hay campos con error, 409 si otro administrador ganó la carrera (rollback) |
| GET | `/api/comparador?tabla=configuracion\|conexion\|proceso&idA&idB` | Diferencias campo a campo (FK como clave) + hijos emparejados por llave natural |

`POST /api/asistente/validar` y `/api/asistente/ejecutar` (Fase 5) reciben el borrador del asistente y usan el mismo motor (ver 06). No hay `/api/diagnostico/plan`: el diagnóstico de un plan no guardado lo devuelve `/api/replicacion/validar`.

## Monitoreo (solo lectura)

`GET /api/monitoreo/ejecuciones`, `/detalles`, `/errores`, `/checkpoints`, `/notificaciones`, `/bloqueos` con filtros por proceso, fecha, estado, `id_corrida`.
`PUT /api/monitoreo/checkpoints/{id}` — único endpoint de escritura operativa, con confirmación (D5).

Fase 6:

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/api/monitoreo/ejecuciones/{id}/traza` | Corrida completa: ejecución (con proceso, número de detalles y errores), detalles con la clave de la entidad (L2), errores (L4), checkpoints (R8), notificaciones (R9) y bloqueos por `id_corrida` (L6) |
| GET | `/api/monitoreo/configuraciones/{id}/historial?ultimas=20` | Corridas, correctas, con error, última corrida y estado, duración media, últimos detalles, checkpoints y número de errores de una configuración |

Los listados aceptan además `idCorrida` (UUID; si no es un UUID válido devuelve vacío). `detalles`, `errores` y `notificaciones` se filtran por `idProceso` a través de la ejecución, y `bloqueos` por `idCorrida`.

## Exploración ETL

Ejecución de consultas, diagnóstico de conexión, tablas y DDL sobre las conexiones secundarias (PostgreSQL, SQL Server, Oracle). Rutas bajo `/api/exploracion`; detalle en [15](15_modulo_exploracion.md).

## Ajustes

| Método | Ruta | Descripción |
|---|---|---|
| GET/PUT | `/api/ajustes/conexion-bd` | Cadena de conexión (texto plano) |
| POST | `/api/ajustes/conexion-bd/probar` | Prueba conexión + health check del esquema |
| GET/PUT | `/api/ajustes/reglas-tipo-conexion` | JSON de reglas |
| GET | `/api/ajustes/reglas-tipo-conexion/inferir` | Propuesta desde los datos existentes |
| GET | `/api/bitacora?desde&hasta&operador&accion` | Lectura del log de auditoría |
| GET | `/api/dashboard` | Indicadores |

## Implementado en Fase 3

| Recurso | Rutas | Notas |
|---|---|---|
| Conexiones | `GET/POST /api/conexiones`, `GET/PUT/DELETE /api/conexiones/{id}`, `PATCH …/{id}/activo`, `GET …/{id}/impacto`, `GET/POST …/{id}/propiedades` | Filtros `tipo`, `activo`. `DELETE` exige `incluirPropiedades=true` si tiene propiedades (`CONFIRMAR_PROPIEDADES`) y se bloquea con usos (`TIENE_DEPENDENCIAS`) |
| Propiedades | `GET /api/propiedades?idConexion`, `PUT/DELETE /api/propiedades/{id}` | `PROPIEDAD_DUPLICADA` si se repite el nombre en la conexión |
| Procesos | `GET/POST /api/procesos`, `GET/PUT/DELETE …/{id}`, `PATCH …/{id}/activo`, `GET …/{id}/impacto`, `GET/POST …/{id}/correos` | `DELETE` bloqueado si tiene configuraciones, destinatarios o ejecuciones (L1) |
| Correos | `GET /api/correos?idProceso`, `PUT/DELETE /api/correos/{id}` | `UNIQUE_CORREO_PROCESO` (índice `ux_etl_proceso_correo`, sin distinguir mayúsculas) |
| Configuraciones | `GET/POST /api/configuraciones`, `GET/PUT/DELETE …/{id}`, `PATCH …/{id}/activo`, `GET …/{id}/impacto`, `GET/POST …/{id}/procedimientos` | Filtros `idProceso`, `idConexion`, `tipoCarga`, `activo`. `DELETE` bloqueado con historial (L3/L4) y exige `confirmarProcedimientos=true` por la cascada (`CONFIRMAR_CASCADA`) |
| Procedimientos | `GET /api/procedimientos?idConfiguracion`, `GET/PUT/DELETE …/{id}`, `PATCH …/{id}/activo` | `parametrosEjecucion` es texto JSON (objeto). `UNIQUE_ORDEN_PROCEDIMIENTO` |
| Lookups | `GET /api/lookups/{conexiones\|procesos\|configuraciones}?buscar&idPadre&max` | Para selectores |
| Monitoreo | `GET /api/monitoreo/{ejecuciones\|detalles\|errores\|checkpoints\|notificaciones\|bloqueos}` | Filtros `idProceso`, `idEjecucion`, `idConfiguracion`, `estado`, `desde`, `hasta`; checkpoints con `soloUltimos` |
| Checkpoint (D5) | `PUT /api/monitoreo/checkpoints/{id}` `{ valorDelta, version, confirmacion }` | Solo el más reciente de la configuración; `confirmacion` = clave de la entidad; queda en la bitácora con valor anterior y nuevo |
| Dashboard | `GET /api/dashboard` | Conteos, ejecuciones de hoy y 7 días, errores, notificaciones, bloqueos |
| Ajustes | `GET/PUT /api/ajustes/conexion-bd` (`?forzar=true`), `POST …/conexion-bd/probar`, `GET/PUT /api/ajustes/reglas-tipo-conexion`, `GET …/inferir` | El `PUT` de conexión responde 422 con el health check si falla |
| Bitácora y salud | `GET /api/bitacora?desde&hasta&operador&accion&max`, `GET /api/salud` | |

Paginación: `pagina` (desde 1), `tamano` (1–1000), `buscar`, `orden`, `desc`. Respuesta `{ items, total, numeroPagina, tamano }`.

Concurrencia: cada registro editable trae `version` (columna de sistema `xmin`). Se devuelve en `PUT`/`PATCH`; si otro administrador guardó antes, la respuesta es 409 `CONCURRENCIA`.

Errores (`application/problem+json`): `codigo`, `title`, `detalles[]` y `campo` cuando aplica. 400 `VALIDACION`, 404 `NO_ENCONTRADO`, 409 (`UNIQUE_*`, `CONCURRENCIA`, `TIENE_DEPENDENCIAS`, `FK`), 422 (reglas y confirmaciones `CONFIRMAR_*`), 503 `BD_NO_DISPONIBLE`.
