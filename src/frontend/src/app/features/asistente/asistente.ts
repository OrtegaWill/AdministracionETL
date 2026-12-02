import { Component, computed, inject, signal } from '@angular/core';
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
import { Configuracion, Hallazgo, TipoCorreo } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Hallazgos, peorSeveridad } from '../../shared/hallazgos';
import { ConfigForm } from '../configuracion/config-form';

type Modo = 'seleccionar' | 'replicar' | 'crear';
interface PasoConexion { modo: Modo; id: number | null; clave: string; nombre: string; tipo: string; props: Record<string, string>; }
interface CorreoNuevo { correo: string; tipo: TipoCorreo; activo: boolean; }
interface ProcesoForm { clave: string; nombre: string; descripcion: string; activo: boolean; enviarCorreo: boolean; enviarCorreoDiario: boolean; }
interface ProcNuevo { orden: number; idConexion: number | null; objeto: string; parametros: string; activo: boolean; observaciones: string; }

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const nuevaConexion = (): PasoConexion => ({ modo: 'seleccionar', id: null, clave: '', nombre: '', tipo: 'POSTGRESQL', props: {} });

/** PROTOTIPO del asistente de 8 pasos (documentacion/06). Arma un plan; nada se guarda hasta confirmar. */
@Component({
  selector: 'app-asistente',
  imports: [FormsModule, RouterLink, MatStepperModule, MatButtonModule, MatButtonToggleModule, MatIconModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatSlideToggleModule, MatCheckboxModule, Encabezado, Estado, Hallazgos, ConfigForm],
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
  readonly resultado = signal<string[] | null>(null);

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
    const sp = this.procs().length === 0
      ? { orden: 1, idConexion: this.destino().id, objeto: 'control.sp_sync_tabla', parametros: JSON.stringify({ p_tabla_landing: `${c.esquemaDestino ?? 'landing'}.${c.objetoDestino ?? ''}`, p_tabla_staging: `staging.${c.objetoDestino ?? ''}`, p_pk: '' }, null, 2), activo: true, observaciones: '' }
      : { orden: this.procs().length + 1, idConexion: this.destino().id, objeto: '', parametros: '{}', activo: true, observaciones: '' };
    this.procs.update((l) => [...l, sp]);
  }
  setProcCampo(i: number, k: keyof ProcNuevo, v: unknown) { this.procs.update((l) => l.map((p, j) => (j === i ? { ...p, [k]: v } : p))); }
  quitarProc(i: number) { this.procs.update((l) => l.filter((_, j) => j !== i)); }
  jsonValido(t: string) { try { const v = JSON.parse(t); return typeof v === 'object' && v !== null && !Array.isArray(v); } catch { return false; } }
  ordenRepetido(i: number) { const o = this.procs()[i].orden; return this.procs().some((p, j) => j !== i && p.orden === o); }

  // ---------- Paso 7 ----------
  readonly validacion = computed<Hallazgo[]>(() => {
    const h: Hallazgo[] = [];
    const cfg = this.cfg();
    // Proceso
    if (this.modoProceso() === 'seleccionar') {
      const p = this.procesoSel();
      if (!p) h.push({ regla: 'PRC-001', severidad: 'PENDIENTE', titulo: 'Selecciona un proceso', tabla: 'etl_proceso', porQue: 'Paso 1.' });
      else h.push(...this.s.diagnosticarProceso(p));
    } else {
      const p = this.proc();
      if (!p.clave || !p.nombre) h.push({ regla: 'PRC-003', severidad: 'PENDIENTE', titulo: 'Faltan clave o nombre del proceso', tabla: 'etl_proceso', porQue: 'Son obligatorios.' });
      else if (this.procesoExistente()) h.push({ regla: 'PRC-003', severidad: 'ERROR', titulo: `Ya existe el proceso ${p.clave}`, tabla: 'etl_proceso', porQue: 'clave_proceso es UNIQUE. Selecciónalo en lugar de duplicarlo.' });
      else h.push({ regla: 'PRC-003', severidad: 'CORRECTO', titulo: `Proceso nuevo ${p.clave}`, tabla: 'etl_proceso', porQue: 'Clave disponible.' });
      if (this.requiereCorreo()) {
        const activos = this.correos().filter((c) => c.activo && this.correoValido(c));
        h.push(activos.length ? { regla: 'COR-001', severidad: 'CORRECTO', titulo: `${activos.length} destinatario(s)`, tabla: 'etl_proceso_correo', porQue: 'Requerido por las banderas de correo.' }
          : { regla: 'COR-001', severidad: 'ADVERTENCIA', titulo: 'El proceso envía correo pero no tendrá destinatarios', tabla: 'etl_proceso_correo', porQue: 'Agrega destinatarios en el paso 2 (D8: no bloquea).' });
      } else h.push({ regla: 'COR-006', severidad: 'NO_APLICA', titulo: 'Notificaciones', tabla: 'etl_proceso_correo', porQue: 'Sin banderas de correo.' });
    }
    for (const c of this.correos()) if (!this.correoValido(c)) h.push({ regla: 'COR-003', severidad: 'ERROR', titulo: `Correo inválido: "${c.correo}"`, tabla: 'etl_proceso_correo', porQue: 'Corrige en el paso 2.' });
    // Conexiones
    for (const rol of ['origen', 'destino'] as const) {
      const e = this.estadoCx(rol);
      const p = this.paso(rol)();
      const nombre = p.modo === 'seleccionar' ? this.s.conexion(p.id ?? 0)?.claveConexion : p.clave;
      h.push({ regla: 'CNX/PROP', severidad: e as Hallazgo['severidad'], titulo: `Conexión de ${rol}: ${nombre || 'sin definir'} (${p.modo === 'seleccionar' ? 'reutilizada' : 'nueva'})`, tabla: 'etl_conexion', porQue: e === 'CORRECTO' ? 'Activa y con propiedades requeridas.' : `Revisa el paso ${rol === 'origen' ? 3 : 4}: ${this.faltantes(rol).join(', ') || 'clave duplicada, inactiva o sin seleccionar'}.` });
    }
    // Configuración
    if (!cfg.claveEntidad || !cfg.objetoDestino) h.push({ regla: 'CFG-002', severidad: 'PENDIENTE', titulo: 'Faltan clave de entidad u objeto destino', tabla: 'etl_configuracion', porQue: 'Paso 5.' });
    else if (this.modoProceso() === 'seleccionar' && this.s.configuracionesDe(this.idProceso() ?? 0).some((c) => c.claveEntidad === cfg.claveEntidad)) h.push({ regla: 'CFG-001', severidad: 'ERROR', titulo: `${cfg.claveEntidad} ya existe en el proceso`, tabla: 'etl_configuracion', porQue: 'UNIQUE (id_proceso, clave_entidad).' });
    else h.push({ regla: 'CFG-001', severidad: 'CORRECTO', titulo: `Entidad ${cfg.claveEntidad}`, tabla: 'etl_configuracion', porQue: 'Clave disponible en el proceso.' });
    if ((cfg.tipoCarga === 'DELTA' || cfg.tipoCarga === 'INCREMENTAL') && !cfg.expresionDelta) h.push({ regla: 'CFG-010', severidad: 'ADVERTENCIA', titulo: `Carga ${cfg.tipoCarga} sin expresión delta`, tabla: 'etl_configuracion', porQue: 'Paso 5.' });
    // Procedimientos
    if (cfg.ejecutaProcedure) {
      const activos = this.procs().filter((p) => p.activo);
      if (!activos.length) h.push({ regla: 'SP-001', severidad: 'ERROR', titulo: 'ejecuta_procedure activo sin procedimientos', tabla: 'etl_configuracion_procedure', porQue: 'Paso 6.' });
      this.procs().forEach((p, i) => {
        if (!this.jsonValido(p.parametros)) h.push({ regla: 'SP-005', severidad: 'ERROR', titulo: `Parámetros JSON inválidos (#${p.orden})`, tabla: 'etl_configuracion_procedure', porQue: 'Deben ser un objeto JSON.' });
        if (this.ordenRepetido(i)) h.push({ regla: 'SP-003', severidad: 'ERROR', titulo: `Orden ${p.orden} repetido`, tabla: 'etl_configuracion_procedure', porQue: 'UNIQUE (id_configuracion, orden_ejecucion).' });
        if (!p.objeto) h.push({ regla: 'SP-001', severidad: 'PENDIENTE', titulo: `Procedimiento #${p.orden} sin objeto`, tabla: 'etl_configuracion_procedure', porQue: 'Paso 6.' });
      });
      if (activos.length && !h.some((x) => x.regla.startsWith('SP') && x.severidad !== 'CORRECTO')) h.push({ regla: 'SP-001', severidad: 'CORRECTO', titulo: `${activos.length} procedimiento(s)`, tabla: 'etl_configuracion_procedure', porQue: 'Orden y parámetros válidos.' });
    } else h.push({ regla: 'SP-001', severidad: 'NO_APLICA', titulo: 'Procedimientos', tabla: 'etl_configuracion_procedure', porQue: 'La configuración no ejecuta procedimientos.' });
    return h;
  });
  readonly bloqueado = computed(() => this.validacion().some((h) => h.severidad === 'ERROR' || h.severidad === 'PENDIENTE'));

  readonly plan = computed(() => {
    const crear: string[] = []; const reutilizar: string[] = [];
    if (this.modoProceso() === 'seleccionar') { if (this.procesoSel()) reutilizar.push(`etl_proceso ${this.procesoSel()!.claveProceso}`); }
    else if (this.proc().clave) crear.push(`etl_proceso ${this.proc().clave}`);
    for (const c of this.correos()) crear.push(`etl_proceso_correo ${c.tipo} ${c.correo}`);
    for (const rol of ['origen', 'destino'] as const) {
      const p = this.paso(rol)();
      if (p.modo === 'seleccionar') {
        if (!p.id) continue;
        reutilizar.push(`etl_conexion ${this.s.conexion(p.id ?? 0)?.claveConexion ?? '?'} (${rol})`);
        for (const [k, v] of Object.entries(p.props)) if (v) crear.push(`etl_conexion_propiedad ${k} (faltante en ${rol})`);
      } else {
        crear.push(`etl_conexion ${p.clave} (${rol})`);
        for (const [k, v] of Object.entries(p.props)) if (v) crear.push(`etl_conexion_propiedad ${k} → ${p.clave}`);
      }
    }
    if (this.cfg().claveEntidad) crear.push(`etl_configuracion ${this.cfg().claveEntidad}`);
    if (this.cfg().ejecutaProcedure) for (const p of this.procs()) crear.push(`etl_configuracion_procedure #${p.orden} ${p.objeto}`);
    return { crear, reutilizar };
  });

  readonly estadosPasos = computed(() => {
    const v = this.validacion();
    const peor = (pred: (h: Hallazgo) => boolean) => peorSeveridad(v.filter(pred));
    return [
      { n: 1, t: 'Proceso', e: peor((h) => h.regla.startsWith('PRC')) },
      { n: 2, t: 'Notificaciones', e: this.requiereCorreo() ? peor((h) => h.regla.startsWith('COR')) : 'NO_APLICA' },
      { n: 3, t: 'Conexión origen', e: this.estadoCx('origen') },
      { n: 4, t: 'Conexión destino', e: this.estadoCx('destino') },
      { n: 5, t: 'Entidad ETL', e: peor((h) => h.regla.startsWith('CFG')) },
      { n: 6, t: 'Procedimientos', e: this.cfg().ejecutaProcedure ? peor((h) => h.regla.startsWith('SP')) : 'NO_APLICA' },
    ];
  });

  confirmar() {
    let id = 1000;
    this.resultado.set([...this.plan().crear.map((x) => `${x} → id ${id++}`), ...this.plan().reutilizar.map((x) => `${x} (reutilizado)`)]);
  }
  reiniciarEntidad() {
    this.resultado.set(null);
    this.cfg.update((c) => ({ ...c, claveEntidad: '', objetoDestino: '', ordenEjecucion: (c.ordenEjecucion ?? 0) + 1 }));
    this.procs.set([]);
  }
}
