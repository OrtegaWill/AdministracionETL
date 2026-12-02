# 11. Instalación y configuración

> Estado: **parcial**. Solo está lista la base de datos local de desarrollo. La instalación de backend y frontend se documentará en las fases 3, 4 y 6.

## Base de datos local de desarrollo (disponible)

Requisitos: Docker.

```bash
docker compose -f database/dev/docker-compose.yml up -d
```

- PostgreSQL 18, base `etl_control`, usuario `postgres` / contraseña `postgres`, puerto 5432.
- Carga `database/dev/init/02_ddl_control.sql` (DDL de Will con la función de auditoría antes de las tablas, ver I-1) y `03_datos_ejemplo.sql` (datos `DEMO_`, varios incompletos a propósito).
- Verificado: 12 tablas, 4 triggers, 5 conexiones, 13 propiedades, 3 procesos, 5 configuraciones, 2 ejecuciones.

## Conexión a la base real (planeado)

Pantalla **Ajustes → Conexión a BD**: host, puerto, base, usuario, contraseña (texto plano), SSL. Botón "Probar" (conecta y revisa que existan las 12 tablas y los triggers). Al guardar se escribe `config/conexion.json` en el servidor y se aplica sin reiniciar.

Permisos recomendados para el rol de la app en la BD real: `USAGE` en `control`; `SELECT, INSERT, UPDATE, DELETE` en las 6 tablas de configuración; `SELECT` en las 6 operativas y `UPDATE` solo en `etl_checkpoint` si se aprueba D5; `USAGE` en las secuencias.
