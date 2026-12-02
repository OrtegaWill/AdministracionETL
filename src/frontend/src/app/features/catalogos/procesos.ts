import { Component, computed, inject } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { DemoStore } from '../../core/data/demo-store.service';
import { Proceso } from '../../core/models/control.models';
import { Columna, Tabla } from '../../shared/tabla';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Hallazgos } from '../../shared/hallazgos';
import { Confirmar } from '../../shared/confirmar';

@Component({
  selector: 'app-procesos',
  imports: [RouterLink, MatButtonModule, MatIconModule, Tabla, Encabezado, Estado, Hallazgos],
  styleUrl: './panel.scss',
  template: `
    <app-encabezado titulo="Procesos" subtitulo="etl_proceso · pipelines que agrupan las configuraciones ETL.">
      <a mat-flat-button routerLink="/asistente"><mat-icon>add</mat-icon> Nuevo proceso</a>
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
            <button mat-stroked-button><mat-icon>edit</mat-icon> Editar</button>
            <a mat-stroked-button routerLink="/replicacion" [queryParams]="{ tabla: 'proceso', id: p.idProceso }"><mat-icon>content_copy</mat-icon> Replicar</a>
            <a mat-stroked-button routerLink="/flujos" [queryParams]="{ proceso: p.idProceso }"><mat-icon>hub</mat-icon> Ver flujo</a>
            <button mat-stroked-button (click)="alternar(p)"><mat-icon>{{ p.activo ? 'pause' : 'play_arrow' }}</mat-icon> {{ p.activo ? 'Desactivar' : 'Activar' }}</button>
          </div>
          <dl class="kv">
            <dt>Estado</dt><dd><app-estado [valor]="p.activo" /></dd>
            <dt>Envía correo</dt><dd>{{ p.enviarCorreo ? 'Sí' : 'No' }} · diario: {{ p.enviarCorreoDiario ? 'Sí' : 'No' }}</dd>
            <dt>Descripción</dt><dd>{{ p.descripcion || '—' }}</dd>
          </dl>
          <h3 class="section-title"><mat-icon>mail</mat-icon> Destinatarios ({{ correos().length }})</h3>
          <table class="mini"><tbody>
            @for (c of correos(); track c.idProcesoCorreo) {
              <tr><td><span class="chip">{{ c.tipo }}</span></td><td>{{ c.correo }}</td><td><app-estado [valor]="c.activo" /></td></tr>
            } @empty { <tr><td class="muted">Sin destinatarios</td></tr> }
          </tbody></table>
          <button mat-button><mat-icon>add</mat-icon> Agregar destinatario</button>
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
})
export class Procesos {
  readonly s = inject(DemoStore);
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
    } }).afterClosed().subscribe((ok) => {
      if (!ok) return;
      this.s.procesos.update((l) => l.map((x) => (x.idProceso === p.idProceso ? { ...x, activo: !x.activo } : x)));
      this.snack.open('Cambio aplicado solo en memoria (prototipo)', 'OK', { duration: 3000 });
    });
  }
}
