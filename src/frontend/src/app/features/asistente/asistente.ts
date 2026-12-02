import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { MatStepperModule } from '@angular/material/stepper';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { ControlStore } from '../../core/data/control-store.service';
import { OperadorService } from '../../core/layout/operador.service';
import { problemaDe } from '../../core/api/api.interceptor';
import { ConexionAsistente, Configuracion, Hallazgo, PlanReplicacion, ResultadoReplicacion, Severidad, SolicitudAsistente, TipoCorreo } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { peorSeveridad } from '../../shared/hallazgos';
import { ConfigForm } from '../configuracion/config-form';

type Modo = 'seleccionar' | 'replicar' | 'crear';
interface PasoConexion { modo: Modo; id: number | null; clave: string; nombre: string; tipo: string; props: Record<string, string>; }
interface CorreoNuevo { correo: string; tipo: TipoCorreo; activo: boolean; }
interface ProcesoForm { clave: string; nombre: string; descripcion: string; activo: boolean; enviarCorreo: boolean; enviarCorreoDiario: boolean; }
interface ProcNuevo { orden: number; idConexion: number | 'origen' | 'destino' | null; objeto: string; parametros: string; activo: boolean; observaciones: string; }

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const BORRADOR = 'etl.asistente.borrador';
/** Campos del formulario de configuración que no se envían: los pone el asistente o la BD. */
const SIN_ENVIAR = new Set(['idConfiguracion', 'idProceso', 'idConexionOrigen', 'idConexionDestino', 'version', 'fechaAlta', 'usuarioAlta', 'fechaModificacion', 'usuarioModificacion']);
const REGLA_TABLA: Record<string, string> = {
  etl_proceso: 'PRC-003', etl_proceso_correo: 'COR-003', etl_conexion: 'CNX-003', etl_conexion_propiedad: 'PROP-003',
  etl_configuracion: 'CFG-001', etl_configuracion_procedure: 'SP-003',
};
const nuevaConexion = (): PasoConexion => ({ modo: 'seleccionar', id: null, clave: '', nombre: '', tipo: 'POSTGRESQL', props: {} });

/** Asistente de 8 pasos (documentacion/06). Arma un borrador; el backend lo valida y lo guarda en una transacción al confirmar. */
@Component({
  selector: 'app-asistente',
  imports: [FormsModule, RouterLink, MatStepperModule, MatButtonModule, MatButtonToggleModule, MatIconModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatSlideToggleModule, MatCheckboxModule, Encabezado, Estado, ConfigForm],
  templateUrl: './asistente.html',
  styleUrl: './asistente.scss',
})
export class Asistente {
  readonly s = inject(ControlStore);
  readonly operador = inject(OperadorService);

  // Paso 1
  readonly modoProceso = signal<Modo>('crear');
  readonly idProceso = signal<number | null>(null);
  readonly proc = signal<ProcesoForm>({ clave: '', nombre: '', descripcion: '', activo: true, enviarCorreo: false, enviarCorreoDiario: false });
  // Paso 2
  readonly correos = signal<CorreoNuevo[]>([]);
  // Pasos 3 y 4
  readonly origen = signal<PasoConexion>(nuevaConexion());
  readonly destino = signal<PasoConexion>(nuevaConexion());
  // Paso 5
  readonly cfg = signal<Partial<Configuracion>>({ tipoCarga: 'FULL', tipoTarea: 'EXTRACCION', activo: true, batchSize: 50000, ordenEjecucion: 1 });
  // Paso 6
  readonly procs = signal<ProcNuevo[]>([]);

  readonly tiposConexion = Object.keys(this.s.reglas().tipos);

