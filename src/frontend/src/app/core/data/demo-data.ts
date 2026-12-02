// PROTOTIPO (Fase 2): datos ficticios equivalentes a database/dev/init/03_datos_ejemplo.sql.
// En la Fase 3 estos datos se sustituyen por llamadas a la API conectada a PostgreSQL.
import {
  BloqueoLog, Checkpoint, Conexion, ConexionPropiedad, Configuracion, ConfiguracionProcedure,
  Ejecucion, EjecucionDetalle, EtlError, Notificacion, Proceso, ProcesoCorreo,
} from '../models/control.models';

const hoy = new Date();
const hace = (horas: number) => new Date(hoy.getTime() - horas * 3600_000).toISOString();

export const DEMO_CONEXIONES: Conexion[] = [
  { idConexion: 1, claveConexion: 'DEMO_CX_PG_VENTAS', nombre: 'DEMO Base de Ventas OLTP', tipoConexion: 'POSTGRESQL', activo: true, descripcion: 'DEMO: origen transaccional de ventas', fechaAlta: hace(240), usuarioAlta: 'postgres' },
  { idConexion: 2, claveConexion: 'DEMO_CX_PG_DWH', nombre: 'DEMO Data Warehouse', tipoConexion: 'POSTGRESQL', activo: true, descripcion: 'DEMO: destino DWH (usa db_name en lugar de database)', fechaAlta: hace(240), usuarioAlta: 'postgres' },
  { idConexion: 3, claveConexion: 'DEMO_CX_ORA_FIN', nombre: 'DEMO Oracle Financiero', tipoConexion: 'ORACLE', activo: true, descripcion: 'DEMO CASO: conexión sin propiedades', fechaAlta: hace(200), usuarioAlta: 'postgres' },
  { idConexion: 4, claveConexion: 'DEMO_CX_SQL_RH', nombre: 'DEMO SQL Server Recursos Hum.', tipoConexion: 'SQLSERVER', activo: false, descripcion: 'DEMO CASO: conexión inactiva con propiedad vacía', fechaAlta: hace(180), usuarioAlta: 'postgres' },
  { idConexion: 5, claveConexion: 'DEMO_CX_S3_LAKE', nombre: 'DEMO Bucket S3 Data Lake', tipoConexion: 'S3', activo: true, descripcion: 'DEMO CASO: propiedad duplicada', fechaAlta: hace(120), usuarioAlta: 'postgres' },
];

export const DEMO_PROPIEDADES: ConexionPropiedad[] = [
  { idPropiedad: 1, idConexion: 1, nombrePropiedad: 'host', valorPropiedad: '10.0.1.25' },
  { idPropiedad: 2, idConexion: 1, nombrePropiedad: 'port', valorPropiedad: '5432' },
  { idPropiedad: 3, idConexion: 1, nombrePropiedad: 'database', valorPropiedad: 'db_ventas' },
  { idPropiedad: 4, idConexion: 1, nombrePropiedad: 'user', valorPropiedad: 'etl_reader' },
  { idPropiedad: 5, idConexion: 1, nombrePropiedad: 'password', valorPropiedad: 'demo_password_123' },
  { idPropiedad: 6, idConexion: 2, nombrePropiedad: 'host', valorPropiedad: '10.0.2.10' },
  { idPropiedad: 7, idConexion: 2, nombrePropiedad: 'port', valorPropiedad: '5432' },
  { idPropiedad: 8, idConexion: 2, nombrePropiedad: 'db_name', valorPropiedad: 'dwh' },
  { idPropiedad: 9, idConexion: 4, nombrePropiedad: 'host', valorPropiedad: '10.0.3.7' },
  { idPropiedad: 10, idConexion: 4, nombrePropiedad: 'port', valorPropiedad: '' },
  { idPropiedad: 11, idConexion: 5, nombrePropiedad: 'bucket', valorPropiedad: 'demo-lake' },
  { idPropiedad: 12, idConexion: 5, nombrePropiedad: 'region', valorPropiedad: 'us-east-1' },
  { idPropiedad: 13, idConexion: 5, nombrePropiedad: 'region', valorPropiedad: 'us-east-2' },
];

