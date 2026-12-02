// Modelos que reflejan las tablas del esquema control (nombres de columna en camelCase).

export interface Conexion {
  idConexion: number;
  claveConexion: string;
  nombre: string;
  tipoConexion: string;
  activo: boolean;
  descripcion?: string | null;
  fechaAlta?: string | null;
  usuarioAlta?: string | null;
  fechaModificacion?: string | null;
  usuarioModificacion?: string | null;
}

export interface ConexionPropiedad {
  idPropiedad: number;
  idConexion: number;
  nombrePropiedad: string;
  valorPropiedad: string | null;
}

export interface Proceso {
  idProceso: number;
  claveProceso: string;
  nombre: string;
  descripcion?: string | null;
  activo: boolean;
  enviarCorreo: boolean;
  enviarCorreoDiario: boolean;
  fechaAlta?: string | null;
  usuarioAlta?: string | null;
}

export type TipoCorreo = 'TO' | 'CC' | 'BCC';

export interface ProcesoCorreo {
  idProcesoCorreo: number;
  idProceso: number;
  correo: string;
  tipo: TipoCorreo;
  activo: boolean;
}

export const TIPOS_CARGA = ['FULL', 'DELTA', 'APPEND', 'COMPLETA', 'INCREMENTAL'] as const;
export type TipoCarga = (typeof TIPOS_CARGA)[number];
export const TIPOS_TAREA = ['EXTRACCION', 'SQL_TRANSFORM'] as const;
export type TipoTarea = (typeof TIPOS_TAREA)[number];

export interface Configuracion {
  idConfiguracion: number;
  idProceso: number;
  claveEntidad: string;
  descripcion?: string | null;
  activo: boolean;
  ordenEjecucion: number;
  idConexionOrigen: number;
  esquemaOrigen?: string | null;
  objetoOrigen?: string | null;
  queryOrigen?: string | null;
  idConexionDestino: number;
  esquemaDestino?: string | null;
  objetoDestino: string;
  tipoCarga: TipoCarga;
  preTruncate: boolean;
  batchSize?: number | null;
  observaciones?: string | null;
  expresionDelta?: string | null;
  numColumnasResta?: number | null;
  ejecutaProcedure: boolean;
  tipoTarea: TipoTarea;
  autoCrearDestino: boolean;
}

export interface ConfiguracionProcedure {
  idConfiguracionProcedure: number;
  idConfiguracion: number;
  ordenEjecucion: number;
  idConexion: number;
  objetoEjecucion: string;
  parametrosEjecucion: Record<string, unknown> | null;
  activo: boolean;
  observaciones?: string | null;
}

export interface Ejecucion {
  idEjecucion: number;
  idCorrida: string;
  idProceso: number;
  fechaInicio: string;
  fechaFin?: string | null;
  estado: string;
  usuarioEjecucion?: string | null;
  hostEjecucion?: string | null;
  observaciones?: string | null;
}

export interface EjecucionDetalle {
  idEjecucionDetalle: number;
  idEjecucion: number;
  idConfiguracion: number;
  fechaInicio: string;
  fechaFin?: string | null;
  estado: string;
  registrosLeidos?: number | null;
  registrosInsertados?: number | null;
  registrosActualizados?: number | null;
  registrosOmitidos?: number | null;
  registrosError?: number | null;
  registrosSinCambios?: number | null;
  filasAfectadas?: number | null;
  duracionMin?: number | null;
  codigoError?: string | null;
  mensaje?: string | null;
  tipoDetalle: 'EXTRACCION' | 'SINCRONIZACION' | 'SQL_TRANSFORM';
}

export interface EtlError {
  idError: number;
  idEjecucionDetalle: number;
  fechaError: string;
  origenError?: string | null;
  codigoError?: string | null;
  mensajeError?: string | null;
  detalleError?: string | null;
}

export interface Checkpoint {
  idCheckpoint: number;
  idConfiguracion: number;
  idEjecucion: number;
  valorDelta?: string | null;
  fechaActualizacion: string;
}

export interface Notificacion {
  idNotificacion: number;
  idEjecucion: number;
  tipoNotificacion: 'EMAIL';
  estado: 'PENDIENTE' | 'ENVIADO' | 'ERROR';
  destinatarios?: string | null;
  asunto?: string | null;
  fechaCreacion: string;
  fechaEnvio?: string | null;
  mensajeError?: string | null;
}

export interface BloqueoLog {
  idBloqueo: number;
  idCorrida?: string | null;
  tablaDestino?: string | null;
  operacion?: string | null;
  fechaDeteccion: string;
  pidBloqueado?: number | null;
  pidBloqueador?: number | null;
  usuarioBloqueador?: string | null;
  aplicacionBloqueadora?: string | null;
  estadoBloqueador?: string | null;
  consultaBloqueada?: string | null;
  consultaBloqueadora?: string | null;
  waitEventType?: string | null;
  waitEvent?: string | null;
}

// ---- Diagnóstico ----
export type Severidad = 'CORRECTO' | 'ADVERTENCIA' | 'PENDIENTE' | 'ERROR' | 'NO_APLICA';

export interface Hallazgo {
  regla: string;
  severidad: Severidad;
  titulo: string;
  tabla: string;
  porQue: string;
  alternativas?: string[];
  accion?: { etiqueta: string; ruta: string };
}
