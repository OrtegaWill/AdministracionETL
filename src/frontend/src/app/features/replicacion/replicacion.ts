import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatRadioModule } from '@angular/material/radio';
import { MatStepper, MatStepperModule } from '@angular/material/stepper';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ControlStore } from '../../core/data/control-store.service';
import { OperadorService } from '../../core/layout/operador.service';
import { problemaDe } from '../../core/api/api.interceptor';
import { CampoPlan, OperacionPlan, PlanReplicacion, ResultadoReplicacion } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';
import { Hallazgos } from '../../shared/hallazgos';
import { Estado } from '../../shared/estado';

type Tabla = 'conexion' | 'proceso' | 'configuracion';

const ACCION: Record<string, string> = {
  generar: 'Generar (BD)', copiar: 'Copiar', cambiar: 'Cambiar', reasignar: 'Reasignar', 'automático': 'Automático (BD)',
  vaciar: 'Vaciar', decidir: 'Decidir', revisar: 'Copiar y revisar',
};
const TABLA: Record<string, string> = {
  etl_conexion: 'Conexión', etl_conexion_propiedad: 'Propiedad', etl_proceso: 'Proceso', etl_proceso_correo: 'Destinatario',
  etl_configuracion: 'Configuración', etl_configuracion_procedure: 'Procedimiento',
};

/**
 * Motor de replicación (documentacion/05). El backend genera el plan con las políticas por columna,
 * lo valida campo a campo y con el diagnóstico, y lo ejecuta en una transacción. Aquí solo se edita.
 */
@Component({
  selector: 'app-replicacion',
  imports: [NgTemplateOutlet, RouterLink, MatButtonModule, MatIconModule, MatSelectModule, MatFormFieldModule, MatCheckboxModule, MatRadioModule, MatStepperModule,
    MatTooltipModule, MatProgressBarModule, Encabezado, Hallazgos, Estado],
  templateUrl: './replicacion.html',
  styleUrl: './replicacion.scss',
})
export class Replicacion {
  readonly s = inject(ControlStore);
  readonly operador = inject(OperadorService);
  private readonly qp = inject(ActivatedRoute).snapshot.queryParamMap;
  private readonly stepper = viewChild<MatStepper>('st');

  readonly tabla = signal<Tabla>((this.qp.get('tabla') as Tabla) ?? 'conexion');
  readonly idOrigen = signal<number | null>(Number(this.qp.get('id')) || null);
  readonly alcance = signal<string>('completo');
  readonly procesoDestino = signal<number | null>(null);
  readonly crearInactivo = signal(true);

  readonly plan = signal<PlanReplicacion | null>(null);
  readonly ocupado = signal(false);
  readonly sucio = signal(false);
  readonly error = signal('');
  readonly resultado = signal<ResultadoReplicacion | null>(null);
  private temporizador?: ReturnType<typeof setTimeout>;

  readonly registros = computed(() => {
    switch (this.tabla()) {
      case 'conexion': return this.s.conexiones().map((c) => ({ id: c.idConexion, texto: `${c.claveConexion} · ${c.tipoConexion}` }));
      case 'proceso': return this.s.procesos().map((p) => ({ id: p.idProceso, texto: `${p.claveProceso} · ${p.nombre}` }));
      default: return this.s.configuraciones().map((c) => ({ id: c.idConfiguracion, texto: `${this.s.proceso(c.idProceso)?.claveProceso} / ${c.claveEntidad}` }));
    }
  });

  readonly alcances = computed(() => ({
    conexion: [{ v: 'solo', t: 'Solo la conexión' }, { v: 'completo', t: 'Conexión + propiedades seleccionadas' }],
    proceso: [{ v: 'solo', t: 'Solo el proceso' }, { v: 'correos', t: 'Proceso + destinatarios' }, { v: 'configs', t: 'Proceso + configuraciones y sus procedimientos' }, { v: 'completo', t: 'Completo (destinatarios, configuraciones y procedimientos)' }],
    configuracion: [{ v: 'solo', t: 'Solo la configuración' }, { v: 'completo', t: 'Configuración + procedimientos' }],
  })[this.tabla()]);

  readonly principal = computed(() => this.plan()?.operaciones[0] ?? null);
  readonly hijos = computed(() => this.plan()?.operaciones.slice(1) ?? []);
  /** Operaciones que se insertarán: marcadas y con su padre incluido (igual que el backend). */
  readonly efectivas = computed(() => {
    const incluidas = new Set<string>();
    const res: OperacionPlan[] = [];
    for (const [i, o] of (this.plan()?.operaciones ?? []).entries()) {
      if ((i === 0 || o.incluir) && (!o.padreRef || incluidas.has(o.padreRef))) { incluidas.add(o.ref); res.push(o); }
    }
    return res;
  });
  readonly errores = computed(() => this.plan()?.errores ?? 0);

