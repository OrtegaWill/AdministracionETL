# 03. Modelo de dependencias

> Estado: **implementado en Fase 4**. Distingue tres niveles: **FK física** (la garantiza PostgreSQL), **dependencia lógica** (documentada o evidente, sin FK) y **dependencia funcional** (necesaria para que el flujo funcione, la evalúa la app).

## 3.1 Diagrama entidad-relación (FK físicas en línea continua, lógicas en punteada)

```mermaid
erDiagram
  etl_conexion ||--o{ etl_conexion_propiedad : "fk_conexion_propiedad"
  etl_proceso ||--o{ etl_proceso_correo : "fk_etl_proceso_correo"
  etl_proceso ||--o{ etl_configuracion : "fk_configuracion_proceso"
  etl_conexion ||--o{ etl_configuracion : "fk_configuracion_conexion_origen"
  etl_conexion ||--o{ etl_configuracion : "fk_configuracion_conexion_destino"
  etl_configuracion ||--o{ etl_configuracion_procedure : "FK ON DELETE CASCADE"
  etl_conexion ||--o{ etl_configuracion_procedure : "id_conexion_fkey"
  etl_ejecucion ||--o{ etl_checkpoint : "fk_checkpoint_ejecucion"
  etl_ejecucion ||--o{ etl_notificacion : "fk_etl_notificacion_ejecucion"
  etl_proceso ||..o{ etl_ejecucion : "logica: id_proceso"
  etl_ejecucion ||..o{ etl_ejecucion_detalle : "logica: id_ejecucion"
  etl_configuracion ||..o{ etl_ejecucion_detalle : "logica: id_configuracion"
  etl_ejecucion_detalle ||..o{ etl_error : "logica: id_ejecucion_detalle"
  etl_configuracion ||..o{ etl_checkpoint : "logica: id_configuracion"
  etl_ejecucion ||..o{ etl_bloqueo_log : "logica: id_corrida (uuid vs varchar)"
```

## 3.2 Catálogo de relaciones

| ID | Hijo.columna | Padre | Tipo | Al borrar padre | Validación de la app |
|---|---|---|---|---|---|
| R1 | etl_conexion_propiedad.id_conexion | etl_conexion | FK | Bloquea (NO ACTION) | Ofrecer desactivar la conexión en vez de borrar |
| R2 | etl_proceso_correo.id_proceso | etl_proceso | FK | Bloquea | Idem |
| R3 | etl_configuracion.id_proceso | etl_proceso | FK | Bloquea | Idem |
| R4 | etl_configuracion.id_conexion_origen | etl_conexion | FK | Bloquea | Idem |
| R5 | etl_configuracion.id_conexion_destino | etl_conexion | FK | Bloquea | Idem |
| R6 | etl_configuracion_procedure.id_configuracion | etl_configuracion | FK **CASCADE** | **Borra en cascada** | Advertir y listar procedimientos que se borrarán |
| R7 | etl_configuracion_procedure.id_conexion | etl_conexion | FK | Bloquea | |
| R8 | etl_checkpoint.id_ejecucion | etl_ejecucion | FK | Bloquea | Solo lectura |
| R9 | etl_notificacion.id_ejecucion | etl_ejecucion | FK | Bloquea | Solo lectura |
| L1 | etl_ejecucion.id_proceso | etl_proceso | Lógica | Nada en BD | Bloquear borrado físico de procesos con ejecuciones (historial quedaría huérfano) |
| L2 | etl_ejecucion_detalle.id_ejecucion | etl_ejecucion | Lógica | — | Diagnóstico de huérfanos (solo informativo) |
| L3 | etl_ejecucion_detalle.id_configuracion | etl_configuracion | Lógica | — | Bloquear borrado físico de configuraciones con historial |
| L4 | etl_error.id_ejecucion_detalle | etl_ejecucion_detalle | Lógica | — | Informativo |
| L5 | etl_checkpoint.id_configuracion | etl_configuracion | Lógica | — | Bloquear borrado físico de configuraciones con checkpoint |
| L6 | etl_bloqueo_log.id_corrida | etl_ejecucion.id_corrida | Lógica, tipos distintos | — | Unir con `id_corrida::text` |

## 3.3 Dependencias funcionales de una configuración

Una fila de `etl_configuracion` es **funcional** si se cumple todo esto (los IDs de regla remiten a 04):

```mermaid
flowchart TD
  CFG[etl_configuracion] --> PRC[Proceso existe y activo<br/>PRC-001..003]
  PRC --> COR{enviar_correo o<br/>enviar_correo_diario}
  COR -- sí --> CORR[Al menos un TO activo y correos válidos<br/>COR-001..004]
  COR -- no --> NA1[No aplica]
  CFG --> ORI[Conexión origen activa<br/>CNX-001..002]
  ORI --> PORI[Propiedades requeridas por tipo,<br/>sin vacíos ni duplicados<br/>PROP-001..004]
  CFG --> DES[Conexión destino activa] --> PDES[Propiedades requeridas]
  CFG --> CAR[Coherencia de tipo_carga / tipo_tarea<br/>CFG-010..015]
  CFG --> SP{ejecuta_procedure}
  SP -- true --> PROC[≥1 procedimiento activo, conexión activa,<br/>orden sin huecos, JSON válido<br/>SP-001..005]
  SP -- false --> NA2[No aplica / advertir si hay procedimientos activos]
```

## 3.4 Dependencias inversas (análisis de impacto)

Para el "motor de dependencias visual" y antes de desactivar o borrar:

| Registro | Quién depende de él |
|---|---|
| Conexión | Configuraciones donde es origen, configuraciones donde es destino, procedimientos que la usan; y, por tanto, los procesos de esas configuraciones |
| Proceso | Correos, configuraciones, ejecuciones (lógica) |
| Configuración | Procedimientos (cascada), detalles de ejecución, checkpoints (lógicas) |

Consulta base (ejemplo, conexión):

```sql
SELECT 'ORIGEN' AS rol, c.id_configuracion, c.clave_entidad, p.clave_proceso
FROM control.etl_configuracion c JOIN control.etl_proceso p USING (id_proceso)
WHERE c.id_conexion_origen = @id
UNION ALL
SELECT 'DESTINO', c.id_configuracion, c.clave_entidad, p.clave_proceso
FROM control.etl_configuracion c JOIN control.etl_proceso p USING (id_proceso)
WHERE c.id_conexion_destino = @id
UNION ALL
SELECT 'PROCEDIMIENTO', c.id_configuracion, c.clave_entidad, p.clave_proceso
FROM control.etl_configuracion_procedure s
JOIN control.etl_configuracion c USING (id_configuracion)
JOIN control.etl_proceso p USING (id_proceso)
WHERE s.id_conexion = @id;
```

## 3.5 Orden topológico de inserción

Usado por el motor de replicación y el asistente:

1. `etl_conexion` → 2. `etl_conexion_propiedad`
3. `etl_proceso` → 4. `etl_proceso_correo`
5. `etl_configuracion` (requiere 1 y 3) → 6. `etl_configuracion_procedure` (requiere 1 y 5)

Las tablas operativas nunca se insertan desde la app.

## 3.6 Implementación propuesta

El grafo se define **en código** (no en BD), en `Domain/Dependencias/EsquemaControl.cs`: cada relación con tabla hija, columna, tabla padre, tipo (FK/Lógica), acción al borrar y si se replica junto con el padre. El motor de replicación, el análisis de impacto, el diagrama de flujos y el orden topológico leen esta misma definición.
