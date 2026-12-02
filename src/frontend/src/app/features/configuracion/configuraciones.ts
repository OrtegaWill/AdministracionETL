import { Component, computed, inject } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTabsModule } from '@angular/material/tabs';
import { MatSnackBar } from '@angular/material/snack-bar';
import { DemoStore } from '../../core/data/demo-store.service';
import { Configuracion } from '../../core/models/control.models';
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
  readonly s = inject(DemoStore);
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
  imports: [RouterLink, MatButtonModule, MatIconModule, MatTabsModule, Encabezado, Estado, Hallazgos, ConfigForm],
  template: `
    @if (c(); as c) {
      <app-encabezado [titulo]="c.claveEntidad" [subtitulo]="(proceso()?.claveProceso ?? '') + ' · configuración #' + c.idConfiguracion">
        <a mat-stroked-button routerLink="/replicacion" [queryParams]="{ tabla: 'configuracion', id: c.idConfiguracion }"><mat-icon>content_copy</mat-icon> Replicar</a>
        <a mat-stroked-button routerLink="/flujos" [queryParams]="{ proceso: c.idProceso }"><mat-icon>hub</mat-icon> Flujo</a>
        <button mat-flat-button (click)="guardar()"><mat-icon>save</mat-icon> Guardar</button>
      </app-encabezado>
      <div class="dos">
        <div class="card">
          <mat-tab-group animationDuration="0">
            <mat-tab label="Configuración"><div class="tab"><app-config-form [inicial]="c" /></div></mat-tab>
            <mat-tab [label]="'Procedimientos (' + procs().length + ')'">
              <div class="tab">
                @for (p of procs(); track p.idConfiguracionProcedure) {
                  <div class="proc">
                    <div class="row"><span class="chip brand">#{{ p.ordenEjecucion }}</span><strong class="mono">{{ p.objetoEjecucion }}</strong><span class="spacer"></span><app-estado [valor]="p.activo" /></div>
                    <div class="muted">Conexión: {{ s.conexion(p.idConexion)?.claveConexion }} · {{ p.observaciones }}</div>
                    <pre class="mono">{{ json(p.parametrosEjecucion) }}</pre>
                  </div>
                } @empty { <p class="muted">Sin procedimientos asociados.</p> }
                <button mat-stroked-button><mat-icon>add</mat-icon> Agregar procedimiento</button>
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
  readonly s = inject(DemoStore);
  private readonly snack = inject(MatSnackBar);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);
  readonly c = computed(() => this.s.configuracion(Number(this.params()?.get('id'))));
  readonly proceso = computed(() => (this.c() ? this.s.proceso(this.c()!.idProceso) : undefined));
  readonly procs = computed(() => (this.c() ? this.s.procedimientosDe(this.c()!.idConfiguracion) : []));
  readonly diag = computed(() => (this.c() ? this.s.diagnosticarConfiguracion(this.c()!) : []));
  json(v: unknown) { return JSON.stringify(v, null, 2); }
  guardar() { this.snack.open('Prototipo: en la Fase 3 guarda con control de concurrencia (xmin) y registra en la bitácora.', 'OK', { duration: 4000 }); }
}
