import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatButtonModule } from '@angular/material/button';
import { ControlStore } from '../../core/data/control-store.service';
import { ConfiguracionProcedure } from '../../core/models/control.models';

export interface DatosProcedimientoForm { idConfiguracion: number; original: ConfiguracionProcedure | null; }

/** Alta/edición de etl_configuracion_procedure. parametros_ejecucion se valida como objeto JSON (SP-005). */
@Component({
  selector: 'app-procedimiento-form',
  imports: [ReactiveFormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatSlideToggleModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ d.original ? 'Editar procedimiento' : 'Agregar procedimiento' }}</h2>
    <mat-dialog-content [formGroup]="f">
      <div class="form-grid">
        <mat-form-field appearance="outline"><mat-label>Orden de ejecución</mat-label><input matInput type="number" formControlName="ordenEjecucion" />
          <mat-hint>Único dentro de la configuración</mat-hint></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Conexión donde se ejecuta</mat-label>
          <mat-select formControlName="idConexion">
            @for (c of s.conexiones(); track c.idConexion) { <mat-option [value]="c.idConexion">{{ c.claveConexion }} · {{ c.tipoConexion }}{{ c.activo ? '' : ' (inactiva)' }}</mat-option> }
          </mat-select></mat-form-field>
        <mat-form-field appearance="outline" class="full"><mat-label>Objeto de ejecución</mat-label><input matInput class="mono" formControlName="objetoEjecucion" maxlength="200" />
          <mat-hint>Ej. control.sp_sync_tabla</mat-hint></mat-form-field>
        <mat-form-field appearance="outline" class="full"><mat-label>Parámetros (JSON)</mat-label>
          <textarea matInput rows="5" class="mono" formControlName="parametrosEjecucion"></textarea>
          @if (errorJson()) { <mat-hint class="err">{{ errorJson() }}</mat-hint> }
          @else if (esSync()) { <mat-hint>sp_sync_tabla espera p_tabla_landing, p_tabla_staging y p_pk</mat-hint> }</mat-form-field>
        <mat-form-field appearance="outline" class="full"><mat-label>Observaciones</mat-label><input matInput formControlName="observaciones" maxlength="500" /></mat-form-field>
        <mat-slide-toggle formControlName="activo">Activo</mat-slide-toggle>
      </div>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button mat-dialog-close>Cancelar</button>
      <button mat-flat-button [disabled]="f.invalid || !!errorJson() || guardando()" (click)="guardar()">Guardar</button>
    </mat-dialog-actions>`,
  styles: `.err { color: var(--err); }`,
})
export class ProcedimientoForm {
  readonly s = inject(ControlStore);
  private readonly ref = inject(MatDialogRef<ProcedimientoForm>);
  readonly d = inject<DatosProcedimientoForm>(MAT_DIALOG_DATA);
  readonly guardando = signal(false);
  private readonly siguiente = Math.max(0, ...this.s.procedimientosDe(this.d.idConfiguracion).map((p) => p.ordenEjecucion)) + 1;
  readonly f = inject(FormBuilder).nonNullable.group({
    ordenEjecucion: [this.d.original?.ordenEjecucion ?? this.siguiente, Validators.required],
    idConexion: [this.d.original?.idConexion ?? 0, Validators.min(1)],
    objetoEjecucion: [this.d.original?.objetoEjecucion ?? '', [Validators.required, Validators.maxLength(200)]],
    parametrosEjecucion: [this.d.original?.parametrosEjecucion ? JSON.stringify(this.d.original.parametrosEjecucion, null, 2) : ''],
    observaciones: [this.d.original?.observaciones ?? ''],
    activo: [this.d.original?.activo ?? true],
  });
  private readonly v = toSignal(this.f.valueChanges, { initialValue: this.f.getRawValue() });
  readonly esSync = computed(() => this.v().objetoEjecucion === 'control.sp_sync_tabla');
  readonly errorJson = computed(() => {
    const t = this.v().parametrosEjecucion?.trim();
    if (!t) return '';
    try { const o = JSON.parse(t); return o && typeof o === 'object' && !Array.isArray(o) ? '' : 'Debe ser un objeto JSON (SP-005)'; }
    catch (e) { return 'JSON inválido: ' + (e as Error).message; }
  });

  async guardar() {
    this.guardando.set(true);
    const v = this.f.getRawValue();
    try {
      await this.s.guardarProcedimiento(this.d.idConfiguracion, { ...v, parametrosEjecucion: v.parametrosEjecucion.trim() || null }, this.d.original ?? undefined);
      this.ref.close(true);
    } catch { /* aviso del interceptor */ } finally { this.guardando.set(false); }
  }
}
