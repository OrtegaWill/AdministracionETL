import { Component, computed, effect, inject, signal } from '@angular/core';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatIconModule } from '@angular/material/icon';
import { ControlStore } from '../../core/data/control-store.service';
import { problemaDe } from '../../core/api/api.interceptor';
import { ResultadoComparacion } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';

type Tabla = 'configuracion' | 'conexion' | 'proceso';
const ESTADO: Record<string, string> = { DIFERENTE: 'Diferente', SOLO_A: 'Solo en A', SOLO_B: 'Solo en B', IGUAL: '' };

/** Comparador (Mejoras.md). Lo calcula el backend con la misma declaración de columnas que la replicación. */
@Component({
  selector: 'app-comparador',
  imports: [MatSelectModule, MatFormFieldModule, MatSlideToggleModule, MatButtonToggleModule, MatIconModule, Encabezado],
  template: `
    <app-encabezado titulo="Comparador" subtitulo="Diferencias campo a campo, incluidas las relaciones (por su clave) y los registros hijos." />
    <div class="card">
      <mat-button-toggle-group [value]="tabla()" (change)="cambiarTabla($event.value)" class="tabla">
        <mat-button-toggle value="configuracion">Configuraciones</mat-button-toggle>
        <mat-button-toggle value="conexion">Conexiones</mat-button-toggle>
        <mat-button-toggle value="proceso">Procesos</mat-button-toggle>
      </mat-button-toggle-group>
      <div class="row">
        <mat-form-field appearance="outline" subscriptSizing="dynamic" class="sel"><mat-label>A</mat-label>
          <mat-select [value]="a()" (valueChange)="a.set($event)">@for (r of registros(); track r.id) { <mat-option [value]="r.id">{{ r.texto }}</mat-option> }</mat-select></mat-form-field>
        <mat-icon>compare_arrows</mat-icon>
        <mat-form-field appearance="outline" subscriptSizing="dynamic" class="sel"><mat-label>B</mat-label>
          <mat-select [value]="b()" (valueChange)="b.set($event)">@for (r of registros(); track r.id) { <mat-option [value]="r.id">{{ r.texto }}</mat-option> }</mat-select></mat-form-field>
        <span class="spacer"></span>
        <mat-slide-toggle [checked]="soloDif()" (change)="soloDif.set($event.checked)">Solo diferencias</mat-slide-toggle>
      </div>
      @if (res(); as r) { <p class="muted nota"><strong>{{ r.diferencias }}</strong> diferencia(s). En esta versión se compara dentro de la misma base; entre ambientes queda para después (D7).</p> }
      @if (error()) { <p class="err">{{ error() }}</p> }
      <table class="cmp">
        <thead><tr><th>Campo</th><th>A · {{ res()?.claveA }}</th><th>B · {{ res()?.claveB }}</th><th></th></tr></thead>
        <tbody>
          @for (g of grupos(); track g.seccion) {
            <tr class="sec"><td colspan="4">{{ g.seccion }}</td></tr>
            @for (f of g.filas; track $index) {
              <tr [class]="f.estado"><td>{{ f.campo }}</td><td class="mono">{{ valor(f.a, f.estado === 'SOLO_B') }}</td><td class="mono">{{ valor(f.b, f.estado === 'SOLO_A') }}</td><td class="est">{{ estado(f.estado) }}</td></tr>
            }
          }
        </tbody>
      </table>
    </div>`,
  styles: `
    .tabla { margin-bottom: 12px; }
    .sel { width: 360px; max-width: 100%; }
    .nota { margin: 10px 0; }
    .err { color: var(--err); }
    .cmp { width: 100%; border-collapse: collapse; font-size: 13px; }
    .cmp th { text-align: left; font-size: 12px; color: var(--muted); padding: 6px; border-bottom: 1px solid var(--line); }
    .cmp td { padding: 7px 6px; border-bottom: 1px solid var(--line); overflow-wrap: anywhere; white-space: pre-wrap; }
    .cmp td:first-child { width: 240px; color: var(--ink-2); font-weight: 500; }
    .cmp .est { width: 90px; font-size: 12px; color: var(--muted); }
    tr.DIFERENTE td:nth-child(2), tr.DIFERENTE td:nth-child(3) { background: var(--warn-soft); }
    tr.SOLO_A td:nth-child(2), tr.SOLO_B td:nth-child(3) { background: var(--brand-soft); }
    tr.sec td { background: #f4f7f9; font-weight: 600; }
  `,
})
export class Comparador {
  readonly s = inject(ControlStore);
  readonly tabla = signal<Tabla>('configuracion');
  readonly a = signal<number | null>(null);
  readonly b = signal<number | null>(null);
  readonly soloDif = signal(false);
  readonly res = signal<ResultadoComparacion | null>(null);
  readonly error = signal('');

  readonly registros = computed(() => {
    switch (this.tabla()) {
      case 'conexion': return this.s.conexiones().map((c) => ({ id: c.idConexion, texto: `${c.claveConexion} · ${c.tipoConexion}` }));
      case 'proceso': return this.s.procesos().map((p) => ({ id: p.idProceso, texto: p.claveProceso }));
      default: return this.s.configuraciones().map((c) => ({ id: c.idConfiguracion, texto: `${this.s.proceso(c.idProceso)?.claveProceso} / ${c.claveEntidad}` }));
    }
  });

  readonly grupos = computed(() => {
    const filas = (this.res()?.filas ?? []).filter((f) => !this.soloDif() || f.estado !== 'IGUAL');
    const g = new Map<string, typeof filas>();
    for (const f of filas) g.set(f.seccion, [...(g.get(f.seccion) ?? []), f]);
    return [...g].map(([seccion, filas]) => ({ seccion, filas }));
  });

  constructor() {
    // Selección inicial: los dos primeros registros.
    effect(() => {
      const r = this.registros();
      if (this.a() === null && r.length) { this.a.set(r[0].id); this.b.set(r[Math.min(1, r.length - 1)].id); }
    });
    effect(() => {
      const t = this.tabla(); const a = this.a(); const b = this.b();
      if (a === null || b === null) return;
      this.s.comparar(t, a, b).then((r) => { this.res.set(r); this.error.set(''); })
        .catch((e) => { this.res.set(null); this.error.set(problemaDe(e).title ?? 'No se pudo comparar'); });
    });
  }

  cambiarTabla(t: Tabla) { this.tabla.set(t); this.a.set(null); this.b.set(null); this.res.set(null); }
  estado(e: string) { return ESTADO[e] ?? e; }
  valor(v: string | null, falta: boolean) { return falta ? '(no existe)' : v === null || v === '' ? '—' : v === 'true' ? 'Sí' : v === 'false' ? 'No' : v; }
}
