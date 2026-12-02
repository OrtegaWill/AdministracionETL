# 06. Asistente de creación de flujos ETL

> Estado: **implementado en Fase 5**. Se construyó **después** del motor de dependencias y de replicación (Mejoras.md), y los reutiliza.

## Implementación (Fase 5)

- `POST /api/asistente/validar` y `POST /api/asistente/ejecutar` reciben el borrador (`SolicitudAsistente`: proceso, correos, conexión de origen y de destino, columnas de la configuración y procedimientos). `AsistenteService` lo traduce a un **plan de cambios** con el mismo contrato de 05 y lo valida, diagnostica y ejecuta con `MotorReplicacion`: no hay un segundo motor.
- Un registro con `id` se reutiliza; sin `id` se crea. En una conexión reutilizada, `propiedades` son solo las faltantes que se le agregan. El destino puede ser `mismaQueOrigen`. La conexión de un procedimiento es `origen`, `destino` o el id de una existente.
- "Replicar existente" en los pasos 1, 3 y 4 precarga los valores en el navegador y se envía como "crear".
- El borrador se re-valida en el servidor medio segundo después de cada cambio. "Solucionar" lleva al paso del hallazgo (PRC → 1, COR → 2, CNX/PROP → 3 o 4, CFG → 5, SP → 6). Solo se confirma sin errores ni pendientes.
- El borrador se guarda en `localStorage` (`etl.asistente.borrador`), nunca en la BD; "Cancelar y descartar" lo borra.

## 6.1 Principio

El asistente arma un único **plan de cambios** (el mismo contrato de 05) a lo largo de 8 pasos. En cada paso el usuario puede **seleccionar** un registro existente, **replicar** uno o **crear** uno nuevo. Nada se escribe en la BD hasta el paso 8. El diagnóstico (04) se ejecuta en segundo plano en cada paso y el panel lateral muestra el estado del flujo en todo momento.

## 6.2 Pasos

| Paso | Qué pide | Inteligencia |
|---|---|---|
| 1. Proceso | Seleccionar / replicar / crear. Clave, nombre, descripción, activo, `enviar_correo`, `enviar_correo_diario` | Busca por clave mientras se escribe; si existe, ofrece usarlo en lugar de duplicarlo (PRC-003) |
| 2. Notificaciones | Destinatarios (correo, TO/CC/BCC, activo), varios | Se salta como "No aplica" si ninguna bandera de correo está activa. Muestra los correos existentes si el proceso ya existía. Valida COR-003/004 |
| 3. Conexión origen | Seleccionar / replicar / crear; propiedades | Muestra el estado de propiedades según su tipo y pide **solo las faltantes** (PROP-002/003). Sugiere conexiones del mismo tipo ya usadas como origen |
| 4. Conexión destino | Igual que 3 | Sugiere conexiones ya usadas como destino en el proceso. Si está completa, el paso se marca correcto sin pedir nada |
| 5. Entidad (configuración) | Todos los campos de `etl_configuracion` | Campos dinámicos: DELTA/INCREMENTAL destaca `expresion_delta`; FULL/COMPLETA muestra consideraciones de `pre_truncate`; SQL_TRANSFORM destaca `query_origen`; `ejecuta_procedure` habilita el paso 6. Propone `orden_ejecucion` = máximo del proceso + 1 |
| 6. Procedimientos | Orden, conexión, objeto, parámetros JSON, activo, observaciones | Solo si `ejecuta_procedure`. Plantilla para `control.sp_sync_tabla` que precarga `p_tabla_landing`/`p_tabla_staging` a partir del destino del paso 5 (SP-006) |
| 7. Validación integral | — | Diagnóstico completo del plan: Correcto / Advertencia / Pendiente / Error / No aplica, con botón "Solucionar" que lleva al paso correspondiente. Resumen de **registros a crear** y **registros reutilizados** |
| 8. Confirmación | Vista previa del plan y del diagrama | Transacción única (05 §5.6). Resultado con IDs generados y reutilizados. Opción "Crear otra entidad en este proceso" que reinicia en el paso 3 conservando el proceso |

## 6.3 Comportamiento dinámico

```mermaid
stateDiagram-v2
  [*] --> Proceso
  Proceso --> Notificaciones: requiere correo
  Proceso --> Origen: no requiere correo
  Notificaciones --> Origen
  Origen --> Destino
  Destino --> Entidad
  Entidad --> Procedimientos: ejecuta_procedure
  Entidad --> Validacion: sin procedimientos
  Procedimientos --> Validacion
  Validacion --> Proceso: Solucionar
  Validacion --> Origen: Solucionar
  Validacion --> Confirmacion: sin errores
  Confirmacion --> [*]
```

- Un paso cuyo registro existente ya es válido se marca como completo automáticamente.
- Cancelar descarta el plan sin tocar la BD (escenario 34). El borrador se guarda en el navegador (localStorage) para no perder trabajo al recargar; no se guarda en BD.
- Si al confirmar otro administrador registró la misma clave (escenario 37), la transacción hace rollback y el asistente vuelve al paso del campo en conflicto.

## 6.4 Lo que el asistente **no** hace

- No ejecuta el proceso, el SP ni prueba la conexión al origen/destino (la plataforma solo administra metadatos). Ver D10 sobre "probar conexión".
- No crea objetos en el origen o el destino (aunque `auto_crear_destino` exista; esa bandera la interpreta el motor ETL).