  // ---------- Paso 1 ----------
  readonly procesoExistente = computed(() => {
    const c = this.proc().clave.trim().toUpperCase();
    return c ? this.s.procesos().find((p) => p.claveProceso.toUpperCase() === c) : undefined;
  });
  readonly procesoSel = computed(() => (this.modoProceso() === 'crear' ? undefined : this.s.proceso(this.idProceso() ?? 0)));
  readonly requiereCorreo = computed(() => {
    const p = this.modoProceso() === 'seleccionar' ? this.procesoSel() : undefined;
    return p ? p.enviarCorreo || p.enviarCorreoDiario : this.proc().enviarCorreo || this.proc().enviarCorreoDiario;
  });
  setProc<K extends keyof ProcesoForm>(k: K, v: ProcesoForm[K]) { this.proc.update((p) => ({ ...p, [k]: v })); }
  elegirProceso(id: number) {
    this.idProceso.set(id);
    const p = this.s.proceso(id)!;
    if (this.modoProceso() === 'replicar') {
      this.proc.set({ clave: p.claveProceso + '_COPIA', nombre: p.nombre + ' (copia)', descripcion: p.descripcion ?? '', activo: false, enviarCorreo: p.enviarCorreo, enviarCorreoDiario: p.enviarCorreoDiario });
      this.correos.set(this.s.correosDe(id).filter((c) => c.activo).map((c) => ({ correo: c.correo, tipo: c.tipo, activo: true })));
    }
    const max = Math.max(0, ...this.s.configuracionesDe(id).map((c) => c.ordenEjecucion));
    this.cfg.update((c) => ({ ...c, ordenEjecucion: max + 1 }));
  }
  usarExistente() { const p = this.procesoExistente(); if (p) { this.modoProceso.set('seleccionar'); this.elegirProceso(p.idProceso); } }

  // ---------- Paso 2 ----------
  readonly correosExistentes = computed(() => (this.modoProceso() === 'seleccionar' && this.idProceso() ? this.s.correosDe(this.idProceso()!) : []));
  agregarCorreo() { this.correos.update((l) => [...l, { correo: '', tipo: 'TO', activo: true }]); }
  setCorreo(i: number, k: keyof CorreoNuevo, v: string | boolean) { this.correos.update((l) => l.map((c, j) => (j === i ? { ...c, [k]: v } : c))); }
  quitarCorreo(i: number) { this.correos.update((l) => l.filter((_, j) => j !== i)); }
  correoValido(c: CorreoNuevo) { return EMAIL.test(c.correo); }
  correoDuplicado(i: number) {
    const c = this.correos()[i];
    return this.correos().some((x, j) => j !== i && x.correo.toLowerCase() === c.correo.toLowerCase() && x.tipo === c.tipo)
      || this.correosExistentes().some((x) => x.correo.toLowerCase() === c.correo.toLowerCase() && x.tipo === c.tipo);
  }

