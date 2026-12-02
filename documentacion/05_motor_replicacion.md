# 05. Motor de replicación

> Estado: **implementado en Fase 4** (`Application/Replicacion`, endpoints en 07). Un solo motor genérico basado en reglas por columna; sin código distinto por tabla.

## 5.1 Principio

Replicar ≠ copiar. El motor produce un **plan de cambios** con filas nuevas, IDs nuevos y relaciones reasignadas. Ese plan se compara contra el original, el usuario lo edita, se diagnostica (04) y solo entonces se aplica en una transacción. Una réplica solo se presenta como "configuración funcional" si el diagnóstico queda sin errores.

## 5.2 Política por columna

Cada columna de cada tabla de configuración tiene una política declarada en `Domain/Replicacion/PoliticasReplicacion.cs`:

| Política | Significado | Ejemplos |
|---|---|---|
| `NuevoId` | No se copia; la BD genera el ID | todas las PK |
| `Conservar` | Se copia tal cual, editable | `tipo_conexion`, `esquema_origen`, `tipo_carga`, `batch_size` |
| `DebeCambiar` | Se precarga pero **debe** cambiar (si no, CFG/CNX/PRC duplicado) | `clave_conexion`, `clave_proceso`, `clave_entidad` (si el proceso destino es el mismo) |
| `Sugerir` | Se propone un valor derivado | `clave_* → <original>_COPIA`, `nombre → "<nombre> (copia)"` |
| `Relacion` | FK que se conserva o **reasigna** a un registro nuevo del mismo plan | `id_proceso`, `id_conexion_origen`, `id_conexion` |
| `Auditoria` | No se copia; la BD la llena (default/trigger) | `fecha_alta`, `usuario_alta`, `fecha_modificacion`, `usuario_modificacion`, `fecha_creacion` |
| `Vaciar` | Se deja vacío | `fecha_actualizacion` de `etl_proceso` |
| `Sensible` | Se muestra en claro pero **viene desmarcada**; el usuario decide copiarla | propiedades en `sensibles` del JSON (D3) |
| `Revisar` | Se copia pero se marca para revisión | `query_origen`, `expresion_delta`, `parametros_ejecucion` (pueden contener nombres de tablas del original) |

`activo` se conserva por defecto; la decisión D9 propone crear las réplicas **inactivas**.

## 5.3 Alcances de replicación

| Registro | Alcances |
|---|---|
| Conexión | Solo conexión · Conexión + propiedades (todas o seleccionadas individualmente) |
| Proceso | Solo proceso · + destinatarios · + configuraciones · Completo (destinatarios + configuraciones + procedimientos) |
| Configuración | Solo configuración · + procedimientos; hacia el **mismo** proceso o hacia **otro** proceso |

En la replicación de un proceso completo, las conexiones **no se replican** por defecto: las configuraciones nuevas reutilizan las mismas conexiones. El usuario puede reasignar origen/destino a otra conexión existente o a una conexión nueva incluida en el mismo plan.

## 5.4 Flujo

```mermaid
sequenceDiagram
  participant U as Usuario
  participant UI as Angular
  participant R as MotorReplicacion
  participant D as MotorDiagnostico
  participant DB as PostgreSQL
  U->>UI: Elegir registro y alcance
  UI->>R: POST /replicacion/plan
  R->>DB: Leer original + dependientes
  R-->>UI: PlanDeCambios (original vs propuesto, política, validación por campo)
  U->>UI: Editar valores, marcar/desmarcar hijos y propiedades
  UI->>R: POST /replicacion/validar (plan editado)
  R->>D: Diagnóstico sobre el plan
  D-->>UI: Hallazgos
  U->>UI: Confirmar
  UI->>R: POST /replicacion/ejecutar
  R->>DB: BEGIN; inserts en orden topológico con RETURNING; re-diagnóstico; COMMIT
  R-->>UI: IDs generados + registros reutilizados
  R->>R: Log de auditoría (plan + resultado)
```

## 5.5 Plan de cambios (contrato)

```json
{
  "operaciones": [
    { "ref": "$cx1", "tabla": "etl_conexion", "accion": "INSERTAR", "origenId": 2,
      "valores": { "clave_conexion": "CX_PG_DWH_QA", "nombre": "DWH QA", "tipo_conexion": "POSTGRESQL", "activo": false } },
    { "ref": "$pr1", "tabla": "etl_conexion_propiedad", "accion": "INSERTAR", "origenId": 7,
      "valores": { "id_conexion": "$cx1", "nombre_propiedad": "host", "valor_propiedad": "10.0.9.9" } }
  ],
  "reutilizados": [ { "tabla": "etl_proceso", "id": 1 } ]
}
```

Las referencias `$xxx` se resuelven al insertar con el ID devuelto por `RETURNING`. La comparación muestra por campo: **valor original · valor propuesto · acción (copiar / cambiar / vaciar / generar / reasignar) · validación**.

## 5.6 Garantías

- Nunca se envía una PK en un INSERT; nunca se hace UPDATE sobre el original.
- Validación previa de UNIQUE (`clave_conexion`, `clave_proceso`, `(id_proceso, clave_entidad)`, `ux_etl_proceso_correo`, `ux_etl_config_procedure_orden`) **y** captura de `23505` al guardar por si otro administrador ganó la carrera; en ese caso rollback y el plan vuelve a la pantalla con el campo marcado.
- Todo el plan en una transacción; error en cualquier paso → rollback, sin huérfanos.
- Log de auditoría con: operador (D1), IP, fecha, plan, IDs generados o error.

## 5.7 Extensibilidad

Agregar una tabla o regla de replicación = declarar sus políticas de columna y sus relaciones en el grafo (03 §3.6). El motor, la pantalla de comparación y el ejecutor transaccional no cambian.
