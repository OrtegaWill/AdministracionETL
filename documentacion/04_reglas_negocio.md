# 04. Reglas de negocio y motor de validaciones

> Estado: **implementado en Fase 4**. Cada regla indica su **origen**: `BD` (constraint real), `DOC` (documentación), `PROMPT` (pedido en el prompt maestro) o `PROPUESTA` (recomendación que **requiere validación de Will** antes de ser definitiva). Las reglas `PROPUESTA` se implementan como **advertencias**, nunca como errores, hasta que se confirmen.

## 4.1 Modelo de una regla

| Atributo | Descripción |
|---|---|
| Id | `CNX-001`, `CFG-010`, ... |
| Categoría | Estructural, Integridad, Negocio, Dependencias, Seguridad, Consistencia operativa |
| Descripción | Qué verifica |
| Condición | Cuándo aplica (si no aplica, el resultado es **No aplica**) |
| Severidad | Error (bloquea guardar), Advertencia, Pendiente (falta un dato que el usuario aún va a capturar), Correcto, No aplica |
| Mensaje | Qué falta, en qué tabla, por qué |
| Acción correctiva | Botón "Solucionar" con la acción concreta (crear, seleccionar, replicar, editar) |
| Omitible | Si el usuario puede marcarla como "No aplica" en esa ocasión (queda en el log) |

Las reglas son clases C# que implementan `IRegla<TContexto>`, registradas por inyección de dependencias. Agregar una regla = agregar una clase; ningún módulo cambia. Las únicas reglas parametrizables por archivo son las de propiedades por tipo de conexión (decisión de Will: JSON).

## 4.2 Conexiones

| Id | Regla | Severidad | Origen |
|---|---|---|---|
| CNX-001 | La conexión existe | Error | BD |
| CNX-002 | La conexión está activa cuando la usa una configuración activa | Error | PROMPT §10.B |
| CNX-003 | `clave_conexion` única | Error | BD |
| CNX-004 | Campos obligatorios y longitudes (`clave_conexion` 50, `nombre` 150, `tipo_conexion` 30) | Error | BD |
| CNX-005 | `tipo_conexion` está en la lista conocida del JSON | Advertencia | PROPUESTA |
| CNX-006 | Desactivar una conexión usada por configuraciones activas: mostrar impacto y pedir confirmación | Advertencia | PROMPT §18-7 |
| CNX-007 | Formato sugerido de clave (`CX_...`) | Advertencia | PROPUESTA (la doc solo muestra ejemplos) |

## 4.3 Propiedades de conexión

| Id | Regla | Severidad | Origen |
|---|---|---|---|
| PROP-001 | La conexión tiene al menos una propiedad | Advertencia (Error si el tipo tiene requeridas) | PROMPT §10.D |
| PROP-002 | Están todas las propiedades **requeridas por su tipo** (JSON, con alias) | Error | PROMPT + JSON |
| PROP-003 | Propiedad requerida con valor vacío o nulo | Error | PROMPT |
| PROP-004 | Propiedad duplicada (mismo `nombre_propiedad`, sin distinguir mayúsculas) en la conexión | Advertencia | PROMPT (la BD lo permite) |
| PROP-005 | Propiedad con valor vacío no requerida | Advertencia | PROMPT |
| PROP-006 | Propiedad no reconocida para el tipo (posible error de escritura) | Advertencia | PROPUESTA |
| PROP-007 | Valor con formato inválido según el JSON (p. ej. `port` numérico) | Advertencia | PROPUESTA |

### Archivo `config/reglas-tipo-conexion.json` (propuesta inicial)

Solo POSTGRESQL tiene respaldo en la documentación (host, port, database). El resto es una **propuesta** que se ajustará con lo que realmente usa el framework (P-1). La pantalla Ajustes ofrece **"Proponer reglas desde los datos"**, que cuenta qué propiedades tienen las conexiones existentes de cada tipo.

