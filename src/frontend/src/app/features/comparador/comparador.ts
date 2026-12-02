import { Component, computed, inject, signal } from '@angular/core';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatIconModule } from '@angular/material/icon';
import { ControlStore } from '../../core/data/control-store.service';
import { Configuracion } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';

const CAMPOS: { k: keyof Configuracion; l: string }[] = [
  { k: 'idProceso', l: 'Proceso' }, { k: 'claveEntidad', l: 'Clave de entidad' }, { k: 'ordenEjecucion', l: 'Orden' }, { k: 'activo', l: 'Activo' },
  { k: 'idConexionOrigen', l: 'Conexión origen' }, { k: 'esquemaOrigen', l: 'Esquema origen' }, { k: 'objetoOrigen', l: 'Objeto origen' }, { k: 'queryOrigen', l: 'Query origen' },
  { k: 'idConexionDestino', l: 'Conexión destino' }, { k: 'esquemaDestino', l: 'Esquema destino' }, { k: 'objetoDestino', l: 'Objeto destino' },
  { k: 'tipoCarga', l: 'Tipo de carga' }, { k: 'preTruncate', l: 'Pre-truncate' }, { k: 'batchSize', l: 'Batch size' }, { k: 'expresionDelta', l: 'Expresión delta' },
  { k: 'ejecutaProcedure', l: 'Ejecuta procedure' }, { k: 'tipoTarea', l: 'Tipo de tarea' }, { k: 'autoCrearDestino', l: 'Auto crear destino' },
];

/** Comparador de configuraciones (Mejoras.md): campos, conexiones, propiedades y procedimientos. */
@Component({
  selector: 'app-comparador',
  imports: [MatSelectModule, MatFormFieldModule, MatSlideToggleModule, MatIconModule, Encabezado],
  template: `
    <app-encabezado titulo="Comparador de configuraciones" subtitulo="Diferencias campo a campo, incluidas las propiedades de sus conexiones y sus procedimientos." />
    <div class="card">
      <div class="row">
        <mat-form-field appearance="outline" subscriptSizing="dynamic" class="sel"><mat-label>Configuración A</mat-label>
          <mat-select [value]="a()" (valueChange)="a.set($event)">@for (c of s.configuraciones(); track c.idConfiguracion) { <mat-option [value]="c.idConfiguracion">{{ s.proceso(c.idProceso)?.claveProceso }} / {{ c.claveEntidad }}</mat-option> }</mat-select></mat-form-field>
        <mat-icon>compare_arrows</mat-icon>
        <mat-form-field appearance="outline" subscriptSizing="dynamic" class="sel"><mat-label>Configuración B</mat-label>
          <mat-select [value]="b()" (valueChange)="b.set($event)">@for (c of s.configuraciones(); track c.idConfiguracion) { <mat-option [value]="c.idConfiguracion">{{ s.proceso(c.idProceso)?.claveProceso }} / {{ c.claveEntidad }}</mat-option> }</mat-select></mat-form-field>
        <span class="spacer"></span>
        <mat-slide-toggle [checked]="soloDif()" (change)="soloDif.set($event.checked)">Solo diferencias</mat-slide-toggle>
      </div>
      <p class="muted nota">En esta versión se compara dentro de la misma base. La comparación entre ambientes queda para después (D7).</p>
      <table class="cmp">
        <thead><tr><th>Campo</th><th>A</th><th>B</th></tr></thead>
        <tbody>
          @for (f of filas(); track f.l) {
            <tr [class.dif]="f.dif"><td>{{ f.l }}</td><td class="mono">{{ f.a }}</td><td class="mono">{{ f.b }}</td></tr>
          }
        </tbody>
      </table>
    </div>`,
  styles: `
    .sel { width: 360px; max-width: 100%; }
    .nota { margin: 10px 0; }
    .cmp { width: 100%; border-collapse: collapse; font-size: 13px; }
    .cmp th { text-align: left; font-size: 12px; color: var(--muted); padding: 6px; border-bottom: 1px solid var(--line); }
    .cmp td { padding: 7px 6px; border-bottom: 1px solid var(--line); overflow-wrap: anywhere; }
    .cmp td:first-child { width: 220px; color: var(--ink-2); font-weight: 500; }
    tr.dif td:not(:first-child) { background: var(--warn-soft); }
    tr.sec td { background: #f4f7f9; font-weight: 600; }
  `,
})
export class Comparador {
  readonly s = inject(ControlStore);
  readonly a = signal(1);
  readonly b = signal(2);
  readonly soloDif = signal(false);

  private fmt(k: keyof Configuracion, v: unknown) {
    if (k === 'idProceso') return this.s.proceso(v as number)?.claveProceso ?? '—';
    if (k === 'idConexionOrigen' || k === 'idConexionDestino') return this.s.conexion(v as number)?.claveConexion ?? '—';
    if (typeof v === 'boolean') return v ? 'Sí' : 'No';
    return v === null || v === undefined || v === '' ? '—' : String(v);
  }

  readonly filas = computed(() => {
    const A = this.s.configuracion(this.a()); const B = this.s.configuracion(this.b());
    if (!A || !B) return [];
    const filas = CAMPOS.map(({ k, l }) => { const a = this.fmt(k, A[k]); const b = this.fmt(k, B[k]); return { l, a, b, dif: a !== b }; });
    const props = (c: Configuracion, rol: 'idConexionOrigen' | 'idConexionDestino') =>
      Object.fromEntries(this.s.propiedadesDe(c[rol]).map((p) => [p.nombrePropiedad, p.valorPropiedad ?? '']));
    for (const rol of ['idConexionOrigen', 'idConexionDestino'] as const) {
      const pa = props(A, rol); const pb = props(B, rol);
      for (const n of new Set([...Object.keys(pa), ...Object.keys(pb)])) {
        const a = pa[n] ?? '(no existe)'; const b = pb[n] ?? '(no existe)';
        filas.push({ l: `${rol === 'idConexionOrigen' ? 'Origen' : 'Destino'} · ${n}`, a, b, dif: a !== b });
      }
    }
    const procs = (c: Configuracion) => this.s.procedimientosDe(c.idConfiguracion).map((p) => `#${p.ordenEjecucion} ${p.objetoEjecucion} ${JSON.stringify(p.parametrosEjecucion)}`).join('\n') || '(ninguno)';
    filas.push({ l: 'Procedimientos', a: procs(A), b: procs(B), dif: procs(A) !== procs(B) });
    return this.soloDif() ? filas.filter((f) => f.dif) : filas;
  });
}
