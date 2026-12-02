# 02. Arquitectura de la solución

> Estado: **propuesta de Fase 1**, pendiente de visto bueno.

## 2.1 Interpretación del sistema

ETL Control Manager es una herramienta de **administración y gobierno de metadatos** del framework ETL existente. Lee y escribe únicamente en el esquema `control` de PostgreSQL. **No ejecuta pipelines, procedimientos ni consultas arbitrarias**; el motor ETL sigue siendo el único que escribe en las tablas operativas.

Su valor está en tres capacidades:

1. **Entender dependencias**: sabe qué necesita una configuración para funcionar (proceso, conexiones, propiedades, correos, procedimientos) y qué otros registros dependen de cada uno.
2. **Replicar con criterio**: no copia filas; arma un *plan* de nuevos registros con IDs nuevos, relaciones reasignadas y validaciones, que el usuario revisa antes de guardar en una sola transacción.
3. **Guiar la creación**: un asistente que reutiliza lo que ya existe y pide solo lo que falta.

La distinción clave que pidió Will: **replicar un registro** produce una fila nueva válida para la BD; **crear una configuración funcional** exige además que el diagnóstico de dependencias (03 y 04) quede sin errores. La app siempre ejecuta el diagnóstico sobre el resultado de una replicación.

## 2.2 Restricciones acordadas con Will (prevalecen sobre el prompt maestro)

| Tema | Prompt maestro | Decisión vigente |
|---|---|---|
| Autenticación, roles, permisos | Requeridos | **Fuera de alcance** por ahora. No hay login. |
| Objetos nuevos en BD | Permitidos con propuesta | **Prohibido**. Cero tablas, vistas, funciones, columnas o índices nuevos. |
| Credenciales | Proteger, cifrar, enmascarar | **Texto plano**, sin enmascarar ni cifrar, en UI, API y archivo de configuración. |
| Motor de BD | PostgreSQL | **Solo PostgreSQL** (18.4 en producción). |
| Catálogo de reglas por tipo de conexión | Configurable | **Archivo JSON** editable desde la app. |
| Auditoría de operaciones | Registrar quién y cuándo | **Log en archivo** del servidor. |
| BD de pruebas | Real o simulada identificada | **PostgreSQL 18 local** con DDL + datos `DEMO_`. |

Módulos que se descartan por estas reglas: Usuarios, Roles, Permisos y Auditoría en BD (menú "Administración" del prompt §15). Se sustituyen por **Configuración** (conexión a BD y reglas JSON) y **Bitácora** (lectura del log de archivo).

## 2.3 Stack

| Capa | Tecnología | Nota |
|---|---|---|
| Frontend | Angular 22 (última estable hoy), TypeScript, Angular Material, Reactive Forms, RxJS, standalone components + signals | Diagramas con una librería de grafos (propuesta: `@xyflow` vía Angular wrapper o `cytoscape.js`) |
| Backend | ASP.NET Core Web API sobre **.NET 10 LTS** | .NET 8 terminó su soporte el 10-nov-2026; ver decisión D11 |
| Acceso a datos | EF Core + Npgsql para CRUD; SQL parametrizado (Npgsql) para consultas de diagnóstico y dashboard | Sin migraciones EF: el modelo se mapea al esquema existente |
| Validación | FluentValidation para DTOs + motor de reglas propio para dependencias | |
| Logging | Serilog: log técnico y **log de auditoría** separado (JSON por línea, rotación diaria) | |
| Pruebas | xUnit + Testcontainers (PostgreSQL 18) para integración; Jasmine/Karma o Jest en Angular; Playwright E2E | Las pruebas de integración usan una BD desechable, nunca la real |

## 2.4 Vista de componentes

```mermaid
flowchart LR
  subgraph Navegador
    UI[Angular SPA]
  end
  subgraph Servidor[ASP.NET Core]
    API[Api: controladores, middleware de errores]
    APP[Application: casos de uso, motores]
    DOM[Domain: entidades, reglas, resultados]
    INF[Infrastructure: EF Core, SQL, archivos JSON, Serilog]
  end
  PG[(PostgreSQL 18\nesquema control)]
  CFG[[config/conexion.json\nconfig/reglas-tipo-conexion.json]]
  LOG[[logs/auditoria-AAAAMMDD.log]]
  UI -- HTTP/JSON --> API --> APP --> DOM
  APP --> INF
  INF --> PG
  INF --> CFG
  INF --> LOG
```

### Proyectos .NET

