// Almacén de la aplicación: lee el esquema control a través de la API y expone signals.
// Las escrituras van a la API (que valida, guarda y escribe la bitácora) y luego se recargan las listas.
// El diagnóstico de abajo sigue siendo una muestra en el cliente; en la Fase 4 se mueve al backend (C#)
// y Angular solo mostrará los hallazgos.
import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from '../api/api.service';
import { problemaDe } from '../api/api.interceptor';
import {
  BloqueoLog, Checkpoint, Conexion, ConexionBd, ConexionPropiedad, Configuracion, ConfiguracionProcedure, Ejecucion, EjecucionDetalle,
  EtlError, Hallazgo, Impacto, Notificacion, Proceso, ProcesoCorreo, RegistroBitacora, ReglasTipoConexion, ResultadoVerificacion, TipoCorreo,
} from '../models/control.models';

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export type RecursoActivable = 'conexiones' | 'procesos' | 'configuraciones' | 'procedimientos';
export interface DatosConexion { claveConexion: string; nombre: string; tipoConexion: string; activo: boolean; descripcion?: string | null; }
export interface DatosProceso { claveProceso: string; nombre: string; descripcion?: string | null; activo: boolean; enviarCorreo: boolean; enviarCorreoDiario: boolean; }
export interface DatosProcedimiento { ordenEjecucion: number; idConexion: number; objetoEjecucion: string; parametrosEjecucion: string | null; activo: boolean; observaciones?: string | null; }
export interface DatosIniciales {
  conexiones: Conexion[]; propiedades: ConexionPropiedad[]; procesos: Proceso[]; correos: ProcesoCorreo[];
  configuraciones: Configuracion[]; procedimientos: ConfiguracionProcedure[]; reglas: ReglasTipoConexion;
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
    await this.cargarBitacora();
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

  // ---------------- Diagnóstico (muestra) ----------------

