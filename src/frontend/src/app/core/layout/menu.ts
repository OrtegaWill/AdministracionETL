export interface ItemMenu { etiqueta: string; icono: string; ruta?: string; hijos?: ItemMenu[]; }

export const MENU: ItemMenu[] = [
  { etiqueta: 'Dashboard', icono: 'space_dashboard', ruta: '/dashboard' },
  { etiqueta: 'Catálogos', icono: 'database', hijos: [
    { etiqueta: 'Conexiones', icono: 'cable', ruta: '/catalogos/conexiones' },
    { etiqueta: 'Propiedades de conexión', icono: 'tune', ruta: '/catalogos/propiedades' },
    { etiqueta: 'Procesos', icono: 'account_tree', ruta: '/catalogos/procesos' },
    { etiqueta: 'Correos de procesos', icono: 'mail', ruta: '/catalogos/correos' },
  ] },
  { etiqueta: 'Configuración ETL', icono: 'settings_input_component', hijos: [
    { etiqueta: 'Configuraciones', icono: 'view_list', ruta: '/configuracion/configuraciones' },
    { etiqueta: 'Procedimientos', icono: 'functions', ruta: '/configuracion/procedimientos' },
    { etiqueta: 'Exploración ETL', icono: 'travel_explore', ruta: '/exploracion' },
  ] },
  { etiqueta: 'Asistente ETL', icono: 'auto_fix_high', ruta: '/asistente' },
  { etiqueta: 'Replicación inteligente', icono: 'content_copy', ruta: '/replicacion' },
  { etiqueta: 'Diagnóstico', icono: 'health_and_safety', ruta: '/diagnostico' },
  { etiqueta: 'Flujos gráficos', icono: 'hub', ruta: '/flujos' },
  { etiqueta: 'Comparador', icono: 'compare', ruta: '/comparador' },
  { etiqueta: 'Monitoreo', icono: 'monitoring', ruta: '/monitoreo' },
  { etiqueta: 'Ajustes', icono: 'settings', ruta: '/ajustes' },
];
