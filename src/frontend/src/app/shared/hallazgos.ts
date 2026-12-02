import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { Hallazgo, Severidad } from '../core/models/control.models';
import { Estado } from './estado';

const ORDEN: Severidad[] = ['ERROR', 'ADVERTENCIA', 'PENDIENTE', 'CORRECTO', 'NO_APLICA'];

/** Visor de diagnóstico: qué falta, en qué tabla, por qué, alternativas y botón "Solucionar". */
@Component({
  selector: 'app-hallazgos',
  imports: [RouterLink, MatIconModule, MatButtonModule, Estado],
  template: `
    <div class="totales">
      @for (s of orden; track s) {
        @if (conteo()[s]) { <app-estado [valor]="s" /> <span class="n">{{ conteo()[s] }}</span> }
      }
    </div>
    <ul class="lista">
      @for (h of ordenados(); track $index) {
        <li [class]="h.severidad">
          <div class="cab">
            <app-estado [valor]="h.severidad" />
            <strong>{{ h.titulo }}</strong>
            <span class="spacer"></span>
            <span class="regla mono">{{ h.regla }} · {{ h.tabla }}</span>
          </div>
          @if (h.severidad !== 'CORRECTO' && h.severidad !== 'NO_APLICA' || detalle()) {
            <div class="cuerpo">
              <span class="muted">{{ h.porQue }}</span>
              @if (h.alternativas?.length) {
                <div class="alts">Alternativas: {{ h.alternativas!.join(' · ') }}</div>
              }
            </div>
          }
          @if (h.accion && h.severidad !== 'CORRECTO') {
            <a mat-stroked-button class="fix" [routerLink]="h.accion.ruta"><mat-icon>build</mat-icon>{{ h.accion.etiqueta }}</a>
          }
        </li>
      }
    </ul>`,
  styles: `
    .totales { display: flex; gap: 6px; align-items: center; margin-bottom: 10px; flex-wrap: wrap; }
    .n { font-weight: 700; margin-right: 10px; }
    .lista { list-style: none; padding: 0; margin: 0; display: grid; gap: 8px; }
    li { border: 1px solid var(--line); border-left: 4px solid var(--na); border-radius: 10px; padding: 10px 12px; background: var(--surface); }
    li.ERROR { border-left-color: var(--err); }
    li.ADVERTENCIA { border-left-color: var(--warn); }
    li.PENDIENTE { border-left-color: var(--pend); }
    li.CORRECTO { border-left-color: var(--ok); }
    .cab { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; }
    .regla { color: var(--muted); font-size: 11.5px; }
    .cuerpo { margin: 6px 0 0 2px; font-size: 13px; }
    .alts { margin-top: 4px; font-size: 12.5px; }
    .fix { margin-top: 8px; }
  `,
})
export class Hallazgos {
  readonly hallazgos = input.required<Hallazgo[]>();
  readonly detalle = input(false);
  readonly orden = ORDEN;
  readonly ordenados = computed(() => [...this.hallazgos()].sort((a, b) => ORDEN.indexOf(a.severidad) - ORDEN.indexOf(b.severidad)));
  readonly conteo = computed(() => this.hallazgos().reduce((acc, h) => ({ ...acc, [h.severidad]: (acc[h.severidad] ?? 0) + 1 }), {} as Record<string, number>));
}

export function peorSeveridad(h: Hallazgo[]): Severidad {
  for (const s of ORDEN) if (h.some((x) => x.severidad === s)) return s;
  return 'NO_APLICA';
}
