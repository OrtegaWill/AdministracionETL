# 08. Frontend Angular

> Estado: **propuesta de Fase 1**. El diseño visual detallado y el prototipo navegable son la Fase 2.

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
