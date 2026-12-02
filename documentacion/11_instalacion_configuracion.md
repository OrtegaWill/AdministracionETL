# 11. Instalación y configuración

> Estado: **versión 1.0**. Instalación local y despliegue en un servidor interno. El uso de cada pantalla está en 12.

## Requisitos

| Pieza | Versión |
|---|---|
| .NET SDK | 10.0 (LTS) |
| Node.js | 22 o superior (para compilar Angular) |
| PostgreSQL | 18 (la BD real de Will es 18.4) |
| Docker | Solo para la BD local y las pruebas de integración |

## 1. Base de datos local de desarrollo

```bash
docker compose -f database/dev/docker-compose.yml up -d
```

- PostgreSQL 18, base `etl_control`, usuario `postgres` / contraseña `postgres`, puerto 5432.
- Carga `database/dev/init/02_ddl_control.sql` (DDL de Will con la función de auditoría antes de las tablas, ver I-1) y `03_datos_ejemplo.sql` (datos `DEMO_`, varios incompletos a propósito).

## 2. API

```bash
cd src/backend
dotnet run --project EtlControl.Api --urls http://localhost:5175
```

Al arrancar usa la sección `ConexionBd` de `appsettings.json` (por defecto la BD local). Desde ese momento manda lo que se guarde en **Ajustes → Conexión a la base de datos**:

| Archivo (junto a la API) | Contenido |
|---|---|
| `config/conexion.json` | Host, puerto, base, usuario, contraseña (texto plano, decisión de Will) y SSL. Se aplica sin reiniciar. |
| `config/reglas-tipo-conexion.json` | Propiedades requeridas/opcionales por tipo de conexión. Se crea con los valores de `documentacion/04` la primera vez. |
| `logs/auditoria-AAAAMMDD.log` | Bitácora: un JSON por línea con fecha, operador, IP, acción, tabla, detalle, datos y resultado. |

Las rutas se cambian con `Rutas:Config` y `Rutas:Logs` en `appsettings.json`. Estas carpetas no se versionan.

Salud: `GET /api/salud` abre la conexión y revisa las 12 tablas, los 4 triggers de auditoría y el permiso de escritura.

## 3. Frontend

Desarrollo (recarga en caliente, con proxy de `/api` hacia `localhost:5175`):

```bash
cd src/frontend
npm install
npm start          # http://localhost:4200
```

Para servirlo desde la API (un solo puerto, sin CORS):

```bash
cd src/frontend
npm run build:api   # compila y copia a src/backend/EtlControl.Api/wwwroot
```

y abrir `http://localhost:5175`.

## 4. Pruebas

```bash
cd src/backend && dotnet test EtlControl.slnx   # integración: levanta postgres:18 desechable con Testcontainers
cd src/frontend && npm test -- --watch=false    # unitarias del frontend
```

## 5. Despliegue en un servidor interno (D11)

Un solo proceso sirve la API y el frontend compilado.

```bash
cd src/frontend && npm ci && npm run build:api                # deja el frontend en EtlControl.Api/wwwroot
cd ../backend && dotnet publish EtlControl.Api -c Release -o /opt/etl-control
cd /opt/etl-control && ASPNETCORE_URLS=http://0.0.0.0:5175 dotnet EtlControl.Api.dll
```

- Requiere el runtime de ASP.NET Core 10 en el servidor (no el SDK).
- La primera vez, abrir **Ajustes → Conexión a la base de datos** y apuntar a la BD real. Queda en `config/conexion.json`.
- Respaldar `config/` (conexión y reglas) y `logs/` (bitácora). Son los únicos archivos que la app escribe.
- En Linux conviene correrla como servicio `systemd` con `Restart=always` y `WorkingDirectory=/opt/etl-control`. En Windows, como servicio con `sc create` o detrás de IIS con el módulo de ASP.NET Core.
- No hay login (decisión de Will): publicarla solo en la red interna o detrás de un proxy con control de acceso.

## Conexión a la base real

Pantalla **Ajustes → Conexión a la base de datos**: "Probar conexión" ejecuta el health check sin guardar; "Guardar y aplicar" solo se habilita si la prueba pasó y la API vuelve a verificar antes de escribir `config/conexion.json`.

Permisos recomendados para el rol de la app en la BD real: `USAGE` en `control`; `SELECT, INSERT, UPDATE, DELETE` en las 6 tablas de configuración; `SELECT` en las 6 operativas y `UPDATE` en `etl_checkpoint` (D5); `USAGE` en las secuencias.

La app no ejecuta DDL ni migraciones: si la BD real difiere del DDL entregado, el health check lo indica y los errores de guardado llegan traducidos (`UNIQUE_*`, `FK`, `CHECK`).
