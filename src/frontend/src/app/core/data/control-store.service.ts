// Almacén de la aplicación: lee el esquema control a través de la API y expone signals.
// Las escrituras van a la API (que valida, guarda y escribe la bitácora) y luego se recargan las listas.
// El diagnóstico, el grafo de dependencias, la replicación y el comparador los calcula el backend (Fase 4);
// Angular solo los muestra.
import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from '../api/api.service';
import { problemaDe } from '../api/api.interceptor';
import {
  BloqueoLog, Checkpoint, Conexion, ConexionBd, ConexionPropiedad, Configuracion, ConfiguracionProcedure, Ejecucion, EjecucionDetalle,
  DiagnosticoGlobal, EtlError, GrafoDependencias, Hallazgo, Impacto, Notificacion, PlanReplicacion, Proceso, ProcesoCorreo, RegistroBitacora,
  ReglasTipoConexion, ResultadoComparacion, ResultadoDiagnostico, ResultadoReplicacion, ResultadoVerificacion, SolicitudAsistente, TipoCorreo, FiltroMonitoreo, HistorialConfiguracion, Pagina, TrazaEjecucion,
} from '../models/control.models';

export type RecursoActivable = 'conexiones' | 'procesos' | 'configuraciones' | 'procedimientos';
export interface DatosConexion { claveConexion: string; nombre: string; tipoConexion: string; activo: boolean; descripcion?: string | null; }
export interface DatosProceso { claveProceso: string; nombre: string; descripcion?: string | null; activo: boolean; enviarCorreo: boolean; enviarCorreoDiario: boolean; }
export interface DatosProcedimiento { ordenEjecucion: number; idConexion: number; objetoEjecucion: string; parametrosEjecucion: string | null; activo: boolean; observaciones?: string | null; }
export interface DatosIniciales {
  conexiones: Conexion[]; propiedades: ConexionPropiedad[]; procesos: Proceso[]; correos: ProcesoCorreo[];
  configuraciones: Configuracion[]; procedimientos: ConfiguracionProcedure[]; reglas: ReglasTipoConexion;
  diagnostico?: DiagnosticoGlobal;
}

type ProcedimientoApi = Omit<ConfiguracionProcedure, 'parametrosEjecucion'> & { parametrosEjecucion: string | null };

@Injectable({ providedIn: 'root' })
export class ControlStore {
  private readonly api = inject(ApiService);

  readonly conexiones = signal<Conexion[]>([]);
  readonly propiedades = signal<ConexionPropiedad[]>([]);
  readonly procesos = signal<Proceso[]>([]);
  readonly correos = signal<ProcesoCorreo[]>([]);
  readonly configuraciones = signal<Configuracion[]>([]);
  readonly procedimientos = signal<ConfiguracionProcedure[]>([]);
  readonly ejecuciones = signal<Ejecucion[]>([]);
  readonly detalles = signal<EjecucionDetalle[]>([]);
  readonly errores = signal<EtlError[]>([]);
  readonly checkpoints = signal<Checkpoint[]>([]);
  readonly notificaciones = signal<Notificacion[]>([]);
  readonly bloqueos = signal<BloqueoLog[]>([]);
  readonly reglas = signal<ReglasTipoConexion>({ version: 1, tipos: {}, sensibles: [] });
  readonly bitacora = signal<RegistroBitacora[]>([]);
  readonly diagnostico = signal<DiagnosticoGlobal>({ configuraciones: [], procesos: [], conexiones: [], configuracionesPorEstado: {} });

  /** Estado de la carga inicial, para el aviso de la barra superior. */
  readonly estado = signal<'cargando' | 'ok' | 'error'>('cargando');
  readonly errorCarga = signal('');
  readonly baseActual = signal('');

  // ---------------- Carga ----------------

  async cargar() {
    this.estado.set('cargando');
    try {
      await Promise.all([this.cargarCatalogos(), this.cargarMonitoreo(), this.cargarReglas(), this.cargarBitacora(), this.cargarBase()]);
      this.estado.set('ok');
      this.errorCarga.set('');
    } catch (e) {
      this.estado.set('error');
      this.errorCarga.set(problemaDe(e).title ?? 'Error al cargar');
    }
  }