export const DEMO_PROCESOS: Proceso[] = [
  { idProceso: 1, claveProceso: 'DEMO_PRC_VENTAS', nombre: 'DEMO Ingestión diaria de ventas', descripcion: 'DEMO: proceso completo y correcto', activo: true, enviarCorreo: true, enviarCorreoDiario: false, fechaAlta: hace(240), usuarioAlta: 'postgres' },
  { idProceso: 2, claveProceso: 'DEMO_PRC_FINANZAS', nombre: 'DEMO Carga financiera', descripcion: 'DEMO CASO: envía correo sin destinatarios activos (solo uno inactivo e inválido)', activo: true, enviarCorreo: true, enviarCorreoDiario: true, fechaAlta: hace(200), usuarioAlta: 'postgres' },
  { idProceso: 3, claveProceso: 'DEMO_PRC_RH', nombre: 'DEMO Nómina RH', descripcion: 'DEMO CASO: proceso inactivo', activo: false, enviarCorreo: false, enviarCorreoDiario: false, fechaAlta: hace(180), usuarioAlta: 'postgres' },
];

export const DEMO_CORREOS: ProcesoCorreo[] = [
  { idProcesoCorreo: 1, idProceso: 1, correo: 'soporte_data@demo.local', tipo: 'TO', activo: true },
  { idProcesoCorreo: 2, idProceso: 1, correo: 'lider_data@demo.local', tipo: 'CC', activo: true },
  { idProcesoCorreo: 3, idProceso: 2, correo: 'correo-invalido', tipo: 'BCC', activo: false },
];

export const DEMO_CONFIGURACIONES: Configuracion[] = [
  { idConfiguracion: 1, idProceso: 1, claveEntidad: 'DEMO_EXT_VENTAS_CABECERA', descripcion: 'DEMO: extracción delta correcta', activo: true, ordenEjecucion: 1, idConexionOrigen: 1, esquemaOrigen: 'public', objetoOrigen: 'ventas_cabecera', queryOrigen: 'SELECT * FROM public.ventas_cabecera WHERE fecha_modificacion > :LAST_DELTA', idConexionDestino: 2, esquemaDestino: 'landing', objetoDestino: 'tb_ventas_cabecera', tipoCarga: 'DELTA', preTruncate: true, batchSize: 50000, expresionDelta: 'fecha_modificacion', ejecutaProcedure: true, tipoTarea: 'EXTRACCION', autoCrearDestino: false },
  { idConfiguracion: 2, idProceso: 1, claveEntidad: 'DEMO_EXT_VENTAS_DETALLE', descripcion: 'DEMO CASO: ejecuta_procedure=true sin procedimientos', activo: true, ordenEjecucion: 2, idConexionOrigen: 1, esquemaOrigen: 'public', objetoOrigen: 'ventas_detalle', queryOrigen: null, idConexionDestino: 2, esquemaDestino: 'landing', objetoDestino: 'tb_ventas_detalle', tipoCarga: 'FULL', preTruncate: true, batchSize: 50000, expresionDelta: null, ejecutaProcedure: true, tipoTarea: 'EXTRACCION', autoCrearDestino: false },
  { idConfiguracion: 3, idProceso: 1, claveEntidad: 'DEMO_TRF_VENTAS_RESUMEN', descripcion: 'DEMO: transformación SQL', activo: true, ordenEjecucion: 3, idConexionOrigen: 2, esquemaOrigen: 'staging', objetoOrigen: 'tb_ventas_cabecera', queryOrigen: null, idConexionDestino: 2, esquemaDestino: 'mart', objetoDestino: 'tb_ventas_resumen', tipoCarga: 'APPEND', preTruncate: false, batchSize: 50000, expresionDelta: null, ejecutaProcedure: false, tipoTarea: 'SQL_TRANSFORM', autoCrearDestino: false },
  { idConfiguracion: 4, idProceso: 2, claveEntidad: 'DEMO_EXT_POLIZAS', descripcion: 'DEMO CASO: origen sin propiedades y DELTA sin expresión', activo: true, ordenEjecucion: 1, idConexionOrigen: 3, esquemaOrigen: 'FIN', objetoOrigen: 'POLIZAS', queryOrigen: null, idConexionDestino: 2, esquemaDestino: 'landing', objetoDestino: 'tb_polizas', tipoCarga: 'DELTA', preTruncate: false, batchSize: 50000, expresionDelta: null, ejecutaProcedure: false, tipoTarea: 'EXTRACCION', autoCrearDestino: false },
  { idConfiguracion: 5, idProceso: 3, claveEntidad: 'DEMO_EXT_EMPLEADOS', descripcion: 'DEMO CASO: origen con conexión inactiva', activo: true, ordenEjecucion: 1, idConexionOrigen: 4, esquemaOrigen: 'dbo', objetoOrigen: 'EMPLEADOS', queryOrigen: null, idConexionDestino: 2, esquemaDestino: 'landing', objetoDestino: 'tb_empleados', tipoCarga: 'COMPLETA', preTruncate: true, batchSize: 50000, expresionDelta: null, ejecutaProcedure: false, tipoTarea: 'EXTRACCION', autoCrearDestino: false },
];

