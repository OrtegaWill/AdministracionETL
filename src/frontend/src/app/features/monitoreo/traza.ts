import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { DatePipe, DecimalPipe } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ControlStore } from '../../core/data/control-store.service';
import { problemaDe } from '../../core/api/api.interceptor';
import { TrazaEjecucion } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';

/**
 * Trazabilidad de una corrida (documentacion/03): etl_ejecucion → detalles (L2) → errores (L4),
 * checkpoints (R8), notificaciones (R9) y bloqueos por id_corrida (L6). Solo lectura.
 */
@Component({
  selector: 'app-traza',
  imports: [RouterLink, DatePipe, DecimalPipe, MatButtonModule, MatIconModule, MatTooltipModule, Encabezado, Estado],
  template: `
    <app-encabezado [titulo]="'Ejecución #' + id()" [subtitulo]="t()?.ejecucion?.claveProceso ? 'Proceso ' + t()!.ejecucion.claveProceso : 'Trazabilidad de la corrida'">
      <a mat-stroked-button routerLink="/monitoreo"><mat-icon>arrow_back</mat-icon> Monitoreo</a>
    </app-encabezado>
    @if (error()) { <div class="card err">{{ error() }}</div> }
    @if (t(); as t) {
      <div class="card cab">
        <div><span class="muted">Estado</span><app-estado [valor]="t.ejecucion.estado" /></div>
        <div><span class="muted">Corrida</span><span class="mono">{{ t.ejecucion.idCorrida }}</span></div>
        <div><span class="muted">Inicio</span>{{ t.ejecucion.fechaInicio | date: 'dd/MM/yyyy HH:mm:ss' }}</div>
        <div><span class="muted">Fin</span>{{ (t.ejecucion.fechaFin | date: 'dd/MM/yyyy HH:mm:ss') ?? 'En proceso' }}</div>
        <div><span class="muted">Duración</span>{{ duracion() }}</div>
        <div><span class="muted">Usuario · host</span>{{ t.ejecucion.usuarioEjecucion ?? '—' }} · {{ t.ejecucion.hostEjecucion ?? '—' }}</div>
        @if (t.ejecucion.observaciones) { <div class="ancho"><span class="muted">Observaciones</span>{{ t.ejecucion.observaciones }}</div> }
        <div class="ancho acciones">
          <a mat-button routerLink="/flujos" [queryParams]="{ proceso: t.ejecucion.idProceso }"><mat-icon>hub</mat-icon> Flujo del proceso</a>
        </div>
      </div>

      <h3 class="section-title"><mat-icon>view_list</mat-icon> Configuraciones ejecutadas ({{ t.detalles.length }})</h3>
      <div class="lista">
        @for (d of t.detalles; track d.idEjecucionDetalle) {
          <div class="card det" [class.mal]="d.estado === 'ERROR'">
            <div class="row">
              <app-estado [valor]="d.estado" />
              <a class="mono fuerte" [routerLink]="['/configuracion/configuraciones', d.idConfiguracion]" matTooltip="Abrir configuración">{{ d.claveEntidad ?? '#' + d.idConfiguracion }}</a>
              <span class="chip">{{ d.tipoDetalle }}</span>
              <span class="spacer"></span>
              <span class="muted">{{ d.fechaInicio | date: 'HH:mm:ss' }} → {{ (d.fechaFin | date: 'HH:mm:ss') ?? '…' }}</span>
            </div>
            <div class="numeros">
              @for (n of numeros; track n.k) { <div><span class="muted">{{ n.t }}</span><strong>{{ ($any(d)[n.k] | number) ?? '—' }}</strong></div> }
            </div>
            @if (d.mensaje || d.codigoError) { <div class="msg"><span class="mono">{{ d.codigoError }}</span> {{ d.mensaje }}</div> }
            @for (e of erroresDe(d.idEjecucionDetalle); track e.idError) {
              <div class="error">
                <div class="row"><mat-icon>error</mat-icon><strong>{{ e.origenError ?? 'Error' }}</strong><span class="mono">{{ e.codigoError }}</span><span class="spacer"></span><span class="muted">{{ e.fechaError | date: 'HH:mm:ss' }}</span></div>
                <div>{{ e.mensajeError }}</div>
                @if (e.detalleError) { <pre class="mono">{{ e.detalleError }}</pre> }
              </div>
            }
          </div>
        } @empty { <p class="muted">La corrida no registró detalles.</p> }
      </div>

      <div class="tres">
        <div class="card">
          <h3 class="section-title"><mat-icon>bookmark</mat-icon> Checkpoints ({{ t.checkpoints.length }})</h3>
          @for (c of t.checkpoints; track c.idCheckpoint) {
            <div class="item"><span class="mono">{{ c.claveEntidad }}</span> <span class="spacer"></span><span class="mono">{{ c.valorDelta ?? '(vacío)' }}</span>
              @if (c.esUltimo) { <span class="chip brand">más reciente</span> }</div>
          } @empty { <p class="muted">Sin checkpoints en esta corrida.</p> }
        </div>
        <div class="card">
          <h3 class="section-title"><mat-icon>mail</mat-icon> Notificaciones ({{ t.notificaciones.length }})</h3>
          @for (n of t.notificaciones; track n.idNotificacion) {
            <div class="item col"><div class="row"><app-estado [valor]="n.estado" /><strong>{{ n.asunto }}</strong></div>
              <span class="muted">{{ n.destinatarios }}</span>@if (n.mensajeError) { <span class="txt-err">{{ n.mensajeError }}</span> }</div>
          } @empty { <p class="muted">Sin notificaciones.</p> }
        </div>
        <div class="card">
          <h3 class="section-title"><mat-icon>lock_clock</mat-icon> Bloqueos ({{ t.bloqueos.length }})</h3>
          @for (b of t.bloqueos; track b.idBloqueo) {
            <div class="item col"><div class="row"><strong class="mono">{{ b.tablaDestino }}</strong><span class="chip">{{ b.operacion }}</span><span class="spacer"></span><span class="muted">{{ b.fechaDeteccion | date: 'HH:mm:ss' }}</span></div>
              <span class="muted">Bloqueador: {{ b.usuarioBloqueador }} · {{ b.aplicacionBloqueadora }} (PID {{ b.pidBloqueador }}, {{ b.estadoBloqueador }})</span>
              @if (b.consultaBloqueadora) { <pre class="mono">{{ b.consultaBloqueadora }}</pre> }</div>
          } @empty { <p class="muted">Sin bloqueos registrados para esta corrida.</p> }
        </div>
      </div>
    }`,
  styles: `
    .cab { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 12px 20px; margin-bottom: 16px;
      div { display: flex; flex-direction: column; gap: 4px; } .ancho { grid-column: 1 / -1; } .acciones { flex-direction: row; } }
    .lista { display: grid; gap: 10px; margin-bottom: 16px; }
    .det { padding: 12px 14px; border-left: 4px solid var(--ok); &.mal { border-left-color: var(--err); } }
    .fuerte { font-weight: 600; color: var(--ink); }
    .numeros { display: grid; grid-template-columns: repeat(auto-fill, minmax(120px, 1fr)); gap: 8px; margin: 10px 0 4px;
      div { display: flex; flex-direction: column; font-size: 13px; } strong { font-variant-numeric: tabular-nums; } }
    .msg { font-size: 13px; margin-top: 6px; }
    .error { background: var(--err-soft); border-radius: 8px; padding: 8px 10px; margin-top: 8px; font-size: 13px; mat-icon { color: var(--err); font-size: 18px; height: 18px; width: 18px; } }
    pre { white-space: pre-wrap; background: #f4f7f9; padding: 6px 8px; border-radius: 6px; margin: 6px 0 0; font-size: 12px; }
    .tres { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; @media (max-width: 1100px) { grid-template-columns: 1fr; } }
    .item { display: flex; gap: 8px; align-items: center; padding: 6px 0; border-bottom: 1px solid var(--line); font-size: 13px; &.col { flex-direction: column; align-items: flex-start; } }
    .txt-err, .err { color: var(--err); }
  `,
})
export class Traza {
  private readonly s = inject(ControlStore);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);
  readonly id = computed(() => Number(this.params()?.get('id')));
  readonly t = signal<TrazaEjecucion | null>(null);
  readonly error = signal('');
  readonly numeros = [
    { k: 'registrosLeidos', t: 'Leídos' }, { k: 'registrosInsertados', t: 'Insertados' }, { k: 'registrosActualizados', t: 'Actualizados' },
    { k: 'registrosSinCambios', t: 'Sin cambios' }, { k: 'registrosOmitidos', t: 'Omitidos' }, { k: 'registrosError', t: 'Con error' },
    { k: 'filasAfectadas', t: 'Filas afectadas' }, { k: 'duracionMin', t: 'Duración (ms)' },
  ];

  constructor() {
    effect(() => {
      const id = this.id();
      if (!id) return;
      this.s.traza(id).then((t) => { this.t.set(t); this.error.set(''); })
        .catch((e) => { this.t.set(null); this.error.set(problemaDe(e).title ?? 'No se pudo cargar la ejecución'); });
    });
  }

  erroresDe(idDetalle: number) { return this.t()?.errores.filter((e) => e.idEjecucionDetalle === idDetalle) ?? []; }

  readonly duracion = computed(() => {
    const e = this.t()?.ejecucion;
    if (!e?.fechaFin) return '—';
    const ms = new Date(e.fechaFin).getTime() - new Date(e.fechaInicio).getTime();
    const s = Math.round(ms / 1000);
    return s < 60 ? `${s} s` : `${Math.floor(s / 60)} min ${s % 60} s`;
  });
}