```
src/backend/
  EtlControl.Api/            Controladores, DTOs de entrada/salida, middleware, Program.cs
  EtlControl.Application/    Casos de uso: Catalogos, Configuraciones, Replicacion, Dependencias,
                             Diagnostico, Asistente, Comparador, Monitoreo, Dashboard, Configuracion
  EtlControl.Domain/         Entidades del esquema, enums (TipoCarga, TipoTarea, TipoCorreo...),
                             IRegla, Hallazgo, Severidad, PlanDeCambios
  EtlControl.Infrastructure/ EtlControlDbContext (EF Core), consultas SQL, ReglasTipoConexionStore (JSON),
                             ConexionBdStore (JSON), AuditoriaLogger (Serilog)
tests/
  EtlControl.Domain.Tests/
  EtlControl.Integration.Tests/   (Testcontainers + DDL + datos DEMO)
```

### Frontend (por módulos funcionales, carga diferida)

```
src/frontend/src/app/
  core/          layout (sidebar), interceptores HTTP, toasts, manejo de errores, operador actual
  shared/        tabla paginada, selector con búsqueda, panel lateral de detalle, badges de estado,
                 visor de diagnóstico, comparador de valores, editor JSON
  features/
    dashboard/
    catalogos/       conexiones, propiedades, procesos, correos
    configuracion/   configuraciones, procedimientos
    replicacion/
    diagnostico/
    asistente/
    flujos/          diagrama del proceso + mapa de dependencias
    comparador/
    monitoreo/       ejecuciones, detalles, errores, checkpoints, notificaciones, bloqueos
    ajustes/         conexión a BD, reglas por tipo de conexión, bitácora
```

## 2.5 Decisiones de arquitectura relevantes

1. **Mapeo sin migraciones.** EF Core mapea las 12 tablas con nombres exactos (`control.etl_*`, snake_case). No se ejecuta `EnsureCreated` ni migraciones. Al arrancar, un *health check* compara el modelo con `information_schema` y avisa si falta una columna o trigger.
2. **IDs siempre generados por la BD.** Inserciones sin PK; el ID vuelve por `RETURNING`. Nunca se usan nombres de secuencia (I-2).
3. **Concurrencia optimista con `xmin`.** PostgreSQL expone la columna de sistema `xmin` en toda fila; Npgsql la usa como token de concurrencia **sin crear columnas**. Si dos administradores editan el mismo registro, el segundo recibe un conflicto 409 con los valores actuales. Probado en la BD local: `xmin` cambia en cada UPDATE.
4. **Conflictos de inserción.** Las validaciones previas no sustituyen a la BD: se capturan `23505` (unique), `23503` (FK) y `23514` (check) de `PostgresException` y se traducen a mensajes por constraint (`uq_configuracion_entidad`, `ux_etl_proceso_correo`, etc.). Cubre el caso de dos administradores registrando la misma clave al mismo tiempo.
5. **Transacciones.** Cada plan de cambios (replicación, asistente, corrección desde diagnóstico) se aplica en una transacción `READ COMMITTED`; cualquier error provoca rollback completo. Antes de confirmar se vuelve a correr el diagnóstico **dentro** de la transacción.
6. **Un único motor de reglas** (04) usado por CRUD, replicación, asistente y diagnóstico. Angular no duplica reglas de negocio: valida forma (requeridos, longitudes, formatos) y pide al backend el diagnóstico.
7. **Plan de cambios como contrato.** Replicación y asistente producen un `PlanDeCambios` (lista ordenada de operaciones con referencias temporales tipo `$conexion1`) que se previsualiza, se edita y luego se ejecuta. El mismo plan se escribe en el log de auditoría.
8. **Configuración en archivos.** `config/conexion.json` (cadena de conexión, texto plano) y `config/reglas-tipo-conexion.json`. Ambos se editan desde la pantalla **Ajustes**; el cambio de conexión se prueba antes de guardarse y se aplica sin reiniciar.
9. **Separación administración / ejecución.** No hay endpoints que ejecuten SQL libre, procedimientos ni pipelines.

## 2.6 Mejoras adicionales propuestas

| Mejora | Por qué | Requiere BD |
|---|---|---|
| Motor de dependencias visual (Mejoras.md) | Ver qué usa cada conexión/proceso antes de cambiarlo | No |
| Comparador de configuraciones (Mejoras.md) | Diferencias entre dos procesos/configuraciones, incluidas propiedades y procedimientos | No |
| Análisis de impacto antes de desactivar o borrar | Lista exacta de configuraciones afectadas | No |
| Health check del esquema al conectar | Detecta BD distinta a la esperada (p. ej. triggers ausentes, I-1) | No (solo lectura de catálogo) |
| Inferencia de reglas de propiedades desde datos existentes | Propone el JSON inicial con lo que ya usan las conexiones reales | No |
| Exportar plan de cambios como script SQL de solo lectura | Para revisión por DBA o para replicar en otro ambiente manualmente | No |
| Bitácora consultable en la app | Sustituye la auditoría en BD | No |
| Comparación entre ambientes (dos BD) | Útil para promover configuraciones | No, pero requiere 2ª conexión; propuesto para después (D7) |
