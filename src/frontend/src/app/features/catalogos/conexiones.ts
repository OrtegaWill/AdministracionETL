import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ControlStore } from '../../core/data/control-store.service';
import { Conexion } from '../../core/models/control.models';
import { Columna, Tabla } from '../../shared/tabla';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Hallazgos } from '../../shared/hallazgos';
import { Confirmar } from '../../shared/confirmar';
import { ConexionForm } from './conexion-form';

@Component({
  selector: 'app-conexiones',
  imports: [RouterLink, MatButtonModule, MatIconModule, MatSelectModule, MatFormFieldModule, MatTooltipModule, Tabla, Encabezado, Estado, Hallazgos],
  templateUrl: './conexiones.html',
  styleUrl: './panel.scss',
})
export class Conexiones {
  readonly s = inject(ControlStore);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  private readonly router = inject(Router);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  readonly filtroTipo = signal<string>('');
  readonly filtroActivo = signal<string>('');
  readonly tipos = computed(() => [...new Set(this.s.conexiones().map((c) => c.tipoConexion))]);
  readonly datos = computed(() => this.s.conexiones().filter((c) =>
    (!this.filtroTipo() || c.tipoConexion === this.filtroTipo()) &&
    (!this.filtroActivo() || String(c.activo) === this.filtroActivo())));

  readonly columnas: Columna<Conexion>[] = [
    { clave: 'clave', titulo: 'Clave', valor: (c) => c.claveConexion, tipo: 'mono' },
    { clave: 'nombre', titulo: 'Nombre', valor: (c) => c.nombre },
    { clave: 'tipo', titulo: 'Tipo', valor: (c) => c.tipoConexion },
    { clave: 'props', titulo: 'Propiedades', valor: (c) => this.s.propiedadesDe(c.idConexion).length, tipo: 'numero' },
    { clave: 'usos', titulo: 'Usos', valor: (c) => this.s.usosDeConexion(c.idConexion).length, tipo: 'numero' },
    { clave: 'activo', titulo: 'Estado', valor: (c) => c.activo, tipo: 'estado' },
  ];

  readonly sel = computed(() => {
    const id = Number(this.params()?.get('id'));
    return id ? this.s.conexion(id) ?? null : null;
  });
  readonly props = computed(() => (this.sel() ? this.s.propiedadesDe(this.sel()!.idConexion) : []));
  readonly usos = computed(() => (this.sel() ? this.s.usosDeConexion(this.sel()!.idConexion) : []));
  readonly diag = computed(() => (this.sel() ? this.s.diagnosticarConexion(this.sel()!, 'la conexión') : []));
  readonly regla = computed(() => (this.sel() ? this.s.reglas().tipos[this.sel()!.tipoConexion] : undefined));

  esRequerida(nombre: string) {
    const r = this.regla();
    return !!r?.requeridas.some((x) => [x.nombre, ...(x.alias ?? [])].includes(nombre.toLowerCase()));
  }
  esSensible(nombre: string) { return this.s.reglas().sensibles.includes(nombre.toLowerCase()); }

  abrir(c: Conexion) { this.router.navigate(['/catalogos/conexiones', c.idConexion]); }
  cerrar() { this.router.navigate(['/catalogos/conexiones']); }

  editar(c?: Conexion) {
    this.dialog.open(ConexionForm, { width: '720px', data: c ?? null }).afterClosed().subscribe((ok) => ok && this.snack.open(c ? `${c.claveConexion} actualizada` : 'Conexión creada', 'OK'));
  }

  alternarActivo(c: Conexion) {
    const usos = this.s.usosDeConexion(c.idConexion);
    const activas = usos.filter((u) => u.configuracion.activo);
    this.dialog.open(Confirmar, {
      width: '520px',
      data: {
        titulo: c.activo ? `Desactivar ${c.claveConexion}` : `Activar ${c.claveConexion}`,
        mensaje: c.activo ? 'La conexión dejará de estar disponible para el motor ETL.' : 'La conexión volverá a estar disponible.',
        consecuencias: c.activo ? activas.map((u) => `${u.proceso?.claveProceso} / ${u.configuracion.claveEntidad} la usa como ${u.rol.toLowerCase()} y quedará con error CNX-002`) : [],
        boton: c.activo ? 'Desactivar' : 'Activar',
        peligro: c.activo && activas.length > 0,
      },
    }).afterClosed().subscribe(async (ok) => {
      if (!ok) return;
      try {
        await this.s.cambiarActivo('conexiones', c.idConexion, !c.activo, c.version);
        this.snack.open(`${c.claveConexion} ${c.activo ? 'desactivada' : 'activada'}`, 'OK');
      } catch { /* aviso del interceptor */ }
    });
  }

  eliminar(c: Conexion) {
    const usos = this.s.usosDeConexion(c.idConexion);
    this.dialog.open(Confirmar, {
      width: '520px',
      data: usos.length
        ? { titulo: 'No se puede eliminar', mensaje: `${c.claveConexion} tiene ${usos.length} dependencia(s). Las llaves foráneas lo impiden; se recomienda desactivarla.`, consecuencias: usos.map((u) => `${u.rol}: ${u.proceso?.claveProceso} / ${u.configuracion.claveEntidad}`), boton: 'Entendido' }
        : { titulo: `Eliminar ${c.claveConexion}`, mensaje: 'Se eliminará físicamente la conexión junto con sus propiedades, en una sola transacción.', consecuencias: this.s.propiedadesDe(c.idConexion).map((p) => `Propiedad ${p.nombrePropiedad}`), boton: 'Eliminar', peligro: true },
    }).afterClosed().subscribe(async (ok) => {
      if (!ok || usos.length) return;
      try {
        await this.s.eliminar('conexiones', c.idConexion);
        this.snack.open(`${c.claveConexion} eliminada`, 'OK');
        this.cerrar();
      } catch { /* aviso del interceptor */ }
    });
  }
}