export const DEMO_PROCEDIMIENTOS: ConfiguracionProcedure[] = [
  { idConfiguracionProcedure: 1, idConfiguracion: 1, ordenEjecucion: 1, idConexion: 2, objetoEjecucion: 'control.sp_sync_tabla', parametrosEjecucion: { p_tabla_landing: 'landing.tb_ventas_cabecera', p_tabla_staging: 'staging.tb_ventas_cabecera', p_pk: 'id_venta' }, activo: true, observaciones: 'DEMO: sincronización Landing -> Staging' },
];

export const DEMO_EJECUCIONES: Ejecucion[] = [
  { idEjecucion: 1, idCorrida: '7c1e3f0a-1b2c-4d5e-8f90-a1b2c3d4e5f6', idProceso: 1, fechaInicio: hace(24), fechaFin: hace(23.88), estado: 'OK', usuarioEjecucion: 'demo_runner', hostEjecucion: 'demo-worker-01', observaciones: 'DEMO' },
  { idEjecucion: 2, idCorrida: '9a8b7c6d-5e4f-4a3b-9c2d-1e0f9a8b7c6d', idProceso: 1, fechaInicio: hace(2), fechaFin: hace(1), estado: 'ERROR', usuarioEjecucion: 'demo_runner', hostEjecucion: 'demo-worker-01', observaciones: 'DEMO' },
];

export const DEMO_DETALLES: EjecucionDetalle[] = [
  { idEjecucionDetalle: 1, idEjecucion: 1, idConfiguracion: 1, fechaInicio: hace(24), fechaFin: hace(23.95), estado: 'OK', registrosLeidos: 1200, registrosInsertados: 1000, registrosActualizados: 150, registrosOmitidos: 0, registrosError: 0, registrosSinCambios: 50, filasAfectadas: 1150, duracionMin: 180000, tipoDetalle: 'EXTRACCION', mensaje: 'DEMO' },
  { idEjecucionDetalle: 2, idEjecucion: 2, idConfiguracion: 2, fechaInicio: hace(2), fechaFin: hace(1), estado: 'ERROR', registrosLeidos: 500, registrosError: 1, codigoError: '57014', mensaje: 'DEMO: canceling statement due to statement timeout', tipoDetalle: 'EXTRACCION' },
];

export const DEMO_ERRORES: EtlError[] = [
  { idError: 1, idEjecucionDetalle: 2, fechaError: hace(1), origenError: 'EXTRACCION', codigoError: '57014', mensajeError: 'DEMO: canceling statement due to statement timeout', detalleError: 'DEMO' },
];

export const DEMO_CHECKPOINTS: Checkpoint[] = [
  { idCheckpoint: 1, idConfiguracion: 1, idEjecucion: 1, valorDelta: '2026-12-01 23:59:59', fechaActualizacion: hace(23.9) },
];

