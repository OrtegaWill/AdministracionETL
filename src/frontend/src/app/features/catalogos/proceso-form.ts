import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatButtonModule } from '@angular/material/button';
import { ControlStore } from '../../core/data/control-store.service';
import { Proceso } from '../../core/models/control.models';

/** Edición de etl_proceso. Los procesos nuevos se crean desde el asistente (o aquí, sin configuraciones). */
@Component({
  selector: 'app-proceso-form',
  imports: [ReactiveFormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatSlideToggleModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ original ? 'Editar ' + original.claveProceso : 'Nuevo proceso' }}</h2>
    <mat-dialog-content [formGroup]="f">
      <div class="form-grid">
        <mat-form-field appearance="outline"><mat-label>Clave del proceso</mat-label><input matInput formControlName="claveProceso" maxlength="50" /><mat-hint>Única · máx. 50</mat-hint></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Nombre</mat-label><input matInput formControlName="nombre" maxlength="200" /></mat-form-field>
        <mat-form-field appearance="outline" class="full"><mat-label>Descripción</mat-label><textarea matInput rows="2" formControlName="descripcion"></textarea></mat-form-field>
        <mat-slide-toggle formControlName="activo">Activo</mat-slide-toggle>
        <mat-slide-toggle formControlName="enviarCorreo">Enviar correo</mat-slide-toggle>
        <mat-slide-toggle formControlName="enviarCorreoDiario">Enviar correo diario</mat-slide-toggle>
      </div>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button mat-dialog-close>Cancelar</button>
      <button mat-flat-button [disabled]="f.invalid || guardando()" (click)="guardar()">Guardar</button>
    </mat-dialog-actions>`,
  styles: `mat-slide-toggle { margin-bottom: 12px; }`,
})
export class ProcesoForm {
  private readonly s = inject(ControlStore);
  private readonly ref = inject(MatDialogRef<ProcesoForm>);
  readonly original = inject<Proceso | null>(MAT_DIALOG_DATA);
  readonly guardando = signal(false);
  readonly f = inject(FormBuilder).nonNullable.group({
    claveProceso: [this.original?.claveProceso ?? '', [Validators.required, Validators.maxLength(50)]],
    nombre: [this.original?.nombre ?? '', [Validators.required, Validators.maxLength(200)]],
    descripcion: [this.original?.descripcion ?? ''],
    activo: [this.original?.activo ?? true],
    enviarCorreo: [this.original?.enviarCorreo ?? false],
    enviarCorreoDiario: [this.original?.enviarCorreoDiario ?? false],
  });

  async guardar() {
    this.guardando.set(true);
    try {
      await this.s.guardarProceso(this.f.getRawValue(), this.original ?? undefined);
      this.ref.close(true);
    } catch { /* aviso del interceptor */ } finally { this.guardando.set(false); }
  }
}
