# 10. Plan de pruebas

> Estado: **Fase 3**. Automatizadas: 10 pruebas de integración (`tests/EtlControl.Integration.Tests`, Testcontainers `postgres:18`) que cubren los escenarios 1, 6, 8, rollback, concurrencia (`xmin`), eliminación con cascada, validación `problem+json` y checkpoint D5; y 7 pruebas del frontend sobre el diagnóstico de los casos `DEMO_`. El resto de la matriz se completa en las fases 4 a 7.

## Estrategia

| Nivel | Herramienta | BD |
|---|---|---|
| Unitarias (reglas, políticas de replicación, plan de cambios) | xUnit | Sin BD |
| Integración (API + PostgreSQL) | xUnit + Testcontainers `postgres:18` cargando `database/dev/init` | Contenedor desechable por corrida |
| Frontend | Pruebas de componentes Angular | Sin BD |
| E2E | Playwright contra app + BD local | BD local con datos `DEMO_` |

Las pruebas nunca se ejecutan contra la BD real.

## Matriz de escenarios (prompt §18)

| # | Escenario | Nivel | Resultado esperado |
|---|---|---|---|
| 1 | Crear conexión nueva | Int | 201, ID generado por la BD, log de auditoría |
| 2-3 | Replicar conexión (con varias propiedades) | Int | Nueva conexión + propiedades seleccionadas, IDs nuevos, original intacto |
| 4 | Conexión sin propiedades | Int | Guardada con advertencia PROP-001/002 |
| 5 | Propiedades obligatorias faltantes | Unit+Int | PROP-002 con lista de faltantes (respeta alias) |
| 6 | Clave duplicada | Int | 409 `UNIQUE_CLAVE_CONEXION` (validación previa y captura 23505) |
| 7 | Desactivar conexión en uso | Int | Pide confirmación con impacto; tras confirmar, desactiva |
| 8 | Eliminar conexión relacionada | Int | Bloqueado con lista de dependientes |
| 9 | Modificar propiedades | Int | Trigger llena `fecha/usuario_modificacion`; 409 si cambió `xmin` |
| 10-13 | Procesos: crear, replicar, con destinatarios, sin correos | Int | Igual que conexiones; COR-001 según banderas |
| 14 | Correos duplicados | Int | COR-004 (incluye mayúsculas) |
| 15 | Desactivar proceso con configuraciones | Int | Impacto + confirmación |
| 16 | Clave de proceso duplicada | Int | 409 |
| 17-19 | Configuración con conexiones existentes, nuevas, incompletas | Int | Plan correcto; diagnóstico con PROP-002 en el caso incompleto |
| 20 | `clave_entidad` duplicada en proceso | Int | 409 `uq_configuracion_entidad` |
| 21-22 | Replicar configuración al mismo / otro proceso | Int | Clave obligatoria distinta solo en el mismo proceso |
| 23 | Replicar procedimientos | Int | Procedimientos con nuevo `id_configuracion` |
| 24-25 | Configuración sin / con `ejecuta_procedure` sin procedimientos | Unit | No aplica / SP-001 error |
| 26 | Conexión inactiva | Unit | CNX-002 |
| 27 | Varias tareas y órdenes | Int | CFG-013 solo si hay repetidos |
| 28-31 | Asistente desde cero / reutilizando | E2E+Int | Registros creados vs reutilizados correctos |
| 32-33 | Detectar y corregir dependencias desde el asistente | E2E | "Solucionar" lleva al paso y el hallazgo desaparece |
| 34 | Cancelar | E2E | Ningún cambio en BD |
| 35 | Error durante inserción | Int | Error forzado en la 4ª operación → rollback total, conteos iguales |
| 36 | Datos incompletos | Int | 400 con hallazgos |
| 37 | Concurrencia: dos administradores misma clave | Int | Dos transacciones paralelas; una confirma, la otra 409 y rollback |
| 38-43 | Consultas operativas con filtros | Int | Datos `DEMO_` filtrados correctamente |
| 44 | Modificar información operativa | Int | No existen rutas de escritura (405/404), salvo checkpoint |
| 45 | Historial no eliminable | Int | Borrar configuración con historial → bloqueado |

## Cobertura implementada en la Fase 4

`tests/EtlControl.Integration.Tests`: `ReglasTests` (7 unitarias del motor de reglas, sin BD) e `InteligenciaTests` (8 de integración): diagnóstico global con los casos DEMO, grafo de proceso y de conexión, comparador, replicar conexión con propiedades (la sensible queda fuera, D3; réplica inactiva, D9; original intacto; bitácora), replicar proceso completo reutilizando conexiones, replicar configuración a otro proceso (escenarios 21-23), clave duplicada (422 `PLAN_INVALIDO`) y error a mitad del plan con rollback completo (escenario 35, con un trigger que solo existe en la BD de pruebas). Con las 10 de la Fase 3 suman 25.

## Cobertura implementada en la Fase 5

`AsistenteTests` (3 de integración): flujo desde cero (proceso, destinatario, conexión con propiedades usada como origen y destino, configuración y procedimiento, escenarios 28-29), reutilizar proceso y conexión agregando solo la propiedad faltante con diagnóstico previo de la conexión inactiva (30-33), y clave existente o datos incompletos sin guardar nada (34, 36). El grafo de proceso incluye el nodo del procedimiento faltante. Total backend: 28.

## Escenarios adicionales identificados

- 46: BD real sin triggers de auditoría (I-1) → health check avisa.
- 47: Cambiar la conexión a BD desde Ajustes a una BD sin esquema `control` → rechazado sin guardar.
- 48: JSON de reglas inválido → no se guarda; se conserva el anterior.
- 49: Borrar configuración con procedimientos → aviso de cascada (R6) con lista.
- 50: Replicar conexión con propiedades duplicadas (PROP-004) → la réplica permite elegir cuál copiar.
- 51: `query_origen` con `:LAST_DELTA` y tipo FULL → CFG-011.
- 52: Editar checkpoint mientras el motor lo actualiza → conflicto `xmin`.
- 53: Datos con fechas `timestamp` sin zona → se muestran sin conversión.