```json
{
  "version": 1,
  "tipos": {
    "POSTGRESQL": {
      "origen": "DOC",
      "requeridas": [
        { "nombre": "host" },
        { "nombre": "port", "formato": "entero" },
        { "nombre": "database", "alias": ["db_name", "dbname"] }
      ],
      "opcionales": ["user", "password", "sslmode", "schema"]
    },
    "ORACLE":    { "origen": "PROPUESTA", "requeridas": [{ "nombre": "host" }, { "nombre": "port", "formato": "entero" }, { "nombre": "service_name", "alias": ["sid"] }], "opcionales": ["user", "password"] },
    "SQLSERVER": { "origen": "PROPUESTA", "requeridas": [{ "nombre": "host" }, { "nombre": "port", "formato": "entero" }, { "nombre": "database", "alias": ["db_name"] }], "opcionales": ["user", "password", "instance"] },
    "MYSQL":     { "origen": "PROPUESTA", "requeridas": [{ "nombre": "host" }, { "nombre": "port", "formato": "entero" }, { "nombre": "database", "alias": ["db_name"] }], "opcionales": ["user", "password"] },
    "S3":        { "origen": "PROPUESTA", "requeridas": [{ "nombre": "bucket" }, { "nombre": "region" }], "opcionales": ["access_key", "secret_key", "endpoint", "prefix"] }
  },
  "sensibles": ["password", "secret_key", "access_key", "token"]
}
```

`sensibles` **no** enmascara nada (decisión de Will). Solo sirve para que, al replicar, esas propiedades vengan **desmarcadas** por defecto y el usuario decida explícitamente copiarlas (prompt §9). Ver D3.

## 4.4 Procesos y correos

| Id | Regla | Severidad | Origen |
|---|---|---|---|
| PRC-001 | El proceso existe | Error | BD |
| PRC-002 | El proceso está activo (para configuraciones activas) | Advertencia | PROMPT §10.A (un proceso inactivo puede tener configuraciones preparadas) |
| PRC-003 | `clave_proceso` única | Error | BD |
| PRC-004 | Desactivar un proceso con configuraciones activas: mostrar impacto | Advertencia | PROMPT §18-15 |
| COR-001 | Si `enviar_correo` o `enviar_correo_diario` = true, existe al menos un destinatario **activo** | Advertencia (D8) | PROMPT §10.E |
| COR-002 | Si se requiere correo, existe al menos un destinatario activo de tipo `TO` | Advertencia | PROPUESTA |
| COR-003 | Formato de correo válido | Error al crear/editar; Advertencia sobre datos existentes | PROMPT |
| COR-004 | Duplicado `(id_proceso, lower(correo), tipo)` | Error | BD (`ux_etl_proceso_correo`) |
| COR-005 | Mismo correo en dos tipos del mismo proceso (TO y CC) | Advertencia | PROPUESTA |
| COR-006 | Proceso sin correos y sin banderas de envío | No aplica | PROMPT |

## 4.5 Configuración

| Id | Regla | Severidad | Origen |
|---|---|---|---|
| CFG-001 | `(id_proceso, clave_entidad)` único | Error | BD |
| CFG-002 | Obligatorios: proceso, clave, orden, conexiones, `objeto_destino`, `tipo_carga`, `tipo_tarea` | Error | BD |
| CFG-003 | `tipo_carga` ∈ FULL, DELTA, APPEND, COMPLETA, INCREMENTAL | Error | BD |
| CFG-004 | `tipo_tarea` ∈ EXTRACCION, SQL_TRANSFORM | Error | BD |
| CFG-005 | Hay origen: `objeto_origen` o `query_origen` informado | Advertencia | PROPUESTA (la BD permite ambos nulos) |
| CFG-010 | `tipo_carga` DELTA o INCREMENTAL sin `expresion_delta` | Advertencia | PROPUESTA basada en DOC (§2 expresion_delta) |
| CFG-011 | `query_origen` usa `:LAST_DELTA` pero `tipo_carga` no es DELTA/INCREMENTAL | Advertencia | PROPUESTA basada en el ejemplo DOC |
| CFG-012 | `pre_truncate` = true: mostrar consideración (se borra el destino antes de cargar) | Informativo | PROMPT §11 paso 5 |
| CFG-013 | `orden_ejecucion` repetido dentro del proceso | Advertencia | PROPUESTA (la BD lo permite; puede ser intencional para paralelo) |
| CFG-014 | `batch_size` > 0 cuando se informa | Advertencia | PROPUESTA |
| CFG-015 | Mismo destino (`conexion_destino + esquema + objeto`) usado por otra configuración activa | Advertencia | PROPUESTA |