  async cargarCatalogos() {
    const [cx, pr, pc, co, cf, sp] = await Promise.all([
      this.api.todos<Conexion>('conexiones'), this.api.todos<ConexionPropiedad>('propiedades'),
      this.api.todos<Proceso>('procesos'), this.api.todos<ProcesoCorreo>('correos'),
      this.api.todos<Configuracion>('configuraciones'), this.api.todos<ProcedimientoApi>('procedimientos'),
    ]);
    // Después de los catálogos, para que el diagnóstico corresponda a lo que se muestra.
    this.diagnostico.set(await this.api.get<DiagnosticoGlobal>('diagnostico/global'));
    this.conexiones.set(cx); this.propiedades.set(pr); this.procesos.set(pc); this.correos.set(co); this.configuraciones.set(cf);
    this.procedimientos.set(sp.map((p) => ({ ...p, parametrosEjecucion: ControlStore.parsear(p.parametrosEjecucion) })));
  }

  /** Tablas operativas: las más recientes (el motor ETL las hace crecer sin límite). */
  async cargarMonitoreo() {
    const [ej, de, er, ck, no, bl] = await Promise.all([
      this.api.todos<Ejecucion>('monitoreo/ejecuciones', { tamano: 500 }), this.api.todos<EjecucionDetalle>('monitoreo/detalles', { tamano: 1000 }),
      this.api.todos<EtlError>('monitoreo/errores', { tamano: 500 }), this.api.todos<Checkpoint>('monitoreo/checkpoints', { tamano: 1000 }),
      this.api.todos<Notificacion>('monitoreo/notificaciones', { tamano: 500 }), this.api.todos<BloqueoLog>('monitoreo/bloqueos', { tamano: 500 }),
    ]);
    this.ejecuciones.set(ej); this.detalles.set(de); this.errores.set(er); this.checkpoints.set(ck); this.notificaciones.set(no); this.bloqueos.set(bl);
  }

  async cargarReglas() { this.reglas.set(JSON.parse(await this.api.getTexto('ajustes/reglas-tipo-conexion'))); }
  async cargarBitacora() { this.bitacora.set(await this.api.get<RegistroBitacora[]>('bitacora', { max: 1000 })); }
  private async cargarBase() {
    const b = await this.api.get<ConexionBd>('ajustes/conexion-bd');
    this.baseActual.set(`${b.base}@${b.host}`);
  }

  /** Para pruebas unitarias: llena el almacén sin API. */
  sembrar(d: DatosIniciales) {
    if (d.diagnostico) this.diagnostico.set(d.diagnostico);
    this.conexiones.set(d.conexiones); this.propiedades.set(d.propiedades); this.procesos.set(d.procesos); this.correos.set(d.correos);
    this.configuraciones.set(d.configuraciones); this.procedimientos.set(d.procedimientos); this.reglas.set(d.reglas);
    this.estado.set('ok');
  }

  private static parsear(json: string | null): Record<string, unknown> | null {
    if (!json) return null;
    try { return JSON.parse(json); } catch { return null; }
  }

  private async despuesDeEscribir() { await Promise.all([this.cargarCatalogos(), this.cargarBitacora()]); }

  // ---------------- Escrituras (cada una queda en la bitácora del servidor) ----------------

