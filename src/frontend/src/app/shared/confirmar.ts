import { Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';

export interface DatosConfirmar { titulo: string; mensaje: string; consecuencias?: string[]; boton: string; peligro?: boolean; }

/** Confirmación antes de operaciones críticas, explicando consecuencias. */
@Component({
  selector: 'app-confirmar',
  imports: [MatDialogModule, MatButtonModule, MatIconModule],
  template: `
    <h2 mat-dialog-title>{{ d.titulo }}</h2>
    <mat-dialog-content>
      <p>{{ d.mensaje }}</p>
      @if (d.consecuencias?.length) {
        <div class="cons">
          <strong><mat-icon>warning</mat-icon> Consecuencias</strong>
          <ul>@for (c of d.consecuencias; track $index) { <li>{{ c }}</li> }</ul>
        </div>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button mat-dialog-close>Cancelar</button>
      <button mat-flat-button [class.danger]="d.peligro" [mat-dialog-close]="true">{{ d.boton }}</button>
    </mat-dialog-actions>`,
  styles: `
    .cons { background: var(--warn-soft); border-radius: 10px; padding: 10px 14px; }
    .cons strong { display: flex; align-items: center; gap: 6px; color: #8a5c0c; }
    ul { margin: 6px 0 0; padding-left: 18px; }
    .danger { --mat-button-filled-container-color: var(--err); }
  `,
})
export class Confirmar { readonly d = inject<DatosConfirmar>(MAT_DIALOG_DATA); }