## 4.6 Procedimientos

| Id | Regla | Severidad | Origen |
|---|---|---|---|
| SP-001 | `ejecuta_procedure` = true y no hay procedimientos activos | Error | PROMPT §10.F |
| SP-002 | `ejecuta_procedure` = false y hay procedimientos activos | Advertencia | PROPUESTA |
| SP-003 | Orden único por configuración | Error | BD (`ux_etl_config_procedure_orden`) |
| SP-004 | Conexión del procedimiento activa | Error | PROMPT |
| SP-005 | `parametros_ejecucion` es JSON válido (objeto) | Error | BD (jsonb) + PROMPT |
| SP-006 | Si `objeto_ejecucion` = `control.sp_sync_tabla`, los parámetros tienen `p_tabla_landing`, `p_tabla_staging`, `p_pk` con formato `esquema.tabla` | Advertencia | DOC (firma del SP) |
| SP-007 | Huecos en el orden (1, 3) | Advertencia | PROPUESTA |

## 4.7 Tablas operativas

| Id | Regla | Origen |
|---|---|---|
| OPS-001 | `etl_ejecucion`, `etl_ejecucion_detalle`, `etl_error`, `etl_notificacion`, `etl_bloqueo_log`: solo lectura en la app (sin endpoints de escritura) | PROMPT §8 |
| OPS-002 | `etl_checkpoint`: edición de `valor_delta` solo con confirmación doble, mostrando valor anterior y consecuencias, y registro en log | PROMPT §13 (D5) |
| OPS-003 | No se borra físicamente una configuración o proceso con historial (L1, L3, L5); solo se desactiva | PROMPT §17 |

## 4.8 Eliminación controlada

| Tabla | Desactivar | Borrado físico |
|---|---|---|
| etl_conexion | Sí (`activo`) | Solo sin propiedades ni usos; si tiene propiedades, se ofrece borrar conexión + propiedades en una transacción con confirmación |
| etl_conexion_propiedad | No tiene `activo` | Sí, con confirmación (si es requerida por su tipo, advertir) |
| etl_proceso | Sí | Solo sin configuraciones, correos ni ejecuciones |
| etl_proceso_correo | Sí | Sí, con confirmación |
| etl_configuracion | Sí | Solo sin historial (L3, L5); avisar cascada a procedimientos (R6) |
| etl_configuracion_procedure | Sí | Sí, con confirmación |
| Operativas | — | Nunca |

## Implementación (Fase 4)

- Cada regla es una clase que implementa `IRegla<TContexto>` en `src/backend/EtlControl.Application/Diagnostico/` (`ReglasConexion.cs`, `ReglasProceso.cs`, `ReglasConfiguracion.cs`). Se registran solas por DI: **agregar una regla = agregar una clase**.
- Se evalúan sobre una `Instantanea` en memoria de las 6 tablas de configuración más el JSON de reglas por tipo de conexión. El motor de replicación agrega a una copia de la instantánea las filas propuestas (ids negativos) para diagnosticar un plan antes de guardarlo.
- `MotorDiagnostico.Configuracion` reúne las dependencias funcionales: proceso (PRC-001/002, COR-*), conexión de origen y de destino (CNX-001/002/005, PROP-*) y las reglas propias de la configuración (CFG-*, SP-*).
- CNX-002 depende del contexto: una conexión inactiva usada por una configuración es **error**; vista sola (catálogo, réplica creada inactiva por D9) es **advertencia**.
