# Base de datos local de desarrollo

Solo para desarrollo y pruebas. **No** se usa contra la base real.

| Archivo | Contenido |
|---|---|
| `init/01_rol.sql` | Crea el rol `dwdidtbdpr_owner`, dueño del esquema en el DDL original. |
| `init/02_ddl_control.sql` | Copia de `ddl_control.sql`. Único cambio: la función `fn_auditoria_modificacion()` va antes de las tablas (el original crea los triggers antes que la función y falla). |
| `init/03_datos_ejemplo.sql` | Datos ficticios con prefijo `DEMO_`, varios incompletos a propósito para probar el diagnóstico. |
| `init/04_etl_proceso_programacion.sql` | Copia de `database/migraciones/2026-12-04_etl_proceso_programacion.sql`: columnas de programación en `etl_proceso` (cron, dependencias, reintentos, timeout). |

```bash
docker compose -f database/dev/docker-compose.yml up -d
# Cadena de conexión: Host=localhost;Port=5432;Database=etl_control;Username=postgres;Password=postgres
```

Para volver a cargar desde cero: `docker compose -f database/dev/docker-compose.yml down -v` y `up -d` de nuevo.