  constructor() {
    const t = this.qp.get('tabla');
    if (t === 'configuracion' && this.idOrigen()) this.procesoDestino.set(this.s.configuracion(this.idOrigen()!)?.idProceso ?? null);
    if (this.idOrigen()) void this.generar();
  }

  cambiarTabla(t: Tabla) { this.tabla.set(t); this.idOrigen.set(null); this.alcance.set('completo'); this.limpiar(); }
  elegir(id: number) {
    this.idOrigen.set(id);
    if (this.tabla() === 'configuracion') this.procesoDestino.set(this.s.configuracion(id)?.idProceso ?? null);
    this.limpiar();
  }
  limpiar() { this.plan.set(null); this.resultado.set(null); this.error.set(''); }

  async generar() {
    const id = this.idOrigen();
    if (!id) return;
    this.ocupado.set(true); this.error.set(''); this.resultado.set(null);
    try {
      this.plan.set(await this.s.planReplicacion({
        tabla: this.tabla(), id, alcance: this.alcance(), crearInactivo: this.crearInactivo(),
        idProcesoDestino: this.tabla() === 'configuracion' ? this.procesoDestino() : null,
      }));
      this.sucio.set(false);
      this.stepper()?.next();
    } catch (e) { this.error.set(problemaDe(e).title ?? 'No se pudo generar el plan'); }
    finally { this.ocupado.set(false); }
  }

  /** Cambios en el plan: se re-valida en el servidor con una pequeña espera. */
  private cambio() {
    this.plan.update((p) => (p ? { ...p } : p));
    this.sucio.set(true);
    clearTimeout(this.temporizador);
    this.temporizador = setTimeout(() => void this.validar(), 450);
  }

  editar(c: CampoPlan, valor: string | null) { c.propuesto = valor === '' && !c.obligatoria ? null : valor; this.cambio(); }
  alternar(o: OperacionPlan) { o.incluir = !o.incluir; this.cambio(); }

  async validar() {
    const p = this.plan();
    if (!p) return;
    clearTimeout(this.temporizador);
    this.ocupado.set(true);
    try { this.plan.set(await this.s.validarReplicacion(p)); this.sucio.set(false); this.error.set(''); }
    catch (e) { this.error.set(problemaDe(e).title ?? 'No se pudo validar'); }
    finally { this.ocupado.set(false); }
  }

  async ejecutar() {
    const p = this.plan();
    if (!p) return;
    if (this.sucio()) await this.validar();
    if (this.errores() > 0) return;
    this.ocupado.set(true); this.error.set('');
    try { this.resultado.set(await this.s.ejecutarReplicacion(this.plan()!)); }
    catch (e) {
      const pr = problemaDe(e);
      this.error.set([pr.title, ...(pr.detalles ?? [])].filter(Boolean).join(' · ') || 'No se pudo replicar');
      await this.validar(); // muestra el campo en conflicto (otro administrador ganó la carrera)
    } finally { this.ocupado.set(false); }
  }

  // ---------- Presentación ----------

  /** Opciones para reasignar una relación: registros existentes + registros nuevos del mismo plan. */
  opciones(c: CampoPlan): { v: string; t: string }[] {
    const nuevos = (this.plan()?.operaciones ?? []).filter((o) => o.tabla === c.referencia && o.incluir !== false)
      .map((o) => ({ v: o.ref, t: `${o.descripcion} (nuevo)` }));
    switch (c.referencia) {
      case 'etl_conexion': return [...nuevos, ...this.s.conexiones().map((x) => ({ v: String(x.idConexion), t: `${x.claveConexion} · ${x.tipoConexion}${x.activo ? '' : ' (inactiva)'}` }))];
      case 'etl_proceso': return [...nuevos, ...this.s.procesos().map((x) => ({ v: String(x.idProceso), t: x.claveProceso }))];
      default: return nuevos;
    }
  }
  /** Una relación hacia el padre del plan no se edita: la reasigna el motor. */
  relacionFija(o: OperacionPlan, c: CampoPlan) { return c.politica === 'Relacion' && !!o.padreRef && c.propuesto === o.padreRef; }
  visibles(o: OperacionPlan) { return o.campos.filter((c) => c.politica !== 'NuevoId' && c.politica !== 'Auditoria' && !this.relacionFija(o, c)); }
  largo(c: CampoPlan) { return c.tipo === 'Json' || ['query_origen', 'descripcion', 'observaciones'].includes(c.columna); }
  original(c: CampoPlan) { return c.originalTexto ?? c.original ?? '—'; }
  accion(a: string) { return ACCION[a] ?? a; }
  tablaTexto(t: string) { return TABLA[t] ?? t; }
  padre(o: OperacionPlan) { return this.plan()?.operaciones.find((x) => x.ref === o.padreRef); }
}
