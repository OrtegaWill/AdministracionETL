import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ControlStore } from '../../core/data/control-store.service';
import { Proceso, ProcesoCorreo, TipoCorreo } from '../../core/models/control.models';
import { ProcesoForm } from './proceso-form';
import { Columna, Tabla } from '../../shared/tabla';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Hallazgos } from '../../shared/hallazgos';
import { Confirmar } from '../../shared/confirmar';

@Component({
  selector: 'app-procesos',
  imports: [RouterLink, FormsModule, MatButtonModule, MatIconModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatTooltipModule, Tabla, Encabezado, Estado, Hallazgos],
  styleUrl: './panel.scss',
  template: `
    <app-encabezado titulo="Procesos" subtitulo="etl_proceso · pipelines que agrupan las configuraciones ETL.">
      <button mat-stroked-button (click)="editar()"><mat-icon>add</mat-icon> Proceso sin configuraciones</button>
      <a mat-flat-button routerLink="/asistente"><mat-icon>auto_fix_high</mat-icon> Nuevo con el asistente</a>
    </app-encabezado>
    <div class="layout" [class.con-panel]="sel()">
      <app-tabla [datos]="s.procesos()" [columnas]="columnas" [seleccionada]="sel()" (seleccionar)="abrir($event)" />
      @if (sel(); as p) {
        <aside class="panel card">
          <div class="row">
            <div><div class="mono muted">#{{ p.idProceso }}</div><h2>{{ p.claveProceso }}</h2><div class="muted">{{ p.nombre }}</div></div>
            <span class="spacer"></span>
            <button mat-icon-button (click)="cerrar()" aria-label="Cerrar"><mat-icon>close</mat-icon></button>
          </div>
          <div class="acciones">
            <button mat-stroked-button (click)="editar(p)"><mat-icon>edit</mat-icon> Editar</button>
            <a mat-stroked-button routerLink="/replicacion" [queryParams]="{ tabla: 'proceso', id: p.idProceso }"><mat-icon>content_copy</mat-icon> Replicar</a>
            <a mat-stroked-button routerLink="/flujos" [queryParams]="{ proceso: p.idProceso }"><mat-icon>hub</mat-icon> Ver flujo</a>
            <button mat-stroked-button (click)="alternar(p)"><mat-icon>{{ p.activo ? 'pause' : 'play_arrow' }}</mat-icon> {{ p.activo ? 'Desactivar' : 'Activar' }}</button>
            <button mat-icon-button (click)="eliminar(p)" matTooltip="Eliminar"><mat-icon>delete</mat-icon></button>
          </div>
          <dl class="kv">
            <dt>Estado</dt><dd><app-estado [valor]="p.activo" /></dd>
            <dt>Envía correo</dt><dd>{{ p.enviarCorreo ? 'Sí' : 'No' }} · diario: {{ p.enviarCorreoDiario ? 'Sí' : 'No' }}</dd>
            <dt>Descripción</dt><dd>{{ p.descripcion || '—' }}</dd>
          </dl>
          <h3 class="section-title"><mat-icon>mail</mat-icon> Destinatarios ({{ correos().length }})</h3>
          <table class="mini"><tbody>
            @for (c of correos(); track c.idProcesoCorreo) {
              <tr><td><span class="chip">{{ c.tipo }}</span></td><td>{{ c.correo }}</td><td><app-estado [valor]="c.activo" /></td>
                <td class="acc"><button mat-icon-button (click)="alternarCorreo(c)" [matTooltip]="c.activo ? 'Desactivar' : 'Activar'"><mat-icon>{{ c.activo ? 'toggle_on' : 'toggle_off' }}</mat-icon></button>
                  <button mat-icon-button (click)="eliminarCorreo(c)" matTooltip="Eliminar"><mat-icon>delete</mat-icon></button></td></tr>
            } @empty { <tr><td class="muted">Sin destinatarios</td></tr> }
          </tbody></table>
          <div class="nuevo-correo">
            <mat-form-field appearance="outline" subscriptSizing="dynamic" class="tipo"><mat-label>Tipo</mat-label>
              <mat-select [(ngModel)]="tipoNuevo">@for (t of tipos; track t) { <mat-option [value]="t">{{ t }}</mat-option> }</mat-select></mat-form-field>
            <mat-form-field appearance="outline" subscriptSizing="dynamic" class="correo"><mat-label>Correo</mat-label><input matInput [(ngModel)]="correoNuevo" (keydown.enter)="agregarCorreo(p)" /></mat-form-field>
            <button mat-stroked-button (click)="agregarCorreo(p)" [disabled]="!correoNuevo.trim()"><mat-icon>add</mat-icon> Agregar</button>
          </div>
          <h3 class="section-title"><mat-icon>view_list</mat-icon> Configuraciones ({{ configs().length }})</h3>
          <table class="mini"><tbody>
            @for (c of configs(); track c.idConfiguracion) {
              <tr><td class="mono">{{ c.ordenEjecucion }}</td><td><a [routerLink]="['/configuracion/configuraciones', c.idConfiguracion]">{{ c.claveEntidad }}</a></td><td>{{ c.tipoCarga }}</td><td><app-estado [valor]="c.activo" /></td></tr>
            }
          </tbody></table>
          <h3 class="section-title"><mat-icon>health_and_safety</mat-icon> Diagnóstico del proceso</h3>
          <app-hallazgos [hallazgos]="diag()" />
        </aside>
      }
    </div>`,
  styles: `.nuevo-correo { display: flex; gap: 8px; align-items: center; margin: 8px 0; .tipo { width: 96px; } .correo { flex: 1; } } td.acc { white-space: nowrap; text-align: right; }`,
})
export class Procesos {
  readonly s = inject(ControlStore);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);
  readonly columnas: Columna<Proceso>[] = [
    { clave: 'clave', titulo: 'Clave', valor: (p) => p.claveProceso, tipo: 'mono' },
    { clave: 'nombre', titulo: 'Nombre', valor: (p) => p.nombre },
    { clave: 'cfg', titulo: 'Configuraciones', valor: (p) => this.s.configuracionesDe(p.idProceso).length, tipo: 'numero' },
    { clave: 'cor', titulo: 'Correos', valor: (p) => this.s.correosDe(p.idProceso).length, tipo: 'numero' },
    { clave: 'envio', titulo: 'Envía correo', valor: (p) => (p.enviarCorreo || p.enviarCorreoDiario ? 'Sí' : 'No') },
    { clave: 'activo', titulo: 'Estado', valor: (p) => p.activo, tipo: 'estado' },
  ];
  readonly sel = computed(() => { const id = Number(this.params()?.get('id')); return id ? this.s.proceso(id) ?? null : null; });
  readonly correos = computed(() => (this.sel() ? this.s.correosDe(this.sel()!.idProceso) : []));
  readonly configs = computed(() => (this.sel() ? this.s.configuracionesDe(this.sel()!.idProceso) : []));
  readonly diag = computed(() => (this.sel() ? this.s.diagnosticarProceso(this.sel()!) : []));
  abrir(p: Proceso) { this.router.navigate(['/catalogos/procesos', p.idProceso]); }
  cerrar() { this.router.navigate(['/catalogos/procesos']); }
  alternar(p: Proceso) {
    const activas = this.s.configuracionesDe(p.idProceso).filter((c) => c.activo);
    this.dialog.open(Confirmar, { width: '520px', data: {
      titulo: `${p.activo ? 'Desactivar' : 'Activar'} ${p.claveProceso}`,
      mensaje: p.activo ? 'El motor dejará de ejecutar este proceso.' : 'El proceso volverá a ejecutarse.',
      consecuencias: p.activo ? activas.map((c) => `${c.claveEntidad} no se ejecutará`) : [],
      boton: p.activo ? 'Desactivar' : 'Activar', peligro: p.activo,
    } }).afterClosed().subscribe(async (ok) => {
      if (!ok) return;
      try {
        await this.s.cambiarActivo('procesos', p.idProceso, !p.activo, p.version);
        this.snack.open(`${p.claveProceso} ${p.activo ? 'desactivado' : 'activado'}`, 'OK');
      } catch { /* aviso del interceptor */ }
    });
  }

  readonly tipos: TipoCorreo[] = ['TO', 'CC', 'BCC'];
  tipoNuevo: TipoCorreo = 'TO';
  correoNuevo = '';
  readonly ocupado = signal(false);

  editar(p?: Proceso) {
    this.dialog.open(ProcesoForm, { width: '640px', data: p ?? null }).afterClosed()
      .subscribe((ok) => ok && this.snack.open(p ? `${p.claveProceso} actualizado` : 'Proceso creado', 'OK'));
  }

  async agregarCorreo(p: Proceso) {
    if (!this.correoNuevo.trim()) return;
    try {
      await this.s.agregarCorreo(p.idProceso, this.correoNuevo.trim(), this.tipoNuevo);
      this.correoNuevo = '';
    } catch { /* aviso del interceptor */ }
  }
  async alternarCorreo(c: ProcesoCorreo) { try { await this.s.alternarCorreo(c); } catch { /* aviso */ } }
  eliminarCorreo(c: ProcesoCorreo) {
    this.dialog.open(Confirmar, { width: '460px', data: { titulo: 'Eliminar destinatario', mensaje: `${c.tipo} ${c.correo} dejará de recibir notificaciones de este proceso.`, boton: 'Eliminar', peligro: true } })
      .afterClosed().subscribe(async (ok) => { if (ok) try { await this.s.eliminarCorreo(c.idProcesoCorreo); } catch { /* aviso */ } });
  }

  async eliminar(p: Proceso) {
    let impacto;
    try { impacto = await this.s.impacto('procesos', p.idProceso); } catch { return; }
    const bloqueado = !impacto.puedeEliminar;
    this.dialog.open(Confirmar, { width: '520px', data: bloqueado
      ? { titulo: 'No se puede eliminar', mensaje: impacto.motivoNoEliminar, consecuencias: [...impacto.usos.map((u) => `Configuración ${u.claveEntidad}`), ...impacto.dependientes], boton: 'Entendido' }
      : { titulo: `Eliminar ${p.claveProceso}`, mensaje: 'Se eliminará físicamente el proceso.', boton: 'Eliminar', peligro: true },
    }).afterClosed().subscribe(async (ok) => {
      if (!ok || bloqueado) return;
      try { await this.s.eliminar('procesos', p.idProceso); this.snack.open(`${p.claveProceso} eliminado`, 'OK'); this.cerrar(); } catch { /* aviso */ }
    });
  }
}