  /** Alta o edición de una conexión con sus propiedades. En edición, solo crea o actualiza las propiedades que cambiaron. */
  async guardarConexion(d: DatosConexion, props: Record<string, string>, original?: Conexion) {
    if (!original) {
      const propiedades = Object.entries(props).filter(([, v]) => v !== '').map(([nombrePropiedad, valorPropiedad]) => ({ nombrePropiedad, valorPropiedad }));
      const c = await this.api.post<Conexion>('conexiones', { ...d, propiedades });
      await this.despuesDeEscribir();
      return c;
    }
    const c = await this.api.put<Conexion>(`conexiones/${original.idConexion}`, { ...d, version: original.version });
    const actuales = this.propiedadesDe(original.idConexion);
    for (const [nombre, valor] of Object.entries(props)) {
      const p = actuales.find((x) => x.nombrePropiedad.toLowerCase() === nombre.toLowerCase());
      if (p && (p.valorPropiedad ?? '') !== valor) {
        await this.api.put(`propiedades/${p.idPropiedad}`, { nombrePropiedad: p.nombrePropiedad, valorPropiedad: valor, version: p.version });
      } else if (!p && valor !== '') {
        await this.api.post(`conexiones/${original.idConexion}/propiedades`, { nombrePropiedad: nombre, valorPropiedad: valor });
      }
    }
    await this.despuesDeEscribir();
    return c;
  }

  async eliminarPropiedad(id: number) { await this.api.delete(`propiedades/${id}`); await this.despuesDeEscribir(); }

  async guardarProceso(d: DatosProceso, original?: Proceso) {
    const p = original
      ? await this.api.put<Proceso>(`procesos/${original.idProceso}`, { ...d, version: original.version })
      : await this.api.post<Proceso>('procesos', d);
    await this.despuesDeEscribir();
    return p;
  }

  async agregarCorreo(idProceso: number, correo: string, tipo: TipoCorreo) {
    await this.api.post(`procesos/${idProceso}/correos`, { correo, tipo, activo: true });
    await this.despuesDeEscribir();
  }
  async alternarCorreo(c: ProcesoCorreo) {
    await this.api.put(`correos/${c.idProcesoCorreo}`, { correo: c.correo, tipo: c.tipo, activo: !c.activo, version: c.version });
    await this.despuesDeEscribir();
  }
  async eliminarCorreo(id: number) { await this.api.delete(`correos/${id}`); await this.despuesDeEscribir(); }

  async guardarConfiguracion(d: Partial<Configuracion>, original?: Configuracion) {
    const cuerpo = { ...original, ...d, version: original?.version };
    const c = original
      ? await this.api.put<Configuracion>(`configuraciones/${original.idConfiguracion}`, cuerpo)
      : await this.api.post<Configuracion>('configuraciones', cuerpo);
    await this.despuesDeEscribir();
    return c;
  }

  async guardarProcedimiento(idConfiguracion: number, d: DatosProcedimiento, original?: ConfiguracionProcedure) {
    if (original) await this.api.put(`procedimientos/${original.idConfiguracionProcedure}`, { ...d, version: original.version });
    else await this.api.post(`configuraciones/${idConfiguracion}/procedimientos`, d);
    await this.despuesDeEscribir();
  }
  async eliminarProcedimiento(id: number) { await this.api.delete(`procedimientos/${id}`); await this.despuesDeEscribir(); }

  async cambiarActivo(recurso: RecursoActivable, id: number, activo: boolean, version?: number) {
    await this.api.patch(`${recurso}/${id}/activo`, { activo, version });
    await this.despuesDeEscribir();
  }

  impacto(recurso: 'conexiones' | 'procesos' | 'configuraciones', id: number) { return this.api.get<Impacto>(`${recurso}/${id}/impacto`); }

  /** Eliminación física controlada (D4): la API la rechaza si hay dependientes. */
  async eliminar(recurso: 'conexiones' | 'procesos' | 'configuraciones', id: number) {
    const confirmar = recurso === 'conexiones' ? { incluirPropiedades: true } : recurso === 'configuraciones' ? { confirmarProcedimientos: true } : undefined;
    await this.api.delete(`${recurso}/${id}`, confirmar);
    await this.despuesDeEscribir();
  }

  /** D5: solo el checkpoint más reciente, con la clave de la entidad como segunda confirmación. */
  async editarCheckpoint(c: Checkpoint, valorDelta: string | null, confirmacion: string) {
    await this.api.put(`monitoreo/checkpoints/${c.idCheckpoint}`, { valorDelta, version: c.version, confirmacion });
    await Promise.all([this.cargarMonitoreo(), this.cargarBitacora()]);
  }

