import { Component, OnInit, inject, input, output } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatIconModule } from '@angular/material/icon';
import { ControlStore } from '../../core/data/control-store.service';
import { Configuracion, TIPOS_CARGA, TIPOS_TAREA } from '../../core/models/control.models';

/** Formulario dinámico de etl_configuracion. Se reutiliza en edición y en el paso 5 del asistente. */
@Component({
  selector: 'app-config-form',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatSlideToggleModule, MatIconModule],
  template: `
    <form [formGroup]="f">
      <h3 class="section-title"><mat-icon>badge</mat-icon> Identificación</h3>
      <div class="form-grid">
        @if (!ocultarProceso()) {
          <mat-form-field appearance="outline"><mat-label>Proceso</mat-label>
            <mat-select formControlName="idProceso">
              @for (p of s.procesos(); track p.idProceso) { <mat-option [value]="p.idProceso">{{ p.claveProceso }} · {{ p.nombre }}</mat-option> }
            </mat-select></mat-form-field>
        }
        <mat-form-field appearance="outline"><mat-label>Clave de entidad</mat-label><input matInput formControlName="claveEntidad" maxlength="100" />
          <mat-hint>Única dentro del proceso</mat-hint></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Orden de ejecución</mat-label><input matInput type="number" formControlName="ordenEjecucion" /></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Tipo de tarea</mat-label>
          <mat-select formControlName="tipoTarea">@for (t of tiposTarea; track t) { <mat-option [value]="t">{{ t }}</mat-option> }</mat-select></mat-form-field>
        <mat-slide-toggle formControlName="activo">Activa</mat-slide-toggle>
        <mat-form-field appearance="outline" class="full"><mat-label>Descripción</mat-label><textarea matInput rows="2" formControlName="descripcion"></textarea></mat-form-field>
      </div>

      <h3 class="section-title"><mat-icon>output</mat-icon> Origen</h3>
      <div class="form-grid">
        @if (!ocultarConexiones()) {
          <mat-form-field appearance="outline"><mat-label>Conexión de origen</mat-label>
            <mat-select formControlName="idConexionOrigen">
              @for (c of s.conexiones(); track c.idConexion) { <mat-option [value]="c.idConexion" [disabled]="!c.activo">{{ c.claveConexion }} · {{ c.tipoConexion }}{{ c.activo ? '' : ' (inactiva)' }}</mat-option> }
            </mat-select></mat-form-field>
        }
        <mat-form-field appearance="outline"><mat-label>Esquema de origen</mat-label><input matInput formControlName="esquemaOrigen" /></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Objeto de origen</mat-label><input matInput formControlName="objetoOrigen" /></mat-form-field>
        <mat-form-field appearance="outline" class="full" [class.destacado]="v().tipoTarea === 'SQL_TRANSFORM'"><mat-label>Query de origen</mat-label>
          <textarea matInput rows="3" class="mono" formControlName="queryOrigen"></textarea>
          <mat-hint>Puede usar el marcador :LAST_DELTA en cargas incrementales</mat-hint></mat-form-field>
      </div>

      <h3 class="section-title"><mat-icon>input</mat-icon> Destino</h3>
      <div class="form-grid">
        @if (!ocultarConexiones()) {
          <mat-form-field appearance="outline"><mat-label>Conexión de destino</mat-label>
            <mat-select formControlName="idConexionDestino">
              @for (c of s.conexiones(); track c.idConexion) { <mat-option [value]="c.idConexion" [disabled]="!c.activo">{{ c.claveConexion }} · {{ c.tipoConexion }}</mat-option> }
            </mat-select></mat-form-field>
        }
        <mat-form-field appearance="outline"><mat-label>Esquema de destino</mat-label><input matInput formControlName="esquemaDestino" /></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Objeto de destino *</mat-label><input matInput formControlName="objetoDestino" /></mat-form-field>
        <mat-slide-toggle formControlName="autoCrearDestino">Auto crear destino</mat-slide-toggle>
      </div>

      <h3 class="section-title"><mat-icon>sync_alt</mat-icon> Carga</h3>
      <div class="form-grid">
        <mat-form-field appearance="outline"><mat-label>Tipo de carga</mat-label>
          <mat-select formControlName="tipoCarga">@for (t of tiposCarga; track t) { <mat-option [value]="t">{{ t }}</mat-option> }</mat-select></mat-form-field>
        <mat-form-field appearance="outline" [class.destacado]="esDelta()"><mat-label>Expresión delta{{ esDelta() ? ' *' : '' }}</mat-label><input matInput class="mono" formControlName="expresionDelta" />
          @if (esDelta()) { <mat-hint>Campo o expresión que filtra la carga incremental</mat-hint> }</mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Batch size</mat-label><input matInput type="number" formControlName="batchSize" /></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Núm. columnas resta</mat-label><input matInput type="number" formControlName="numColumnasResta" /><mat-hint>Sin documentar (P-2)</mat-hint></mat-form-field>
        <mat-slide-toggle formControlName="preTruncate">Pre-truncate</mat-slide-toggle>
        <mat-slide-toggle formControlName="ejecutaProcedure">Ejecuta procedimientos</mat-slide-toggle>
      </div>
      @if (v().preTruncate) {
        <div class="nota warn"><mat-icon>warning</mat-icon> Pre-truncate: el motor vaciará <span class="mono">{{ v().esquemaDestino }}.{{ v().objetoDestino }}</span> antes de cargar.{{ esDelta() ? ' En una carga incremental, revisa que sea intencional (el destino solo tendrá el último delta).' : '' }}</div>
      }
      @if (v().ejecutaProcedure) {
        <div class="nota pend"><mat-icon>functions</mat-icon> Se habilita el registro de procedimientos asociados (etl_configuracion_procedure).</div>
      }
      <mat-form-field appearance="outline" class="obs"><mat-label>Observaciones</mat-label><textarea matInput rows="2" formControlName="observaciones"></textarea></mat-form-field>
    </form>`,
  styles: `
    .destacado { --mat-form-field-outlined-outline-color: var(--brand); }
    .nota { display: flex; gap: 8px; align-items: center; border-radius: 10px; padding: 8px 12px; margin: 4px 0 12px; font-size: 13px; }
    .nota.warn { background: var(--warn-soft); color: #8a5c0c; }
    .nota.pend { background: var(--pend-soft); color: #2a5d93; }
    .obs { width: 100%; }
    mat-slide-toggle { align-self: center; margin-bottom: 18px; }
  `,
})
export class ConfigForm implements OnInit {
  readonly s = inject(ControlStore);
  readonly inicial = input<Partial<Configuracion>>({});
  readonly ocultarProceso = input(false);
  readonly ocultarConexiones = input(false);
  readonly cambio = output<Partial<Configuracion>>();
  readonly tiposCarga = TIPOS_CARGA;
  readonly tiposTarea = TIPOS_TAREA;
  readonly f = inject(FormBuilder).group({
    idProceso: [null as number | null, Validators.required],
    claveEntidad: ['', [Validators.required, Validators.maxLength(100)]],
    descripcion: [''],
    activo: [true],
    ordenEjecucion: [1, Validators.required],
    idConexionOrigen: [null as number | null, Validators.required],
    esquemaOrigen: [''], objetoOrigen: [''], queryOrigen: [''],
    idConexionDestino: [null as number | null, Validators.required],
    esquemaDestino: [''], objetoDestino: ['', Validators.required],
    tipoCarga: ['FULL' as Configuracion['tipoCarga'], Validators.required],
    preTruncate: [false], batchSize: [50000 as number | null], observaciones: [''],
    expresionDelta: [''], numColumnasResta: [null as number | null],
    ejecutaProcedure: [false], tipoTarea: ['EXTRACCION' as Configuracion['tipoTarea'], Validators.required],
    autoCrearDestino: [false],
  });
  readonly v = toSignal(this.f.valueChanges, { initialValue: this.f.getRawValue() });

  ngOnInit() {
    this.f.patchValue(this.inicial() as never);
    this.f.valueChanges.subscribe((x) => this.cambio.emit(x as Partial<Configuracion>));
  }
  esDelta() { return this.v().tipoCarga === 'DELTA' || this.v().tipoCarga === 'INCREMENTAL'; }
}
