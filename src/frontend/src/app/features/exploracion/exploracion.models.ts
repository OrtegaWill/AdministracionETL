// Contratos de /api/exploracion (módulo de Exploración ETL).

export interface ErrorExploracion {
  codigo: string;
  /** CONFIGURACION (faltan datos), CONEXION (no se pudo abrir) o CONSULTA (el SQL falló). */
  etapa: 'CONFIGURACION' | 'CONEXION' | 'CONSULTA';
  mensaje: string;
  detalle?: string | null;
  sugerencia?: string | null;
  revisarParametros: boolean;
  faltantes?: string[] | null;
  codigoMotor?: string | null;
}

export interface ResumenConexion {
  idConexion: number; claveConexion: string; nombre: string; tipoConexion: string; activo: boolean; soportada: boolean;
  motor?: string | null; servidor?: string | null; base?: string | null; usuario?: string | null;
  faltantes: string[]; avisos: string[];
}

export interface ParametroConsulta { nombre: string; valorSugerido?: string | null; origen?: string | null; }

export interface ContextoExploracion {
  idConfiguracion: number; claveEntidad: string; claveProceso?: string | null; tipoTarea: string; version: number;
  queryOrigen?: string | null; consultaSugerida: string;
  esquemaOrigen?: string | null; objetoOrigen?: string | null; esquemaDestino?: string | null; objetoDestino: string;
  origen: ResumenConexion; destino: ResumenConexion; parametros: ParametroConsulta[];
}

export interface ResultadoPrueba { ok: boolean; conexion: ResumenConexion; versionServidor?: string | null; milisegundos: number; error?: ErrorExploracion | null; }

export interface ResultadoConsulta {
  ok: boolean; conexion: ResumenConexion; sqlEjecutado: string;
  columnas: { nombre: string; tipo: string }[]; filas: unknown[][];
  truncado: boolean; maxFilas: number; milisegundos: number; soloLectura: boolean; error?: ErrorExploracion | null;
}

export interface EsquemaBd { nombre: string; esDelUsuario: boolean; }
export interface TablaBd { esquema: string; nombre: string; tipo: string; filasEstimadas?: number | null; comentario?: string | null; }
export interface ColumnaBd { posicion: number; nombre: string; tipo: string; nulo: boolean; default?: string | null; esPk: boolean; comentario?: string | null; }
export interface DdlTabla { esquema: string; nombre: string; tipo: string; columnas: ColumnaBd[]; ddl: string; avisos: string[]; }

export interface ResultadoMetadatos<T> { ok: boolean; conexion: ResumenConexion; datos?: T | null; error?: ErrorExploracion | null; }
