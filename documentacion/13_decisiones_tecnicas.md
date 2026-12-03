# 13. Decisiones técnicas

## 13.1 Decisiones ya tomadas por Will (2026-12-02)

| Id | Decisión |
|---|---|
| W1 | Sin módulo de autenticación por ahora |
| W2 | No se crean tablas ni objetos en la BD; se descartan los módulos que los requieran |
| W3 | Credenciales en texto plano, sin enmascarar ni cifrar |
| W4 | PostgreSQL (producción: 18.4) es la conexión principal de metadatos. **Actualizado 2026-12-03:** SQL Server, Oracle y PostgreSQL se permiten como conexiones secundarias solo para el módulo de Exploración ETL (ver [15](15_modulo_exploracion.md)) |
| W5 | BD de desarrollo: PostgreSQL 18 local con DDL y datos de ejemplo |
| W6 | Propiedades obligatorias por tipo de conexión en un archivo JSON editable |
| W7 | Auditoría de replicaciones/creaciones en log de archivo |

## 13.2 Decisiones técnicas tomadas en Fase 1 (respaldadas por los archivos o sin impacto de negocio)

| Id | Decisión | Motivo |
|---|---|---|
| T1 | ASP.NET Core Web API en 4 proyectos (Api, Application, Domain, Infrastructure) | Prompt §5 |
| T2 | EF Core + Npgsql mapeando el esquema existente, **sin migraciones** | W2 |
| T3 | IDs siempre por `RETURNING`, nunca por nombre de secuencia | I-2 |
| T4 | Concurrencia optimista con la columna de sistema `xmin` | No requiere columnas nuevas (W2); probado en PG 18 |
| T5 | Traducción de `23505/23503/23514` por nombre de constraint | Prompt §17 |
| T6 | Un motor de reglas (`IRegla`) compartido por todos los módulos | Prompt §14 |
| T7 | Grafo de dependencias y políticas de replicación declarados en código | W2 (no hay tabla de reglas) |
| T8 | Plan de cambios con referencias temporales y ejecución transaccional | Prompt §9, §11 |
| T9 | Configuración de conexión a BD en `config/conexion.json`, editable desde Ajustes | Prompt §4, W3 |
| T10 | Serilog con archivo de auditoría separado (JSON por línea, rotación diaria) | W7 |
| T11 | Angular última estable (hoy 22.x) + Angular Material, standalone + signals | Prompt §4 |
| T12 | ~~No se implementa "probar conexión" a orígenes/destinos ETL~~. Desde 2026-12-03 el módulo de Exploración prueba conexiones PostgreSQL, SQL Server y Oracle y ejecuta consultas de solo lectura; S3 y otros tipos siguen sin conexión | W4 actualizada |
| T13 | Tablas operativas sin endpoints de escritura (salvo checkpoint, D5) | Prompt §8, §13 |
| T14 | Desarrollo por entregas verticales (backend + frontend por módulo) en vez de "todo el backend y luego todo el frontend" | Permite probar cada módulo de punta a punta y respeta el orden de Mejoras.md (dependencias y replicación antes del asistente) |

## 13.3 Decisiones confirmadas por Will (2026-12-02: "Aprobar todas")

Las recomendaciones de esta tabla quedan como comportamiento definitivo. Will reconfirmó D5 por escrito: se edita `valor_delta` del checkpoint más reciente, con doble confirmación y registro en el log; no se insertan checkpoints nuevos.

| Id | Pregunta | Recomendación |
|---|---|---|
| D1 | Sin login, ¿cómo identifico **quién** hizo cada operación en el log? | Al abrir la app se pide un nombre de operador (texto libre, se recuerda en el navegador) y se registra junto con IP y equipo |
| D2 | `tipo_conexion` es texto libre en la BD. ¿Lista cerrada o abierta? | Lista desde el JSON de reglas, permitiendo "otro" con advertencia CNX-005 |
| D3 | Al **replicar** una conexión, ¿las propiedades sensibles (password, tokens) se copian automáticamente? | Se muestran en claro pero vienen **desmarcadas**; el usuario las marca para copiarlas (prompt §9). En el log de auditoría se escriben tal cual (W3) |
| D4 | Política de borrado físico | La de 04 §4.8: desactivar por defecto; borrar solo sin dependientes y con confirmación |
| D5 | ¿Cómo lee el motor ETL el checkpoint vigente (último por fecha, último por id, uno por configuración)? ¿Se permite editarlo? | Permitir editar `valor_delta` del checkpoint más reciente con doble confirmación y registro en log. Insertar uno nuevo no es viable porque `id_ejecucion` es obligatorio y con FK |
| D6 | ¿`FULL` = `COMPLETA` y `DELTA` = `INCREMENTAL`? | Tratarlos como sinónimos solo para las ayudas visuales (CFG-010/011), sin cambiar el valor guardado |
| D7 | Comparador entre **ambientes** (dos BD) | v1 compara dentro de la misma BD. Entre ambientes queda para después (requiere un segundo perfil de conexión en Ajustes) |
| D8 | Proceso con `enviar_correo` sin destinatarios: ¿error o advertencia? | Advertencia (no bloquea guardar), como indica el prompt §10.E |
| D9 | ¿Las réplicas se crean inactivas por defecto? | Sí, inactivas, para que el motor no las tome antes de revisarlas |
| D10 | Plataforma .NET | **.NET 10 LTS**: .NET 8 terminó soporte el 10-nov-2026 |
| D11 | ¿Dónde se instalará en producción (Windows/IIS, Linux, Docker)? | No bloquea hasta la Fase 7; propongo Docker o Linux con Kestrel detrás de proxy |
