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
  /** xmin: token de concurrencia que devuelve la API. */
  version?: number;
}

export interface ConexionPropiedad {
  idPropiedad: number;
  idConexion: number;
  nombrePropiedad: string;
  valorPropiedad: string | null;
  version?: number;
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
  version?: number;
}

export type TipoCorreo = 'TO' | 'CC' | 'BCC';

export interface ProcesoCorreo {
  idProcesoCorreo: number;
  idProceso: number;
  correo: string;
  tipo: TipoCorreo;
  activo: boolean;
  version?: number;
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
  version?: number;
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
  version?: number;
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
  claveEntidad?: string | null;
  /** Solo el más reciente de cada configuración se puede editar (D5). */
  esUltimo?: boolean;
  version?: number;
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

// ---- Bitácora (logs/auditoria-AAAAMMDD.log) ----
export interface RegistroBitacora {
  fecha: string; operador: string; ip: string; accion: string; tabla: string; detalle: string; resultado: string; datos?: string | null;
}

// ---- Ajustes ----
export interface ConexionBd { host: string; puerto: number; base: string; usuario: string; password: string; ssl: string; }
export interface PuntoVerificacion { ok: boolean; texto: string; }
export interface ResultadoVerificacion { ok: boolean; puntos: PuntoVerificacion[]; version?: string | null; }

export interface Impacto { tabla: string; id: number; dependientes: string[]; puedeEliminar: boolean; motivoNoEliminar?: string | null;
  usos: { rol: string; idConfiguracion: number; claveEntidad: string; configuracionActiva: boolean; idProceso: number; claveProceso: string }[]; }

// ---- Reglas por tipo de conexión (config/reglas-tipo-conexion.json) ----
export interface ReglaPropiedad { nombre: string; alias?: string[]; formato?: 'entero' | string; }
export interface ReglasTipo { origen: 'DOC' | 'PROPUESTA'; requeridas: ReglaPropiedad[]; opcionales: string[]; }
export interface ReglasTipoConexion { version: number; tipos: Record<string, ReglasTipo>; sensibles: string[]; }

// ---------------- Fase 4: diagnóstico, dependencias, replicación y comparador (calculados en el backend) ----------------
export interface ResultadoDiagnostico { tabla: string; id: number; clave: string; peor: Severidad; hallazgos: Hallazgo[]; }
export interface DiagnosticoGlobal {
  configuraciones: ResultadoDiagnostico[]; procesos: ResultadoDiagnostico[]; conexiones: ResultadoDiagnostico[];
  configuracionesPorEstado: Record<string, number>;
}
export interface NodoGrafo { id: string; tipo: 'conexion' | 'proceso' | 'configuracion' | 'procedimiento' | 'correos'; tabla: string; idRegistro: number | null;
  titulo: string; subtitulo: string; activo: boolean; severidad: Severidad; hallazgos: number; ruta: string | null; }
export interface AristaGrafo { de: string; a: string; relacion: string; etiqueta: string; }
export interface GrafoDependencias { tipo: string; id: number; nodos: NodoGrafo[]; aristas: AristaGrafo[]; }

export interface ValidacionCampo { severidad: Severidad; mensaje: string; }
export interface CampoPlan {
  columna: string; etiqueta: string; politica: string; accion: string; tipo: 'Texto' | 'Entero' | 'Booleano' | 'Json' | 'Id';
  editable: boolean; obligatoria: boolean; referencia: string | null; valores: string[] | null;
  original: string | null; propuesto: string | null; originalTexto: string | null; propuestoTexto: string | null; validacion: ValidacionCampo | null;
}
export interface OperacionPlan { ref: string; tabla: string; accion: string; origenId: number | null; descripcion: string; incluir: boolean; sensible: boolean; padreRef: string | null; campos: CampoPlan[]; }
export interface RegistroReutilizado { tabla: string; id: number; clave: string; motivo: string; }
export interface PlanReplicacion {
  tabla: string; idOrigen: number; alcance: string; idProcesoDestino: number | null; crearInactivo: boolean;
  operaciones: OperacionPlan[]; reutilizados: RegistroReutilizado[]; hallazgos: Hallazgo[]; errores: number; funcional: boolean;
}
export interface RegistroCreado { ref: string; tabla: string; id: number; descripcion: string; }
export interface ResultadoReplicacion { creados: RegistroCreado[]; reutilizados: RegistroReutilizado[]; hallazgos: Hallazgo[]; funcional: boolean; ruta: string; }

export interface FilaComparacion { seccion: string; campo: string; a: string | null; b: string | null; estado: 'IGUAL' | 'DIFERENTE' | 'SOLO_A' | 'SOLO_B'; }
export interface ResultadoComparacion { tabla: string; idA: number; idB: number; claveA: string; claveB: string; diferencias: number; filas: FilaComparacion[]; }

// ---------------- Fase 5: asistente ----------------
export interface ConexionAsistente { id?: number; clave?: string; nombre?: string; tipo?: string; descripcion?: string | null; activo?: boolean; propiedades?: Record<string, string>; mismaQueOrigen?: boolean; }
export interface SolicitudAsistente {
  proceso: { id?: number; clave?: string; nombre?: string; descripcion?: string | null; activo?: boolean; enviarCorreo?: boolean; enviarCorreoDiario?: boolean };
  correos: { correo: string; tipo: string; activo: boolean }[];
  origen: ConexionAsistente; destino: ConexionAsistente;
  configuracion: Record<string, string | null>;
  procedimientos: { orden: number; conexion: string; objeto: string; parametros: string | null; activo: boolean; observaciones?: string | null }[];
}

// ---------------- Fase 6: monitoreo y trazabilidad ----------------
export interface EjecucionMonitoreo extends Ejecucion { claveProceso?: string | null; numDetalles: number; numErrores: number; }
export interface Pagina<T> { items: T[]; total: number; numeroPagina: number; tamano: number; }
export interface FiltroMonitoreo { idProceso?: number | null; estado?: string | null; desde?: string | null; hasta?: string | null; idCorrida?: string | null; buscar?: string | null; }
export interface TrazaEjecucion {
  ejecucion: EjecucionMonitoreo; detalles: (EjecucionDetalle & { claveEntidad?: string | null })[]; errores: (EtlError & { claveEntidad?: string | null; idEjecucion?: number | null })[];
  checkpoints: Checkpoint[]; notificaciones: Notificacion[]; bloqueos: BloqueoLog[];
}
export interface HistorialConfiguracion {
  idConfiguracion: number; claveEntidad: string; corridas: number; corridasOk: number; corridasError: number; ultimaCorrida?: string | null;
  ultimoEstado?: string | null; duracionPromedio?: number | null; registrosUltima?: number | null; detalles: EjecucionDetalle[]; checkpoints: Checkpoint[]; errores: number;
}
