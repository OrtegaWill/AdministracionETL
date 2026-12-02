import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { ControlStore } from '../../core/data/control-store.service';
import { Checkpoint } from '../../core/models/control.models';

/** Segunda confirmación de D5: nuevo valor_delta y la clave de la entidad escrita a mano. */
@Component({
  selector: 'app-checkpoint-dialog',
  imports: [FormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>Nuevo valor de la marca de agua</h2>
    <mat-dialog-content>
      <p class="muted">Valor actual: <span class="mono">{{ d.checkpoint.valorDelta ?? '(vacío)' }}</span></p>
      <mat-form-field appearance="outline" class="w"><mat-label>Nuevo valor_delta</mat-label><input matInput class="mono" [(ngModel)]="valor" maxlength="1000" /></mat-form-field>
      <mat-form-field appearance="outline" class="w"><mat-label>Escribe {{ d.claveEntidad }} para confirmar</mat-label><input matInput class="mono" [(ngModel)]="confirmacion" autocomplete="off" /></mat-form-field>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button mat-dialog-close>Cancelar</button>
      <button mat-flat-button class="danger" [disabled]="confirmacion !== d.claveEntidad || guardando()" (click)="guardar()">Guardar checkpoint</button>
    </mat-dialog-actions>`,
  styles: `.w { width: 100%; }`,
})
export class CheckpointDialog {
  private readonly s = inject(ControlStore);
  private readonly ref = inject(MatDialogRef<CheckpointDialog>);
  readonly d = inject<{ checkpoint: Checkpoint; claveEntidad: string }>(MAT_DIALOG_DATA);
  valor = this.d.checkpoint.valorDelta ?? '';
  confirmacion = '';
  readonly guardando = signal(false);

  async guardar() {
    this.guardando.set(true);
    try {
      await this.s.editarCheckpoint(this.d.checkpoint, this.valor.trim() || null, this.confirmacion);
      this.ref.close(true);
    } catch { /* aviso del interceptor */ } finally { this.guardando.set(false); }
  }
}