  diagnosticarConexion(cx: Conexion | undefined, rol: string): Hallazgo[] {
    if (!cx) return [{ regla: 'CNX-001', severidad: 'ERROR', titulo: `No existe la conexión de ${rol}`, tabla: 'etl_conexion', porQue: 'La configuración apunta a una conexión inexistente.' }];
    const h: Hallazgo[] = [];
    const ruta = `/catalogos/conexiones/${cx.idConexion}`;
    h.push(cx.activo
      ? { regla: 'CNX-002', severidad: 'CORRECTO', titulo: `Conexión de ${rol} ${cx.claveConexion} activa`, tabla: 'etl_conexion', porQue: 'El motor solo puede usar conexiones activas.' }
      : { regla: 'CNX-002', severidad: 'ERROR', titulo: `La conexión de ${rol} ${cx.claveConexion} está inactiva`, tabla: 'etl_conexion', porQue: 'Una configuración activa no puede usar una conexión inactiva.', alternativas: ['Activar la conexión', 'Seleccionar otra conexión del mismo tipo', 'Replicar la conexión'], accion: { etiqueta: 'Abrir conexión', ruta } });
    const props = this.propiedadesDe(cx.idConexion);
    const regla = this.reglas().tipos[cx.tipoConexion];
    if (props.length === 0) {
      h.push({ regla: 'PROP-001', severidad: regla ? 'ERROR' : 'ADVERTENCIA', titulo: `${cx.claveConexion} no tiene propiedades`, tabla: 'etl_conexion_propiedad', porQue: `El tipo ${cx.tipoConexion} necesita parámetros de conexión.`, alternativas: ['Capturar las propiedades requeridas', 'Copiarlas de otra conexión del mismo tipo'], accion: { etiqueta: 'Agregar propiedades', ruta } });
    }
    if (regla) {
      const nombres = props.map((p) => p.nombrePropiedad.toLowerCase());
      for (const r of regla.requeridas) {
        const candidatos = [r.nombre, ...(r.alias ?? [])];
        const p = props.find((x) => candidatos.includes(x.nombrePropiedad.toLowerCase()));
        if (!p) {
          if (props.length) h.push({ regla: 'PROP-002', severidad: 'ERROR', titulo: `Falta la propiedad "${r.nombre}" en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: `Es requerida para ${cx.tipoConexion} (regla ${regla.origen === 'DOC' ? 'documentada' : 'propuesta'}).`, accion: { etiqueta: 'Agregar propiedad', ruta } });
        } else if (!p.valorPropiedad) {
          h.push({ regla: 'PROP-003', severidad: 'ERROR', titulo: `"${p.nombrePropiedad}" está vacía en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: 'Una propiedad requerida sin valor deja la conexión inutilizable.', accion: { etiqueta: 'Editar propiedad', ruta } });
        } else if (r.formato === 'entero' && !/^\d+$/.test(p.valorPropiedad)) {
          h.push({ regla: 'PROP-007', severidad: 'ADVERTENCIA', titulo: `"${p.nombrePropiedad}" no es numérico en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: 'Se esperaba un número entero.' });
        }
        if (p && p.nombrePropiedad.toLowerCase() !== r.nombre) {
          h.push({ regla: 'PROP-002', severidad: 'CORRECTO', titulo: `"${p.nombrePropiedad}" se acepta como alias de "${r.nombre}"`, tabla: 'etl_conexion_propiedad', porQue: 'La documentación usa ambos nombres (inconsistencia I-8).' });
        }
      }
      const dup = nombres.filter((n, i) => nombres.indexOf(n) !== i);
      for (const d of new Set(dup)) h.push({ regla: 'PROP-004', severidad: 'ADVERTENCIA', titulo: `Propiedad "${d}" duplicada en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: 'La BD lo permite, pero el motor podría tomar cualquiera de los dos valores.', accion: { etiqueta: 'Revisar propiedades', ruta } });
    } else {
      h.push({ regla: 'CNX-005', severidad: 'ADVERTENCIA', titulo: `Tipo ${cx.tipoConexion} sin reglas en el JSON`, tabla: 'config', porQue: 'No se pueden verificar sus propiedades requeridas.', accion: { etiqueta: 'Editar reglas', ruta: '/ajustes' } });
    }
    if (!h.some((x) => x.regla.startsWith('PROP') && x.severidad !== 'CORRECTO') && props.length) {
      h.push({ regla: 'PROP-002', severidad: 'CORRECTO', titulo: `Propiedades de ${cx.claveConexion} completas`, tabla: 'etl_conexion_propiedad', porQue: `Cumple las requeridas para ${cx.tipoConexion}.` });
    }
    return h;
  }

  diagnosticarProceso(p: Proceso | undefined): Hallazgo[] {
    if (!p) return [{ regla: 'PRC-001', severidad: 'ERROR', titulo: 'El proceso no existe', tabla: 'etl_proceso', porQue: 'Toda configuración pertenece a un proceso.' }];
    const h: Hallazgo[] = [];
    const ruta = `/catalogos/procesos/${p.idProceso}`;
    h.push(p.activo
      ? { regla: 'PRC-002', severidad: 'CORRECTO', titulo: `Proceso ${p.claveProceso} activo`, tabla: 'etl_proceso', porQue: 'El proceso habilita la ejecución global.' }
      : { regla: 'PRC-002', severidad: 'ADVERTENCIA', titulo: `El proceso ${p.claveProceso} está inactivo`, tabla: 'etl_proceso', porQue: 'Sus configuraciones no se ejecutarán hasta activarlo.', accion: { etiqueta: 'Abrir proceso', ruta } });
    const correos = this.correosDe(p.idProceso);
    if (!p.enviarCorreo && !p.enviarCorreoDiario) {
      h.push({ regla: 'COR-006', severidad: 'NO_APLICA', titulo: 'Notificaciones por correo', tabla: 'etl_proceso_correo', porQue: 'El proceso no tiene activadas las banderas de envío.' });
    } else {
      const activos = correos.filter((c) => c.activo);
      if (!activos.length) h.push({ regla: 'COR-001', severidad: 'ADVERTENCIA', titulo: `${p.claveProceso} envía correo pero no tiene destinatarios activos`, tabla: 'etl_proceso_correo', porQue: 'enviar_correo o enviar_correo_diario están activos.', alternativas: ['Agregar destinatarios', 'Desactivar el envío de correo'], accion: { etiqueta: 'Agregar destinatarios', ruta } });
      else if (!activos.some((c) => c.tipo === 'TO')) h.push({ regla: 'COR-002', severidad: 'ADVERTENCIA', titulo: 'No hay destinatario TO activo', tabla: 'etl_proceso_correo', porQue: 'Solo hay copias (CC/BCC).', accion: { etiqueta: 'Revisar destinatarios', ruta } });
      else h.push({ regla: 'COR-001', severidad: 'CORRECTO', titulo: `${activos.length} destinatario(s) activo(s)`, tabla: 'etl_proceso_correo', porQue: 'El proceso tiene a quién notificar.' });
    }
    for (const c of correos.filter((x) => !EMAIL.test(x.correo))) {
      h.push({ regla: 'COR-003', severidad: 'ADVERTENCIA', titulo: `Correo inválido: "${c.correo}"`, tabla: 'etl_proceso_correo', porQue: 'No tiene formato de correo electrónico.', accion: { etiqueta: 'Corregir', ruta } });
    }
    return h;
  }

  diagnosticarConfiguracion(c: Configuracion): Hallazgo[] {
    const h: Hallazgo[] = [];
    const ruta = `/configuracion/configuraciones/${c.idConfiguracion}`;
    h.push(...this.diagnosticarProceso(this.proceso(c.idProceso)));
    h.push(...this.diagnosticarConexion(this.conexion(c.idConexionOrigen), 'origen'));
    if (c.idConexionDestino !== c.idConexionOrigen) h.push(...this.diagnosticarConexion(this.conexion(c.idConexionDestino), 'destino'));
    if (!c.objetoOrigen && !c.queryOrigen) h.push({ regla: 'CFG-005', severidad: 'ADVERTENCIA', titulo: 'Sin objeto ni query de origen', tabla: 'etl_configuracion', porQue: 'No queda claro qué se extrae.', accion: { etiqueta: 'Editar configuración', ruta } });
    const esDelta = c.tipoCarga === 'DELTA' || c.tipoCarga === 'INCREMENTAL';
    if (esDelta && !c.expresionDelta) h.push({ regla: 'CFG-010', severidad: 'ADVERTENCIA', titulo: `Carga ${c.tipoCarga} sin expresión delta`, tabla: 'etl_configuracion', porQue: 'La carga incremental necesita el campo o expresión de filtro.', accion: { etiqueta: 'Capturar expresión delta', ruta } });
    else if (esDelta) h.push({ regla: 'CFG-010', severidad: 'CORRECTO', titulo: `Expresión delta: ${c.expresionDelta}`, tabla: 'etl_configuracion', porQue: 'La carga incremental tiene su filtro.' });
    if (!esDelta && c.queryOrigen?.includes(':LAST_DELTA')) h.push({ regla: 'CFG-011', severidad: 'ADVERTENCIA', titulo: 'La query usa :LAST_DELTA pero la carga no es incremental', tabla: 'etl_configuracion', porQue: 'El marcador solo tiene sentido en cargas DELTA/INCREMENTAL.' });
    const mismoOrden = this.configuracionesDe(c.idProceso).filter((x) => x.idConfiguracion !== c.idConfiguracion && x.ordenEjecucion === c.ordenEjecucion);
    if (mismoOrden.length) h.push({ regla: 'CFG-013', severidad: 'ADVERTENCIA', titulo: `Orden ${c.ordenEjecucion} repetido`, tabla: 'etl_configuracion', porQue: `También lo usa ${mismoOrden.map((x) => x.claveEntidad).join(', ')}.` });
    const procs = this.procedimientosDe(c.idConfiguracion);
    if (c.ejecutaProcedure) {
      const activos = procs.filter((p) => p.activo);
      if (!activos.length) h.push({ regla: 'SP-001', severidad: 'ERROR', titulo: 'ejecuta_procedure = true sin procedimientos activos', tabla: 'etl_configuracion_procedure', porQue: 'El motor intentará ejecutar procedimientos que no existen.', alternativas: ['Registrar el procedimiento', 'Replicar los procedimientos de otra configuración', 'Desactivar ejecuta_procedure'], accion: { etiqueta: 'Registrar procedimiento', ruta } });
      for (const p of activos) {
        const cx = this.conexion(p.idConexion);
        if (!cx?.activo) h.push({ regla: 'SP-004', severidad: 'ERROR', titulo: `Procedimiento ${p.objetoEjecucion} usa una conexión inactiva`, tabla: 'etl_configuracion_procedure', porQue: 'No podrá ejecutarse.' });
        if (p.objetoEjecucion === 'control.sp_sync_tabla') {
          const faltan = ['p_tabla_landing', 'p_tabla_staging', 'p_pk'].filter((k) => !p.parametrosEjecucion?.[k]);
          h.push(faltan.length
            ? { regla: 'SP-006', severidad: 'ADVERTENCIA', titulo: `Faltan parámetros de sp_sync_tabla: ${faltan.join(', ')}`, tabla: 'etl_configuracion_procedure', porQue: 'Son parámetros de la firma del procedimiento.' }
            : { regla: 'SP-006', severidad: 'CORRECTO', titulo: `sp_sync_tabla (orden ${p.ordenEjecucion}) con parámetros completos`, tabla: 'etl_configuracion_procedure', porQue: 'Coincide con la firma del procedimiento.' });
        }
      }
    } else {
      h.push(procs.some((p) => p.activo)
        ? { regla: 'SP-002', severidad: 'ADVERTENCIA', titulo: 'Tiene procedimientos activos pero ejecuta_procedure = false', tabla: 'etl_configuracion', porQue: 'Los procedimientos no se ejecutarán.' }
        : { regla: 'SP-001', severidad: 'NO_APLICA', titulo: 'Procedimientos asociados', tabla: 'etl_configuracion_procedure', porQue: 'La configuración no ejecuta procedimientos.' });
    }
    return h;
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
