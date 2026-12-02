import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { ControlStore } from '../../core/data/control-store.service';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, MatIconModule, MatButtonModule, Encabezado, Estado],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.scss',
})
export class Dashboard {
  readonly s = inject(ControlStore);
  readonly r = this.s.resumen;

  readonly tarjetas = computed(() => {
    const r = this.r();
    return [
      { icono: 'cable', titulo: 'Conexiones', valor: r.conexiones, detalle: `${r.conexionesActivas} activas · ${r.conexiones - r.conexionesActivas} inactivas`, ruta: '/catalogos/conexiones', tono: 'brand' },
      { icono: 'account_tree', titulo: 'Procesos', valor: r.procesos, detalle: `${r.procesosActivos} activos`, ruta: '/catalogos/procesos', tono: 'pend' },
      { icono: 'view_list', titulo: 'Configuraciones', valor: r.configuraciones, detalle: `${r.configuracionesActivas} activas · ${r.configuraciones - r.configuracionesActivas} inactivas`, ruta: '/configuracion/configuraciones', tono: 'brand' },
      { icono: 'play_circle', titulo: 'Ejecuciones recientes', valor: r.ejecucionesOk + r.ejecucionesError, detalle: `${r.ejecucionesOk} OK · ${r.ejecucionesError} con error`, ruta: '/monitoreo', tono: r.ejecucionesError ? 'err' : 'ok' },
    ];
  });

  readonly salud = computed(() => {
    const r = this.r();
    const total = r.configuraciones || 1;
    const err = r.configuracionesConErrores.length;
    const adv = r.configuracionesConAdvertencias.length;
    return { ok: total - err - adv, adv, err, total, pOk: ((total - err - adv) / total) * 100, pAdv: (adv / total) * 100, pErr: (err / total) * 100 };
  });

  readonly ultimas = computed(() => [...this.s.ejecuciones()].sort((a, b) => b.fechaInicio.localeCompare(a.fechaInicio)).slice(0, 5));

  nombreProceso(id: number) { return this.s.proceso(id)?.claveProceso ?? `#${id}`; }
  fecha(v: string) { return new Date(v).toLocaleString('es-MX', { dateStyle: 'short', timeStyle: 'short' }); }
  duracion(a: string, b?: string | null) { return b ? `${Math.round((+new Date(b) - +new Date(a)) / 60000)} min` : '—'; }
}