  // ---------- Pasos 3 y 4 ----------
  paso(rol: 'origen' | 'destino') { return rol === 'origen' ? this.origen : this.destino; }
  setCx(rol: 'origen' | 'destino', cambios: Partial<PasoConexion>) { this.paso(rol).update((p) => ({ ...p, ...cambios })); }
  elegirConexion(rol: 'origen' | 'destino', id: number) {
    const c = this.s.conexion(id)!;
    const props = Object.fromEntries(this.s.propiedadesDe(id).map((p) => [p.nombrePropiedad, p.valorPropiedad ?? '']));
    if (this.paso(rol)().modo === 'replicar') {
      for (const sens of this.s.reglas().sensibles) if (sens in props) props[sens] = '';
      this.setCx(rol, { id, clave: c.claveConexion + '_COPIA', nombre: c.nombre + ' (copia)', tipo: c.tipoConexion, props });
    } else this.setCx(rol, { id, props: {} });
  }
  sugeridas(rol: 'origen' | 'destino') {
    const usadas = new Set(this.s.configuraciones().map((c) => (rol === 'origen' ? c.idConexionOrigen : c.idConexionDestino)));
    return [...this.s.conexiones()].sort((a, b) => Number(usadas.has(b.idConexion)) - Number(usadas.has(a.idConexion)));
  }
  /** Propiedades requeridas que faltan: solo se piden esas (documentacion/06 §6.2). */
  faltantes(rol: 'origen' | 'destino') {
    const p = this.paso(rol)();
    const tipo = p.modo === 'seleccionar' ? this.s.conexion(p.id ?? 0)?.tipoConexion : p.tipo;
    const regla = tipo ? this.s.reglas().tipos[tipo] : undefined;
    if (!regla) return [];
    const existentes = p.modo === 'seleccionar' && p.id
      ? Object.fromEntries(this.s.propiedadesDe(p.id).map((x) => [x.nombrePropiedad.toLowerCase(), x.valorPropiedad ?? '']))
      : Object.fromEntries(Object.entries(p.props).map(([k, v]) => [k.toLowerCase(), v]));
    return regla.requeridas.filter((r) => {
      const hit = [r.nombre, ...(r.alias ?? [])].find((n) => n in existentes);
      return !hit || !existentes[hit];
    }).map((r) => r.nombre);
  }
  camposCx(rol: 'origen' | 'destino') {
    const p = this.paso(rol)();
    const r = this.s.reglas().tipos[p.tipo];
    return r ? [...r.requeridas.map((x) => x.nombre), ...r.opcionales] : Object.keys(p.props);
  }
  setProp(rol: 'origen' | 'destino', k: string, v: string) { this.paso(rol).update((p) => ({ ...p, props: { ...p.props, [k]: v } })); }
  completarFaltante(rol: 'origen' | 'destino', k: string, v: string) { this.setProp(rol, k, v); }
  estadoCx(rol: 'origen' | 'destino') {
    const p = this.paso(rol)();
    if (p.modo === 'seleccionar') {
      if (!p.id) return 'PENDIENTE';
      const c = this.s.conexion(p.id)!;
      if (!c.activo) return 'ERROR';
      const falt = this.faltantes(rol).filter((f) => !p.props[f]);
      return falt.length ? 'ERROR' : 'CORRECTO';
    }
    if (!p.clave || this.s.conexiones().some((c) => c.claveConexion === p.clave)) return 'ERROR';
    return this.faltantes(rol).length ? 'ERROR' : 'CORRECTO';
  }

  // ---------- Paso 6 ----------
  agregarProc() {
    const c = this.cfg();
    const sp: ProcNuevo = this.procs().length === 0
      ? { orden: 1, idConexion: 'destino', objeto: 'control.sp_sync_tabla', parametros: JSON.stringify({ p_tabla_landing: `${c.esquemaDestino ?? 'landing'}.${c.objetoDestino ?? ''}`, p_tabla_staging: `staging.${c.objetoDestino ?? ''}`, p_pk: '' }, null, 2), activo: true, observaciones: '' }
      : { orden: this.procs().length + 1, idConexion: 'destino', objeto: '', parametros: '{}', activo: true, observaciones: '' };
    this.procs.update((l) => [...l, sp]);
  }
  setProcCampo(i: number, k: keyof ProcNuevo, v: unknown) { this.procs.update((l) => l.map((p, j) => (j === i ? { ...p, [k]: v } : p))); }
  quitarProc(i: number) { this.procs.update((l) => l.filter((_, j) => j !== i)); }
  jsonValido(t: string) { try { const v = JSON.parse(t); return typeof v === 'object' && v !== null && !Array.isArray(v); } catch { return false; } }
  ordenRepetido(i: number) { const o = this.procs()[i].orden; return this.procs().some((p, j) => j !== i && p.orden === o); }

  // ---------- Paso 7: validación en el servidor ----------