  // ---------------- Ajustes ----------------

  conexionBd() { return this.api.get<ConexionBd>('ajustes/conexion-bd'); }
  probarConexionBd(c: ConexionBd) { return this.api.post<ResultadoVerificacion>('ajustes/conexion-bd/probar', c); }
  async guardarConexionBd(c: ConexionBd, forzar = false) {
    const r = await this.api.put<ResultadoVerificacion>('ajustes/conexion-bd', c, { forzar });
    await this.cargar();
    return r;
  }
  async guardarReglas(json: string) {
    this.reglas.set(JSON.parse(await this.api.putTexto('ajustes/reglas-tipo-conexion', json)));
    // Las reglas cambian el diagnóstico de las conexiones.
    await Promise.all([this.cargarBitacora(), this.api.get<DiagnosticoGlobal>('diagnostico/global').then((d) => this.diagnostico.set(d))]);
  }
  inferirReglas() {
    return this.api.get<{ tipo: string; conexiones: number; propiedades: { nombre: string; conexiones: number; enTodas: boolean }[] }[]>('ajustes/reglas-tipo-conexion/inferir');
  }

  conexion(id: number) { return this.conexiones().find((c) => c.idConexion === id); }
  proceso(id: number) { return this.procesos().find((p) => p.idProceso === id); }
  configuracion(id: number) { return this.configuraciones().find((c) => c.idConfiguracion === id); }
  propiedadesDe(id: number) { return this.propiedades().filter((p) => p.idConexion === id); }
  correosDe(id: number) { return this.correos().filter((c) => c.idProceso === id); }
  configuracionesDe(idProceso: number) {
    return this.configuraciones().filter((c) => c.idProceso === idProceso).sort((a, b) => a.ordenEjecucion - b.ordenEjecucion);
  }
  procedimientosDe(idConfiguracion: number) {
    return this.procedimientos().filter((p) => p.idConfiguracion === idConfiguracion).sort((a, b) => a.ordenEjecucion - b.ordenEjecucion);
  }

  /** Dependencias inversas de una conexión (documentacion/03 §3.4). */
  usosDeConexion(id: number) {
    const usos: { rol: string; configuracion: Configuracion; proceso?: Proceso }[] = [];
    for (const c of this.configuraciones()) {
      if (c.idConexionOrigen === id) usos.push({ rol: 'ORIGEN', configuracion: c, proceso: this.proceso(c.idProceso) });
      if (c.idConexionDestino === id) usos.push({ rol: 'DESTINO', configuracion: c, proceso: this.proceso(c.idProceso) });
    }
    for (const s of this.procedimientos().filter((p) => p.idConexion === id)) {
      const c = this.configuracion(s.idConfiguracion)!;
      usos.push({ rol: 'PROCEDIMIENTO', configuracion: c, proceso: this.proceso(c.idProceso) });
    }
    return usos;
  }

  // ---------------- Diagnóstico (lo calcula el backend; aquí solo se consulta) ----------------

  private readonly diagPorId = (l: ResultadoDiagnostico[]) => new Map(l.map((r) => [r.id, r.hallazgos]));
  private readonly diagCx = computed(() => this.diagPorId(this.diagnostico().conexiones));
  private readonly diagPr = computed(() => this.diagPorId(this.diagnostico().procesos));
  private readonly diagCf = computed(() => this.diagPorId(this.diagnostico().configuraciones));

  diagnosticarConexion(cx: Conexion | undefined, rol: string): Hallazgo[] {
    if (!cx) return [{ regla: 'CNX-001', severidad: 'ERROR', titulo: `No existe la conexión de ${rol}`, tabla: 'etl_conexion', porQue: 'La configuración apunta a una conexión inexistente.' }];
    return this.diagCx().get(cx.idConexion) ?? [];
  }

