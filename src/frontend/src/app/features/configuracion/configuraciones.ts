import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTabsModule } from '@angular/material/tabs';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatDialog } from '@angular/material/dialog';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Confirmar } from '../../shared/confirmar';
import { ProcedimientoForm } from './procedimiento-form';
import { ControlStore } from '../../core/data/control-store.service';
import { Configuracion, ConfiguracionProcedure } from '../../core/models/control.models';
import { Columna, Tabla } from '../../shared/tabla';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Hallazgos, peorSeveridad } from '../../shared/hallazgos';
import { ConfigForm } from './config-form';

@Component({
  selector: 'app-configuraciones',
  imports: [Tabla, Encabezado, MatButtonModule, MatIconModule, RouterLink],
  template: `
    <app-encabezado titulo="Configuraciones" subtitulo="etl_configuracion · cada tarea de extracción o transformación de un proceso.">
      <a mat-flat-button routerLink="/asistente"><mat-icon>add</mat-icon> Nueva configuración</a>
    </app-encabezado>
    <app-tabla [datos]="s.configuraciones()" [columnas]="columnas" (seleccionar)="abrir($event)" />`,
})
export class Configuraciones {
  readonly s = inject(ControlStore);
  private readonly router = inject(Router);
  readonly columnas: Columna<Configuracion>[] = [
    { clave: 'proc', titulo: 'Proceso', valor: (c) => this.s.proceso(c.idProceso)?.claveProceso, tipo: 'mono' },
    { clave: 'orden', titulo: 'Orden', valor: (c) => c.ordenEjecucion, tipo: 'numero' },
    { clave: 'clave', titulo: 'Clave de entidad', valor: (c) => c.claveEntidad, tipo: 'mono' },
    { clave: 'origen', titulo: 'Origen', valor: (c) => this.s.conexion(c.idConexionOrigen)?.claveConexion },
    { clave: 'destino', titulo: 'Destino', valor: (c) => `${c.esquemaDestino ?? ''}.${c.objetoDestino}` },
    { clave: 'carga', titulo: 'Carga', valor: (c) => c.tipoCarga },
    { clave: 'diag', titulo: 'Diagnóstico', valor: (c) => peorSeveridad(this.s.diagnosticarConfiguracion(c)), tipo: 'estado' },
    { clave: 'activo', titulo: 'Estado', valor: (c) => c.activo, tipo: 'estado' },
  ];
  abrir(c: Configuracion) { this.router.navigate(['/configuracion/configuraciones', c.idConfiguracion]); }
}

