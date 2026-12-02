# 14. Pendientes, riesgos y plan por fases

## 14.1 Información pendiente (no bloquea iniciar)

| Id | Pendiente | Mientras tanto |
|---|---|---|
| P-1 | Nombres reales de propiedades por tipo de conexión (`database` vs `db_name`, ORACLE, SQLSERVER, S3...) | JSON inicial marcado `PROPUESTA` + botón "Proponer reglas desde los datos" cuando la app apunte a la BD real |
| P-2 | Significado de `num_columnas_resta` | Se edita sin reglas, con etiqueta "sin documentar" |
| P-3 | Uso de `etl_proceso.fecha_actualizacion` (ningún trigger la llena) | No se toca |
| P-4 | Unidad de `duracion_min` en pasos que no son `sp_sync_tabla` | Se muestra como ms con nota |
| P-5 | Confirmar que en la BD real existen los 4 triggers de auditoría (I-1) | Health check al conectar |

## 14.2 Riesgos técnicos

| Riesgo | Impacto | Mitigación |
|---|---|---|
| La BD real difiere del DDL entregado | Errores al guardar | Health check contra `information_schema` al conectar; mapeo EF solo de columnas conocidas |
| Reglas de propiedades inventadas | Falsos errores | Reglas sin respaldo como advertencias hasta confirmarse; inferencia desde datos reales |
| Sin login y credenciales en claro | Acceso indebido a configuración y contraseñas | Despliegue en red interna; documentado en 09 |
| Concurrencia entre administradores | Sobrescrituras | `xmin` + captura de `23505` |
| Cascada `etl_configuracion → procedure` | Borrado silencioso | Aviso con lista antes de borrar |
| Relaciones lógicas sin FK | Huérfanos en historial | Bloquear borrado físico de registros con historial |
| El motor ETL escribe mientras la app edita | Conflictos en checkpoint | `xmin` y edición de checkpoint solo con confirmación |
| `usuario_alta/modificacion` = rol de BD de la app | Auditoría de BD no identifica personas | Log de archivo con operador (D1) |

## 14.3 Plan de desarrollo por fases

Cada fase termina con un PR revisable y una demo sobre la BD local.

| Fase | Contenido | Entregable |
|---|---|---|
| 1. Análisis y arquitectura | Este conjunto de documentos, BD local PG 18 con DDL y datos DEMO | **Terminada** |
| 2. Diseño UX/UI | Prototipo navegable de: layout, dashboard, CRUD con panel lateral, replicación con comparador, diagnóstico, asistente, diagrama de flujo | **Terminada**: prototipo en `src/frontend` |
| 3. Fundación y administración | Solución .NET y Angular, conexión configurable (Ajustes), health check, CRUD de las 6 tablas de configuración con selectores, impacto, desactivación, concurrencia, log de auditoría, dashboard básico | **Terminada**: API .NET 10 + frontend conectado; 10 pruebas de integración con PostgreSQL 18 |
| 4. Inteligencia | Motor de reglas, diagnóstico con "Solucionar", motor de dependencias visual, motor de replicación con comparación y transacción, comparador de configuraciones | **Terminada**: reglas en C# (una clase por regla), diagnóstico, grafo, replicación transaccional y comparador vía API; 25 pruebas (7 unitarias + 18 de integración) |
| 5. Automatización | Asistente de 8 pasos sobre los motores de la fase 4 | **Terminada**: asistente validado y ejecutado en el servidor en una transacción; Flujos gráficos sobre el grafo de la API; 28 pruebas de backend y 6 de frontend |
| 6. Visualización y monitoreo | Diagramas de flujos, mapa de conexiones compartidas, monitoreo de las 6 tablas operativas, checkpoint controlado, bitácora | **Terminada**: monitoreo con filtros (proceso, estado, fechas, UUID), trazabilidad por corrida, historial por configuración |
| 7. Integración, pruebas y entrega | Matriz completa de 10, pruebas de rollback y concurrencia, instalación, manual de usuario, limitaciones conocidas | **Terminada junto con la 6**: versión 1.0, 33 pruebas de backend, manual (12) y despliegue (11) |

## 14.4 Limitaciones conocidas de la versión 1.0

- Sin autenticación ni roles (decisión de Will). El operador es un nombre libre que solo identifica en la bitácora.
- Credenciales y propiedades sensibles en texto plano, en la BD y en `config/conexion.json`.
- Las reglas de propiedades por tipo de conexión siguen como `PROPUESTA` hasta confirmarlas contra la BD real (P-1).
- `num_columnas_resta` (P-2) y la unidad de `duracion_min` (P-4) siguen sin documentar; se muestran sin interpretar.
- El monitoreo es de consulta: no relanza corridas ni cancela bloqueos. Esos datos los escribe el motor ETL.
- No se pueden crear checkpoints, solo editar el más reciente (D5).
- Las pruebas automatizadas corren contra PostgreSQL 18 desechable, nunca contra la BD real.
