# 08. Frontend Angular

> Estado: **Fase 4**. El frontend (`src/frontend`, Angular 22 + Material) lee y escribe en PostgreSQL a través de la API: catálogos, configuraciones, procedimientos, activar/desactivar, eliminación controlada, checkpoint (D5), ajustes y bitácora. Desde la Fase 4 el diagnóstico, la replicación y el comparador los calcula el backend; Angular solo los muestra y edita el plan. Desde la Fase 5 el asistente valida y guarda en el servidor, y "Flujos gráficos" dibuja el grafo de `/api/dependencias/grafo` (por proceso o por conexión, con los procedimientos faltantes marcados); el mapa de conexiones compartidas se arma con los catálogos cargados.

## Cómo ejecutar el prototipo

```bash
cd src/frontend
npm install
npm start          # http://localhost:4200 (proxy de /api a localhost:5175)
npm test -- --watch=false
npm run build:api  # compila y copia a la carpeta wwwroot de la API
```

## Qué es prototipo y qué se conserva

| Pieza | Fase 3 en adelante |
|---|---|
| `core/layout` (sidebar, barra, operador D1), `shared/` (tabla, estado, hallazgos, confirmación, encabezado), todas las pantallas | Se conservan |
| `core/data/control-store.service.ts` (antes `demo-store`) | **Hecho en Fase 3**: carga desde la API (`core/api`), escribe vía API y recarga. Los datos DEMO quedaron en `testing/datos-demo.ts` solo para pruebas |
| Lógica de diagnóstico y políticas de replicación en `demo-store.service.ts` y `replicacion.ts` | **Hecho en Fase 4**: están en el backend (C#). `diagnosticarConexion/Proceso/Configuracion` del store solo buscan en `/api/diagnostico/global`; replicación usa `plan → validar → ejecutar` y el comparador `/api/comparador` |


## Menú (ajustado a las decisiones de Will)

1. Dashboard
2. Catálogos: Conexiones · Propiedades de conexión · Procesos · Correos de procesos
3. Configuración ETL: Configuraciones · Procedimientos
4. Asistente ETL
5. Replicación inteligente
6. Diagnóstico de dependencias
7. Flujos gráficos (diagrama por proceso + mapa de dependencias de conexiones compartidas)
8. Comparador
9. Monitoreo: Ejecuciones · Detalles · Errores · Checkpoints · Notificaciones · Bloqueos
10. Ajustes: Conexión a BD · Reglas por tipo de conexión · Bitácora

*Usuarios, Roles, Permisos y Auditoría en BD quedan fuera (sin autenticación ni tablas nuevas).*

## Lineamientos visuales

Referencia: el HTML de abastos (sidebar, tarjetas, paleta sobria con acentos). Se toma su estructura y paleta como punto de partida (tinta `#344b5e`, fondo `#edf0f3`, acentos verde `#36ae87`, ámbar `#efb861`, coral `#ef8b80`) sobre Angular Material con tema propio y modo oscuro.

Componentes compartidos clave:
- **Tabla de datos** paginada en servidor, búsqueda, filtros por columna, orden, acciones por fila (ver, editar, replicar, diagnosticar, desactivar).
- **Selector con búsqueda** para toda FK (nunca IDs a mano), mostrando clave, nombre, tipo y estado.
- **Panel lateral** de detalle con relacionados (propiedades, correos, configuraciones, procedimientos).
- **Visor de diagnóstico** con los 5 estados y botón "Solucionar".
- **Comparador** de 3 columnas (original · propuesto · acción/validación).
- **Editor JSON** con validación para `parametros_ejecucion` y reglas.
- Toasts, confirmaciones con explicación de consecuencias, badges de estado.

## Estado y comunicación

Servicios HTTP por feature, signals para estado local, interceptor para errores `problem+json` y para enviar `X-Operador`. Las reglas de negocio viven en el backend; Angular solo valida forma.
