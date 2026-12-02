import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { ControlStore } from '../../core/data/control-store.service';
import { Conexion } from '../../core/models/control.models';

/** Formulario de conexión con secciones; al elegir el tipo muestra las propiedades que exige (JSON de reglas). */
@Component({
  selector: 'app-conexion-form',
  imports: [ReactiveFormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatSlideToggleModule, MatButtonModule, MatIconModule],
  template: `
    <h2 mat-dialog-title>{{ original ? 'Editar ' + original.claveConexion : 'Nueva conexión' }}</h2>
    <mat-dialog-content [formGroup]="f">
      <h3 class="section-title"><mat-icon>badge</mat-icon> Identificación</h3>
      <div class="form-grid">
        <mat-form-field appearance="outline"><mat-label>Clave de conexión</mat-label><input matInput formControlName="claveConexion" maxlength="50" /><mat-hint>Única · máx. 50</mat-hint>
          @if (claveDuplicada()) { <mat-error>Ya existe esa clave</mat-error> }</mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Nombre</mat-label><input matInput formControlName="nombre" maxlength="150" /></mat-form-field>
        <mat-form-field appearance="outline"><mat-label>Tipo de conexión</mat-label>
          <mat-select formControlName="tipoConexion">
            @for (t of tipos; track t) { <mat-option [value]="t">{{ t }}</mat-option> }
            <mat-option value="OTRO">Otro…</mat-option>
          </mat-select>
          <mat-hint>Lista del JSON de reglas (D2)</mat-hint>
        </mat-form-field>
        <mat-slide-toggle formControlName="activo">Activa</mat-slide-toggle>
        <mat-form-field appearance="outline" class="full"><mat-label>Descripción</mat-label><textarea matInput rows="2" formControlName="descripcion"></textarea></mat-form-field>
      </div>
      @if (regla(); as r) {
        <h3 class="section-title"><mat-icon>tune</mat-icon> Propiedades que exige {{ f.value.tipoConexion }}</h3>
        <div class="form-grid">
          @for (p of r.requeridas; track p.nombre) {
            <mat-form-field appearance="outline"><mat-label>{{ p.nombre }} *</mat-label><input matInput [value]="valor(p.nombre, p.alias)" (input)="setValor(p.nombre, p.alias, $any($event.target).value)" />
              @if (p.alias?.length) { <mat-hint>También se acepta: {{ p.alias!.join(', ') }}</mat-hint> }</mat-form-field>
          }
          @for (o of r.opcionales; track o) {
            <mat-form-field appearance="outline"><mat-label>{{ o }}</mat-label><input matInput [value]="valor(o)" (input)="setValor(o, [], $any($event.target).value)" /></mat-form-field>
          }
        </div>
        <p class="muted">Los valores se guardan en texto plano. Las propiedades que ya existan con otro nombre (alias) se actualizan en su lugar; las vacías no se crean.</p>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button mat-dialog-close>Cancelar</button>
      <button mat-flat-button [disabled]="f.invalid || claveDuplicada() || guardando()" (click)="guardar()">Guardar</button>
    </mat-dialog-actions>`,
})
export class ConexionForm {
  private readonly s = inject(ControlStore);
  private readonly ref = inject(MatDialogRef<ConexionForm>);
  readonly guardando = signal(false);
  /** Valores capturados, por nombre de propiedad tal como existe (o el nombre de la regla si es nueva). */
  private readonly valores: Record<string, string> = {};
  readonly original = inject<Conexion | null>(MAT_DIALOG_DATA);
  readonly tipos = Object.keys(this.s.reglas().tipos);
  readonly f = inject(FormBuilder).nonNullable.group({
    claveConexion: [this.original?.claveConexion ?? '', [Validators.required, Validators.maxLength(50)]],
    nombre: [this.original?.nombre ?? '', [Validators.required, Validators.maxLength(150)]],
    tipoConexion: [this.original?.tipoConexion ?? 'POSTGRESQL', Validators.required],
    activo: [this.original?.activo ?? true],
    descripcion: [this.original?.descripcion ?? ''],
  });

  claveDuplicada() {
    const v = this.f.controls.claveConexion.value.trim().toUpperCase();
    return this.s.conexiones().some((c) => c.claveConexion.toUpperCase() === v && c.idConexion !== this.original?.idConexion);
  }
  regla() { return this.s.reglas().tipos[this.f.controls.tipoConexion.value]; }
  /** Nombre real de la propiedad existente que cumple la regla (puede ser un alias, p. ej. db_name). */
  private nombreReal(nombre: string, alias?: string[] | null) {
    if (!this.original) return nombre;
    return this.s.propiedadesDe(this.original.idConexion).find((p) => [nombre, ...(alias ?? [])].includes(p.nombrePropiedad.toLowerCase()))?.nombrePropiedad ?? nombre;
  }
  valor(nombre: string, alias?: string[] | null) {
    const real = this.nombreReal(nombre, alias);
    if (real in this.valores) return this.valores[real];
    if (!this.original) return '';
    return this.s.propiedadesDe(this.original.idConexion).find((p) => p.nombrePropiedad === real)?.valorPropiedad ?? '';
  }
  setValor(nombre: string, alias: string[] | null | undefined, v: string) { this.valores[this.nombreReal(nombre, alias)] = v; }

  async guardar() {
    this.guardando.set(true);
    try {
      const v = this.f.getRawValue();
      await this.s.guardarConexion({ ...v, claveConexion: v.claveConexion.trim() }, this.valores, this.original ?? undefined);
      this.ref.close(true);
    } catch { /* el aviso lo muestra el interceptor */ } finally { this.guardando.set(false); }
  }
}