  /** Borrador en el formato de la API (documentacion/06): lo valida y ejecuta el backend. */
  readonly solicitud = computed<SolicitudAsistente>(() => {
    const p = this.proc();
    const cx = (rol: 'origen' | 'destino'): ConexionAsistente => {
      const x = this.paso(rol)();
      const props = Object.fromEntries(Object.entries(x.props).filter(([, v]) => v !== '' && v !== null && v !== undefined));
      return x.modo === 'seleccionar'
        ? { id: x.id ?? 0, propiedades: props }
        : { clave: x.clave.trim(), nombre: x.nombre.trim() || x.clave.trim(), tipo: x.tipo, activo: true, propiedades: props };
    };
    const cfg: Record<string, string | null> = {};
    for (const [k, v] of Object.entries(this.cfg())) {
      if (SIN_ENVIAR.has(k) || v === undefined) continue;
      cfg[k.replace(/[A-Z]/g, (m) => '_' + m.toLowerCase())] = v === null || v === '' ? null : String(v);
    }
    return {
      proceso: this.modoProceso() === 'seleccionar'
        ? { id: this.idProceso() ?? 0 }
        : { clave: p.clave.trim(), nombre: p.nombre.trim(), descripcion: p.descripcion, activo: p.activo, enviarCorreo: p.enviarCorreo, enviarCorreoDiario: p.enviarCorreoDiario },
      correos: this.requiereCorreo() ? this.correos().filter((c) => c.correo.trim()).map((c) => ({ correo: c.correo.trim(), tipo: c.tipo, activo: c.activo })) : [],
      origen: cx('origen'),
      destino: cx('destino'),
      configuracion: cfg,
      procedimientos: this.cfg().ejecutaProcedure
        ? this.procs().map((x) => ({ orden: Number(x.orden), conexion: String(x.idConexion ?? 'destino'), objeto: x.objeto, parametros: x.parametros, activo: x.activo, observaciones: x.observaciones }))
        : [],
    };
  });

  readonly planServidor = signal<PlanReplicacion | null>(null);
  readonly validando = signal(false);
  readonly errorServidor = signal('');
  private temporizador?: ReturnType<typeof setTimeout>;

  /** Lo mínimo para pedir validación al servidor; mientras falte, se muestra como pendiente. */
  readonly pendientes = computed<Hallazgo[]>(() => {
    const h: Hallazgo[] = [];
    if (this.modoProceso() === 'seleccionar' && !this.idProceso()) h.push({ regla: 'PRC-001', severidad: 'PENDIENTE', titulo: 'Selecciona un proceso', tabla: 'etl_proceso', porQue: 'Paso 1.' });
    if (this.modoProceso() !== 'seleccionar' && (!this.proc().clave.trim() || !this.proc().nombre.trim())) h.push({ regla: 'PRC-003', severidad: 'PENDIENTE', titulo: 'Faltan clave o nombre del proceso', tabla: 'etl_proceso', porQue: 'Paso 1: son obligatorios.' });
    for (const rol of ['origen', 'destino'] as const) {
      const x = this.paso(rol)();
      if (x.modo === 'seleccionar' ? !x.id : !x.clave.trim()) h.push({ regla: 'CNX-001', severidad: 'PENDIENTE', titulo: `Define la conexión de ${rol}`, tabla: 'etl_conexion', porQue: `Paso ${rol === 'origen' ? 3 : 4}.` });
    }
    if (!this.cfg().claveEntidad || !this.cfg().objetoDestino) h.push({ regla: 'CFG-002', severidad: 'PENDIENTE', titulo: 'Faltan clave de entidad u objeto destino', tabla: 'etl_configuracion', porQue: 'Paso 5.' });
    return h;
  });

  /** Campos con error según el servidor (UNIQUE, formato, obligatorios), como hallazgos. */
  private readonly erroresCampo = computed<Hallazgo[]>(() => (this.planServidor()?.operaciones ?? []).flatMap((o) =>
    o.campos.filter((c) => c.validacion?.severidad === 'ERROR' || c.validacion?.severidad === 'ADVERTENCIA').map((c) => ({
      regla: REGLA_TABLA[o.tabla] ?? 'CAMPO', severidad: c.validacion!.severidad, titulo: `${o.descripcion || o.tabla} · ${c.etiqueta}: ${c.validacion!.mensaje}`,
      tabla: o.tabla, porQue: 'Validación del servidor contra la BD.',
    }))));