@Component({
  selector: 'app-configuracion-detalle',
  imports: [RouterLink, MatButtonModule, MatIconModule, MatTabsModule, MatTooltipModule, Encabezado, Estado, Hallazgos, ConfigForm],
  template: `
    @if (c(); as c) {
      <app-encabezado [titulo]="c.claveEntidad" [subtitulo]="(proceso()?.claveProceso ?? '') + ' · configuración #' + c.idConfiguracion">
        <a mat-stroked-button routerLink="/replicacion" [queryParams]="{ tabla: 'configuracion', id: c.idConfiguracion }"><mat-icon>content_copy</mat-icon> Replicar</a>
        <a mat-stroked-button routerLink="/flujos" [queryParams]="{ proceso: c.idProceso }"><mat-icon>hub</mat-icon> Flujo</a>
        <button mat-stroked-button (click)="alternar(c)"><mat-icon>{{ c.activo ? 'pause' : 'play_arrow' }}</mat-icon> {{ c.activo ? 'Desactivar' : 'Activar' }}</button>
        <button mat-icon-button (click)="eliminar(c)" matTooltip="Eliminar"><mat-icon>delete</mat-icon></button>
        <button mat-flat-button (click)="guardar(c)" [disabled]="guardando()"><mat-icon>save</mat-icon> Guardar</button>
      </app-encabezado>
      <div class="dos">
        <div class="card">
          <mat-tab-group animationDuration="0">
            <mat-tab label="Configuración"><div class="tab">@for (v of [c.version]; track v) { <app-config-form [inicial]="c" (cambio)="cambios = $event" /> }</div></mat-tab>
            <mat-tab [label]="'Procedimientos (' + procs().length + ')'">
              <div class="tab">
                @for (p of procs(); track p.idConfiguracionProcedure) {
                  <div class="proc">
                    <div class="row"><span class="chip brand">#{{ p.ordenEjecucion }}</span><strong class="mono">{{ p.objetoEjecucion }}</strong><span class="spacer"></span><app-estado [valor]="p.activo" />
                      <button mat-icon-button (click)="editarProc(c.idConfiguracion, p)" matTooltip="Editar"><mat-icon>edit</mat-icon></button>
                      <button mat-icon-button (click)="alternarProc(p)" [matTooltip]="p.activo ? 'Desactivar' : 'Activar'"><mat-icon>{{ p.activo ? 'toggle_on' : 'toggle_off' }}</mat-icon></button>
                      <button mat-icon-button (click)="eliminarProc(p)" matTooltip="Eliminar"><mat-icon>delete</mat-icon></button></div>
                    <div class="muted">Conexión: {{ s.conexion(p.idConexion)?.claveConexion }} · {{ p.observaciones }}</div>
                    <pre class="mono">{{ json(p.parametrosEjecucion) }}</pre>
                  </div>
                } @empty { <p class="muted">Sin procedimientos asociados.</p> }
                <button mat-stroked-button (click)="editarProc(c.idConfiguracion)"><mat-icon>add</mat-icon> Agregar procedimiento</button>
              </div>
            </mat-tab>
          </mat-tab-group>
        </div>
        <div class="card diag">
          <h2>Diagnóstico</h2>
          <p class="muted">¿Esta configuración es funcional, no solo válida para la BD?</p>
          <app-hallazgos [hallazgos]="diag()" />
        </div>
      </div>
    }`,
  styles: `
    .dos { display: grid; grid-template-columns: minmax(0, 1.4fr) minmax(0, 1fr); gap: 16px; align-items: start; }
    @media (max-width: 1100px) { .dos { grid-template-columns: 1fr; } }
    .tab { padding: 16px 4px; }
    .diag { position: sticky; top: 72px; }
    .proc { border: 1px solid var(--line); border-radius: 10px; padding: 10px 12px; margin-bottom: 10px; }
    pre { background: #f4f7f9; padding: 8px 10px; border-radius: 8px; margin: 8px 0 0; white-space: pre-wrap; }
  `,
})
export class ConfiguracionDetalle {
  readonly s = inject(ControlStore);
  private readonly snack = inject(MatSnackBar);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);
  readonly guardando = signal(false);
  cambios: Partial<Configuracion> | null = null;
  readonly c = computed(() => this.s.configuracion(Number(this.params()?.get('id'))));
  readonly proceso = computed(() => (this.c() ? this.s.proceso(this.c()!.idProceso) : undefined));
  readonly procs = computed(() => (this.c() ? this.s.procedimientosDe(this.c()!.idConfiguracion) : []));
  readonly diag = computed(() => (this.c() ? this.s.diagnosticarConfiguracion(this.c()!) : []));
  json(v: unknown) { return JSON.stringify(v, null, 2); }
  async guardar(c: Configuracion) {
    if (!this.cambios) { this.snack.open('No hay cambios que guardar', 'OK'); return; }
    this.guardando.set(true);
    try {
      await this.s.guardarConfiguracion(this.cambios, c);
      this.cambios = null;
      this.snack.open(`${c.claveEntidad} guardada`, 'OK');
    } catch { /* aviso del interceptor (409 si otro administrador la modificó) */ } finally { this.guardando.set(false); }
  }

  alternar(c: Configuracion) {
    this.dialog.open(Confirmar, { width: '480px', data: {
      titulo: `${c.activo ? 'Desactivar' : 'Activar'} ${c.claveEntidad}`,
      mensaje: c.activo ? 'El motor dejará de ejecutar esta configuración.' : 'El motor volverá a ejecutarla en la siguiente corrida del proceso.',
      boton: c.activo ? 'Desactivar' : 'Activar', peligro: c.activo,
    } }).afterClosed().subscribe(async (ok) => { if (ok) try { await this.s.cambiarActivo('configuraciones', c.idConfiguracion, !c.activo, c.version); } catch { /* aviso */ } });
  }

  async eliminar(c: Configuracion) {
    let impacto;
    try { impacto = await this.s.impacto('configuraciones', c.idConfiguracion); } catch { return; }
    const bloqueado = !impacto.puedeEliminar;
    this.dialog.open(Confirmar, { width: '520px', data: bloqueado
      ? { titulo: 'No se puede eliminar', mensaje: impacto.motivoNoEliminar, consecuencias: impacto.dependientes, boton: 'Entendido' }
      : { titulo: `Eliminar ${c.claveEntidad}`, mensaje: 'Se eliminará físicamente la configuración.',
          consecuencias: impacto.dependientes.length ? impacto.dependientes.map((d) => `${d} se borrará en cascada (ON DELETE CASCADE)`) : [], boton: 'Eliminar', peligro: true },
    }).afterClosed().subscribe(async (ok) => {
      if (!ok || bloqueado) return;
      try {
        await this.s.eliminar('configuraciones', c.idConfiguracion);
        this.snack.open(`${c.claveEntidad} eliminada`, 'OK');
        this.router.navigate(['/configuracion/configuraciones']);
      } catch { /* aviso */ }
    });
  }

  editarProc(idConfiguracion: number, p?: ConfiguracionProcedure) {
    this.dialog.open(ProcedimientoForm, { width: '640px', data: { idConfiguracion, original: p ?? null } });
  }
  async alternarProc(p: ConfiguracionProcedure) {
    try {
      await this.s.cambiarActivo('procedimientos', p.idConfiguracionProcedure, !p.activo, p.version);
    } catch { /* aviso */ }
  }
  eliminarProc(p: ConfiguracionProcedure) {
    this.dialog.open(Confirmar, { width: '460px', data: { titulo: 'Eliminar procedimiento', mensaje: `${p.objetoEjecucion} (orden ${p.ordenEjecucion}) dejará de ejecutarse después de esta configuración.`, boton: 'Eliminar', peligro: true } })
      .afterClosed().subscribe(async (ok) => { if (ok) try { await this.s.eliminarProcedimiento(p.idConfiguracionProcedure); } catch { /* aviso */ } });
  }
}
