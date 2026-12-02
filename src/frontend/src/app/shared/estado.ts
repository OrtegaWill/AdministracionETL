import { Component, computed, input } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { Severidad } from '../core/models/control.models';

/** Chip de estado para activo/inactivo, estados de ejecución y severidades de diagnóstico. */
@Component({
  selector: 'app-estado',
  imports: [MatIconModule],
  template: `<span class="chip" [class]="'chip ' + info().clase"><mat-icon>{{ info().icono }}</mat-icon>{{ info().texto }}</span>`,
})
export class Estado {
  readonly valor = input.required<string | boolean | Severidad | null | undefined>();
  readonly info = computed(() => {
    const v = this.valor();
    if (v === true) return { clase: 'ok', icono: 'check_circle', texto: 'Activo' };
    if (v === false) return { clase: '', icono: 'pause_circle', texto: 'Inactivo' };
    switch (v) {
      case 'OK': case 'ENVIADO': case 'CORRECTO': return { clase: 'ok', icono: 'check_circle', texto: v === 'CORRECTO' ? 'Correcto' : v };
      case 'ERROR': return { clase: 'err', icono: 'error', texto: 'Error' };
      case 'ADVERTENCIA': return { clase: 'warn', icono: 'warning', texto: 'Advertencia' };
      case 'PENDIENTE': return { clase: 'pend', icono: 'schedule', texto: 'Pendiente' };
      case 'EN_PROCESO': return { clase: 'pend', icono: 'progress_activity', texto: 'En proceso' };
      case 'NO_APLICA': return { clase: '', icono: 'remove_circle_outline', texto: 'No aplica' };
      default: return { clase: '', icono: 'circle', texto: String(v ?? '—') };
    }
  });
}
