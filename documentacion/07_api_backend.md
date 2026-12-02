# 07. API backend

> Estado: **propuesta de Fase 1**. Ningún endpoint está implementado todavía. Se completará con DTOs y ejemplos en la Fase 3.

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
| GET | `/api/diagnostico/configuraciones/{id}` | Diagnóstico de una configuración |
| GET | `/api/diagnostico/procesos/{id}` | Diagnóstico de todas las configuraciones del proceso |
| GET | `/api/diagnostico/global` | Resumen para dashboard y pantalla de diagnóstico |
| POST | `/api/diagnostico/plan` | Diagnóstico de un plan no guardado |
| POST | `/api/replicacion/plan` | Genera plan desde `{tabla, id, alcance, destino}` |
| POST | `/api/replicacion/ejecutar` | Ejecuta plan en transacción |
| POST | `/api/asistente/ejecutar` | Ejecuta el plan del asistente |
| GET | `/api/dependencias/grafo?tipo&id` | Nodos y aristas para el diagrama |
| GET | `/api/comparador?tabla&idA&idB` | Diferencias campo a campo + hijos |

## Monitoreo (solo lectura)

`GET /api/monitoreo/ejecuciones`, `/detalles`, `/errores`, `/checkpoints`, `/notificaciones`, `/bloqueos` con filtros por proceso, fecha, estado, `id_corrida`.
`PUT /api/monitoreo/checkpoints/{id}` — único endpoint de escritura operativa, con confirmación (D5).

## Ajustes

| Método | Ruta | Descripción |
|---|---|---|
| GET/PUT | `/api/ajustes/conexion-bd` | Cadena de conexión (texto plano) |
| POST | `/api/ajustes/conexion-bd/probar` | Prueba conexión + health check del esquema |
| GET/PUT | `/api/ajustes/reglas-tipo-conexion` | JSON de reglas |
| GET | `/api/ajustes/reglas-tipo-conexion/inferir` | Propuesta desde los datos existentes |
| GET | `/api/bitacora?desde&hasta&operador&accion` | Lectura del log de auditoría |
| GET | `/api/dashboard` | Indicadores |
