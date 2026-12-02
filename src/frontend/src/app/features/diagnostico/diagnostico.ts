import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatExpansionModule } from '@angular/material/expansion';
import { ControlStore } from '../../core/data/control-store.service';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Hallazgos, peorSeveridad } from '../../shared/hallazgos';

@Component({
  selector: 'app-diagnostico',
  imports: [RouterLink, MatButtonModule, MatIconModule, MatSelectModule, MatFormFieldModule, MatExpansionModule, Encabezado, Estado, Hallazgos],
  template: `
    <app-encabezado titulo="Diagnóstico de dependencias" subtitulo="Verifica que cada configuración sea funcional: proceso, conexiones, propiedades, correos y procedimientos.">
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="f">
        <mat-label>Proceso</mat-label>
        <mat-select [value]="proceso()" (valueChange)="proceso.set($event)">
          <mat-option [value]="0">Todos los procesos</mat-option>
          @for (p of s.procesos(); track p.idProceso) { <mat-option [value]="p.idProceso">{{ p.claveProceso }}</mat-option> }
        </mat-select>
      </mat-form-field>
    </app-encabezado>

    <div class="resumen">
      @for (r of resumen(); track r.sev) {
        <div class="card r"><app-estado [valor]="r.sev" /><div class="n">{{ r.n }}</div><div class="muted">configuraciones</div></div>
      }
    </div>

    <mat-accordion multi>
      @for (d of items(); track d.c.idConfiguracion) {
        <mat-expansion-panel [expanded]="d.c.idConfiguracion === abierta()">
          <mat-expansion-panel-header>
            <mat-panel-title><app-estado [valor]="d.peor" />&nbsp;<span class="mono">{{ d.c.claveEntidad }}</span></mat-panel-title>
            <mat-panel-description>{{ s.proceso(d.c.idProceso)?.claveProceso }} · {{ d.errores }} error(es), {{ d.adv }} advertencia(s)</mat-panel-description>
          </mat-expansion-panel-header>
          <div class="row acc">
            <a mat-stroked-button [routerLink]="['/configuracion/configuraciones', d.c.idConfiguracion]"><mat-icon>edit</mat-icon> Abrir configuración</a>
            <a mat-stroked-button routerLink="/flujos" [queryParams]="{ proceso: d.c.idProceso }"><mat-icon>hub</mat-icon> Ver en el flujo</a>
          </div>
          <app-hallazgos [hallazgos]="d.h" />
        </mat-expansion-panel>
      }
    </mat-accordion>`,
  styles: `
    .f { width: 240px; }
    .resumen { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 12px; margin-bottom: 16px; }
    .r .n { font-size: 26px; font-weight: 700; margin-top: 8px; }
    .acc { margin-bottom: 12px; }
  `,
})
export class Diagnostico {
  readonly s = inject(ControlStore);
  readonly abierta = signal(Number(inject(ActivatedRoute).snapshot.queryParamMap.get('configuracion')) || 0);
  readonly proceso = signal(0);
  readonly items = computed(() => this.s.configuraciones()
    .filter((c) => !this.proceso() || c.idProceso === this.proceso())
    .map((c) => {
      const h = this.s.diagnosticarConfiguracion(c);
      return { c, h, peor: peorSeveridad(h), errores: h.filter((x) => x.severidad === 'ERROR').length, adv: h.filter((x) => x.severidad === 'ADVERTENCIA').length };
    })
    .sort((a, b) => b.errores - a.errores || b.adv - a.adv));
  readonly resumen = computed(() => (['CORRECTO', 'ADVERTENCIA', 'ERROR'] as const).map((sev) => ({ sev, n: this.items().filter((i) => i.peor === sev).length })));
}
