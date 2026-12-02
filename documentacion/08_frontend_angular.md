# 08. Frontend Angular

> Estado: **Fase 2 terminada (prototipo)**. El prototipo navegable está en `src/frontend` (Angular 22 + Angular Material) y usa datos en memoria equivalentes a `database/dev/init/03_datos_ejemplo.sql`. Ninguna pantalla guarda en PostgreSQL todavía; eso llega en la Fase 3.

## Cómo ejecutar el prototipo

```bash
cd src/frontend
npm install
npm start          # http://localhost:4200
npm test -- --watch=false
```

## Qué es prototipo y qué se conserva

| Pieza | Fase 3 en adelante |
|---|---|
| `core/layout` (sidebar, barra, operador D1), `shared/` (tabla, estado, hallazgos, confirmación, encabezado), todas las pantallas | Se conservan |
| `core/data/demo-data.ts`, `demo-store.service.ts` | Se sustituyen por servicios HTTP contra la API |
| Lógica de diagnóstico y políticas de replicación en `demo-store.service.ts` y `replicacion.ts` | Se mueven al backend (C#). Angular solo mostrará los hallazgos (regla de no duplicar lógica) |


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