  diagnosticarProceso(p: Proceso | undefined): Hallazgo[] {
    if (!p) return [{ regla: 'PRC-001', severidad: 'ERROR', titulo: 'El proceso no existe', tabla: 'etl_proceso', porQue: 'Toda configuración pertenece a un proceso.' }];
    return this.diagPr().get(p.idProceso) ?? [];
  }

  diagnosticarConfiguracion(c: Configuracion): Hallazgo[] {
    return this.diagCf().get(c.idConfiguracion) ?? [];
  }

  // ---------------- Dependencias, replicación y comparador ----------------

  grafo(tipo: 'proceso' | 'conexion', id: number) { return this.api.get<GrafoDependencias>('dependencias/grafo', { tipo, id }); }

  planReplicacion(solicitud: { tabla: string; id: number; alcance: string; idProcesoDestino?: number | null; crearInactivo: boolean }) {
    return this.api.post<PlanReplicacion>('replicacion/plan', solicitud);
  }
  validarReplicacion(plan: PlanReplicacion) { return this.api.post<PlanReplicacion>('replicacion/validar', plan); }
  async ejecutarReplicacion(plan: PlanReplicacion) {
    const r = await this.api.post<ResultadoReplicacion>('replicacion/ejecutar', plan);
    await this.despuesDeEscribir();
    return r;
  }

  validarAsistente(s: SolicitudAsistente) { return this.api.post<PlanReplicacion>('asistente/validar', s); }
  async ejecutarAsistente(s: SolicitudAsistente) {
    const r = await this.api.post<ResultadoReplicacion>('asistente/ejecutar', s);
    await this.despuesDeEscribir();
    return r;
  }

  // ---------------- Monitoreo (consultas al servidor con filtros; no se guardan en el almacén) ----------------

  monitoreo<T>(tabla: string, f: FiltroMonitoreo, tamano = 200) {
    const p: Record<string, string | number> = { tamano };
    for (const [k, v] of Object.entries(f)) if (v !== null && v !== undefined && v !== '' && v !== 0) p[k] = v as string | number;
    return this.api.get<Pagina<T>>(`monitoreo/${tabla}`, p);
  }
  traza(idEjecucion: number) { return this.api.get<TrazaEjecucion>(`monitoreo/ejecuciones/${idEjecucion}/traza`); }
  historial(idConfiguracion: number) { return this.api.get<HistorialConfiguracion>(`monitoreo/configuraciones/${idConfiguracion}/historial`); }

  comparar(tabla: 'configuracion' | 'conexion' | 'proceso', idA: number, idB: number) {
    return this.api.get<ResultadoComparacion>('comparador', { tabla, idA, idB });
  }

  readonly resumen = computed(() => {
    const cfgs = this.configuraciones();
    const diag = cfgs.map((c) => ({ c, h: this.diagnosticarConfiguracion(c) }));
    return {
      conexiones: this.conexiones().length,
      conexionesActivas: this.conexiones().filter((c) => c.activo).length,
      procesos: this.procesos().length,
      procesosActivos: this.procesos().filter((p) => p.activo).length,
      configuraciones: cfgs.length,
      configuracionesActivas: cfgs.filter((c) => c.activo).length,
      ejecucionesOk: this.ejecuciones().filter((e) => e.estado === 'OK').length,
      ejecucionesError: this.ejecuciones().filter((e) => e.estado === 'ERROR').length,
      conexionesSinPropiedades: this.conexiones().filter((c) => !this.propiedadesDe(c.idConexion).length),
      procesosSinCorreo: this.procesos().filter((p) => (p.enviarCorreo || p.enviarCorreoDiario) && !this.correosDe(p.idProceso).some((c) => c.activo)),
      configuracionesConErrores: diag.filter((d) => d.h.some((x) => x.severidad === 'ERROR')).map((d) => d.c),
      configuracionesConAdvertencias: diag.filter((d) => !d.h.some((x) => x.severidad === 'ERROR') && d.h.some((x) => x.severidad === 'ADVERTENCIA')).map((d) => d.c),
    };
  });
}
