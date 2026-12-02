import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';

@Component({
  selector: 'app-operador-dialog',
  imports: [FormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>¿Quién está operando?</h2>
    <mat-dialog-content>
      <p class="muted">La plataforma no tiene inicio de sesión. Tu nombre se guarda en este navegador y se escribe en la bitácora junto con la IP de cada operación.</p>
      <mat-form-field appearance="outline" style="width:100%">
        <mat-label>Nombre del operador</mat-label>
        <input matInput [(ngModel)]="nombre" (keyup.enter)="nombre.trim() && ref.close(nombre)" cdkFocusInitial />
      </mat-form-field>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button mat-dialog-close>Después</button>
      <button mat-flat-button [disabled]="!nombre.trim()" [mat-dialog-close]="nombre">Guardar</button>
    </mat-dialog-actions>`,
})
export class OperadorDialog {
  nombre: string = inject(MAT_DIALOG_DATA) ?? '';
  readonly ref = inject(MatDialogRef<OperadorDialog, string>);
}