  readonly validacion = computed<Hallazgo[]>(() => {
    const pend = this.pendientes();
    if (pend.length) return pend;
    const plan = this.planServidor();
    if (!plan) return [{ regla: 'PLAN', severidad: 'PENDIENTE', titulo: this.validando() ? 'Validando…' : this.errorServidor() || 'Sin validar', tabla: '—', porQue: 'El servidor valida el borrador completo.' }];
    // Las acciones del diagnóstico llevan a pantallas de registros que aún no existen: en el asistente se resuelve en sus pasos.
    return [...this.erroresCampo(), ...plan.hallazgos.map((x) => ({ ...x, accion: undefined }))];
  });
  /** Se confirma solo un flujo funcional: sin pendientes, sin campos con error y sin errores de diagnóstico. */
  readonly bloqueado = computed(() => !this.planServidor() || this.validando() || this.guardando() || this.validacion().some((h) => h.severidad === 'ERROR' || h.severidad === 'PENDIENTE'));

  constructor() {
    this.restaurar();
    // Cada cambio del borrador se re-valida en el servidor (con espera) y se guarda en el navegador.
    effect(() => {
      const sol = this.solicitud();
      this.guardarBorrador();
      clearTimeout(this.temporizador);
      this.planServidor.set(null);
      if (this.pendientes().length || this.resultado()) return;
      this.temporizador = setTimeout(() => void this.validar(sol), 500);
    });
  }

  private async validar(sol: SolicitudAsistente) {
    this.validando.set(true);
    try { this.planServidor.set(await this.s.validarAsistente(sol)); this.errorServidor.set(''); }
    catch (e) { this.errorServidor.set(problemaDe(e).title ?? 'No se pudo validar'); }
    finally { this.validando.set(false); }
  }

  readonly plan = computed(() => {
    const p = this.planServidor();
    return {
      crear: (p?.operaciones ?? []).map((o) => `${o.tabla} ${o.descripcion}`),
      reutilizar: (p?.reutilizados ?? []).map((r) => `${r.tabla} ${r.clave} (${r.motivo})`),
    };
  });

  readonly estadosPasos = computed(() => {
    const v = this.validacion();
    const peor = (pred: (h: Hallazgo) => boolean, siVacio: Severidad = 'CORRECTO') => { const l = v.filter(pred); return l.length ? peorSeveridad(l) : siVacio; };
    const deRol = (rol: string) => (h: Hallazgo) => (h.regla.startsWith('CNX') || h.regla.startsWith('PROP')) && h.titulo.includes(rol);
    return [
      { n: 1, t: 'Proceso', e: peor((h) => h.regla.startsWith('PRC')) },
      { n: 2, t: 'Notificaciones', e: this.requiereCorreo() ? peor((h) => h.regla.startsWith('COR')) : 'NO_APLICA' as Severidad },
      { n: 3, t: 'Conexión origen', e: this.pendientes().some(deRol('origen')) ? 'PENDIENTE' as Severidad : this.peorSev(this.estadoCx('origen'), peor(deRol('origen'))) },
      { n: 4, t: 'Conexión destino', e: this.pendientes().some(deRol('destino')) ? 'PENDIENTE' as Severidad : this.peorSev(this.estadoCx('destino'), peor(deRol('destino'))) },
      { n: 5, t: 'Entidad ETL', e: peor((h) => h.regla.startsWith('CFG')) },
      { n: 6, t: 'Procedimientos', e: this.cfg().ejecutaProcedure ? peor((h) => h.regla.startsWith('SP')) : 'NO_APLICA' as Severidad },
    ];
  });
  private peorSev(a: string, b: Severidad): Severidad { return peorSeveridad([{ severidad: a } as Hallazgo, { severidad: b } as Hallazgo]); }