export const DEMO_NOTIFICACIONES: Notificacion[] = [
  { idNotificacion: 1, idEjecucion: 1, tipoNotificacion: 'EMAIL', estado: 'ENVIADO', destinatarios: 'soporte_data@demo.local', asunto: 'DEMO: ejecución OK', fechaCreacion: hace(23.88), fechaEnvio: hace(23.87) },
  { idNotificacion: 2, idEjecucion: 2, tipoNotificacion: 'EMAIL', estado: 'ERROR', destinatarios: 'soporte_data@demo.local', asunto: 'DEMO: ejecución con error', fechaCreacion: hace(1), mensajeError: 'DEMO: SMTP timeout' },
];

export const DEMO_BLOQUEOS: BloqueoLog[] = [
  { idBloqueo: 1, idCorrida: '9a8b7c6d-5e4f-4a3b-9c2d-1e0f9a8b7c6d', tablaDestino: 'landing.tb_ventas_detalle', operacion: 'TRUNCATE', fechaDeteccion: hace(1.5), pidBloqueado: 4101, pidBloqueador: 3999, usuarioBloqueador: 'demo_bi', aplicacionBloqueadora: 'DEMO BI Tool', estadoBloqueador: 'idle in transaction', consultaBloqueada: 'TRUNCATE landing.tb_ventas_detalle', consultaBloqueadora: 'SELECT * FROM landing.tb_ventas_detalle', waitEventType: 'Lock', waitEvent: 'relation' },
];

// Reglas por tipo de conexión (equivalente a config/reglas-tipo-conexion.json, ver documentacion/04).
export interface ReglaPropiedad { nombre: string; alias?: string[]; formato?: 'entero'; }
export interface ReglasTipo { origen: 'DOC' | 'PROPUESTA'; requeridas: ReglaPropiedad[]; opcionales: string[]; }
export interface ReglasTipoConexion { version: number; tipos: Record<string, ReglasTipo>; sensibles: string[]; }

export const DEMO_REGLAS: ReglasTipoConexion = {
  version: 1,
  tipos: {
    POSTGRESQL: { origen: 'DOC', requeridas: [{ nombre: 'host' }, { nombre: 'port', formato: 'entero' }, { nombre: 'database', alias: ['db_name', 'dbname'] }], opcionales: ['user', 'password', 'sslmode', 'schema'] },
    ORACLE: { origen: 'PROPUESTA', requeridas: [{ nombre: 'host' }, { nombre: 'port', formato: 'entero' }, { nombre: 'service_name', alias: ['sid'] }], opcionales: ['user', 'password'] },
    SQLSERVER: { origen: 'PROPUESTA', requeridas: [{ nombre: 'host' }, { nombre: 'port', formato: 'entero' }, { nombre: 'database', alias: ['db_name'] }], opcionales: ['user', 'password', 'instance'] },
    MYSQL: { origen: 'PROPUESTA', requeridas: [{ nombre: 'host' }, { nombre: 'port', formato: 'entero' }, { nombre: 'database', alias: ['db_name'] }], opcionales: ['user', 'password'] },
    S3: { origen: 'PROPUESTA', requeridas: [{ nombre: 'bucket' }, { nombre: 'region' }], opcionales: ['access_key', 'secret_key', 'endpoint', 'prefix'] },
  },
  sensibles: ['password', 'secret_key', 'access_key', 'token'],
};

export const DEMO_BITACORA = [
  { fecha: hace(3), operador: 'Will', ip: '10.0.0.15', accion: 'REPLICAR', tabla: 'etl_conexion', detalle: 'DEMO_CX_PG_DWH → DEMO_CX_PG_DWH_QA (3 propiedades)', resultado: 'OK' },
  { fecha: hace(5), operador: 'Will', ip: '10.0.0.15', accion: 'DESACTIVAR', tabla: 'etl_conexion', detalle: 'DEMO_CX_SQL_RH (impacto: 1 configuración)', resultado: 'OK' },
  { fecha: hace(26), operador: 'Ana', ip: '10.0.0.22', accion: 'ASISTENTE', tabla: 'etl_configuracion', detalle: 'DEMO_PRC_VENTAS / DEMO_TRF_VENTAS_RESUMEN', resultado: 'ERROR 23505 uq_configuracion_entidad (rollback)' },
];