  /** "Solucionar": paso del asistente al que pertenece un hallazgo. */
  pasoDe(h: Hallazgo): number {
    if (h.regla.startsWith('PRC')) return 0;
    if (h.regla.startsWith('COR')) return 1;
    if (h.regla.startsWith('CNX') || h.regla.startsWith('PROP')) return h.titulo.includes('destino') ? 3 : 2;
    if (h.regla.startsWith('SP')) return 5;
    return 4;
  }

  // ---------- Paso 8: ejecución ----------

  readonly resultado = signal<ResultadoReplicacion | null>(null);
  readonly guardando = signal(false);
  readonly errorGuardar = signal('');

  async confirmar() {
    this.guardando.set(true); this.errorGuardar.set('');
    try {
      this.resultado.set(await this.s.ejecutarAsistente(this.solicitud()));
      this.borrarBorrador();
    } catch (e) {
      const pr = problemaDe(e);
      this.errorGuardar.set([pr.title, ...(pr.detalles ?? [])].filter(Boolean).join(' · '));
      await this.validar(this.solicitud()); // otro administrador pudo ganar la carrera: se marca el campo
    } finally { this.guardando.set(false); }
  }

  reiniciarEntidad() {
    // Conserva el proceso (ya existe) y empieza otra entidad.
    const r = this.resultado();
    const idProceso = r?.creados.find((c) => c.tabla === 'etl_proceso')?.id ?? this.idProceso();
    this.resultado.set(null);
    if (idProceso) { this.modoProceso.set('seleccionar'); this.idProceso.set(idProceso); this.correos.set([]); }
    for (const rol of ['origen', 'destino'] as const) {
      const id = r?.creados.find((c) => c.tabla === 'etl_conexion' && c.ref === (rol === 'origen' ? '$cx1' : '$cx2'))?.id;
      if (id) this.paso(rol).set({ ...nuevaConexion(), id });
    }
    this.cfg.update((c) => ({ ...c, claveEntidad: '', objetoDestino: '', ordenEjecucion: (c.ordenEjecucion ?? 0) + 1 }));
    this.procs.set([]);
  }

  cancelar() {
    this.borrarBorrador();
    this.modoProceso.set('crear'); this.idProceso.set(null);
    this.proc.set({ clave: '', nombre: '', descripcion: '', activo: true, enviarCorreo: false, enviarCorreoDiario: false });
    this.correos.set([]); this.origen.set(nuevaConexion()); this.destino.set(nuevaConexion());
    this.cfg.set({ tipoCarga: 'FULL', tipoTarea: 'EXTRACCION', activo: true, batchSize: 50000, ordenEjecucion: 1 });
    this.procs.set([]); this.resultado.set(null);
  }

  // ---------- Borrador en el navegador (no en la BD) ----------

  private guardarBorrador() {
    try {
      localStorage.setItem(BORRADOR, JSON.stringify({ modo: this.modoProceso(), idProceso: this.idProceso(), proc: this.proc(), correos: this.correos(),
        origen: this.origen(), destino: this.destino(), cfg: this.cfg(), procs: this.procs() }));
    } catch { /* sin almacenamiento: no pasa nada */ }
  }
  private borrarBorrador() { try { localStorage.removeItem(BORRADOR); } catch { /* */ } }
  private restaurar() {
    try {
      const b = JSON.parse(localStorage.getItem(BORRADOR) ?? 'null');
      if (!b) return;
      this.modoProceso.set(b.modo); this.idProceso.set(b.idProceso); this.proc.set(b.proc); this.correos.set(b.correos);
      this.origen.set(b.origen); this.destino.set(b.destino); this.cfg.set(b.cfg); this.procs.set(b.procs);
      this.restaurado.set(true);
    } catch { /* borrador ilegible: se ignora */ }
  }
  readonly restaurado = signal(false);
  readonly idProcesoResultado = computed(() => this.resultado()?.creados.find((c) => c.tabla === 'etl_proceso')?.id ?? this.idProceso());
}
