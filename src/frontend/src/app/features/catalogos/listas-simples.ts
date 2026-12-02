import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { ControlStore } from '../../core/data/control-store.service';
import { ConexionPropiedad, ConfiguracionProcedure, ProcesoCorreo } from '../../core/models/control.models';
import { Columna, Tabla } from '../../shared/tabla';
import { Encabezado } from '../../shared/encabezado';

@Component({
  selector: 'app-propiedades',
  imports: [Tabla, Encabezado],
  template: `
    <app-encabezado titulo="Propiedades de conexión" subtitulo="etl_conexion_propiedad · parámetros clave-valor. Los valores se muestran en texto plano." />
    <app-tabla [datos]="s.propiedades()" [columnas]="columnas" (seleccionar)="ir($event)" />`,
})
export class Propiedades {
  readonly s = inject(ControlStore);
  private readonly router = inject(Router);
  readonly columnas: Columna<ConexionPropiedad>[] = [
    { clave: 'cx', titulo: 'Conexión', valor: (p) => this.s.conexion(p.idConexion)?.claveConexion, tipo: 'mono' },
    { clave: 'tipo', titulo: 'Tipo', valor: (p) => this.s.conexion(p.idConexion)?.tipoConexion },
    { clave: 'nombre', titulo: 'Propiedad', valor: (p) => p.nombrePropiedad, tipo: 'mono' },
    { clave: 'valor', titulo: 'Valor', valor: (p) => p.valorPropiedad || '(vacío)', tipo: 'mono' },
  ];
  ir(p: ConexionPropiedad) { this.router.navigate(['/catalogos/conexiones', p.idConexion]); }
}

@Component({
  selector: 'app-correos',
  imports: [Tabla, Encabezado, MatButtonModule, MatIconModule],
  template: `
    <app-encabezado titulo="Correos de procesos" subtitulo="etl_proceso_correo · destinatarios TO, CC y BCC por proceso." />
    <app-tabla [datos]="s.correos()" [columnas]="columnas" (seleccionar)="ir($event)" />`,
})
export class Correos {
  readonly s = inject(ControlStore);
  private readonly router = inject(Router);
  readonly columnas: Columna<ProcesoCorreo>[] = [
    { clave: 'proc', titulo: 'Proceso', valor: (c) => this.s.proceso(c.idProceso)?.claveProceso, tipo: 'mono' },
    { clave: 'correo', titulo: 'Correo', valor: (c) => c.correo },
    { clave: 'tipo', titulo: 'Tipo', valor: (c) => c.tipo },
    { clave: 'valido', titulo: 'Formato', valor: (c) => (/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(c.correo) ? 'Válido' : 'Inválido') },
    { clave: 'activo', titulo: 'Estado', valor: (c) => c.activo, tipo: 'estado' },
  ];
  ir(c: ProcesoCorreo) { this.router.navigate(['/catalogos/procesos', c.idProceso]); }
}

@Component({
  selector: 'app-procedimientos',
  imports: [Tabla, Encabezado],
  template: `
    <app-encabezado titulo="Procedimientos" subtitulo="etl_configuracion_procedure · hooks ejecutados por el motor después de una configuración. La plataforma no los ejecuta." />
    <app-tabla [datos]="s.procedimientos()" [columnas]="columnas" (seleccionar)="ir($event)" />`,
})
export class Procedimientos {
  readonly s = inject(ControlStore);
  private readonly router = inject(Router);
  readonly columnas: Columna<ConfiguracionProcedure>[] = [
    { clave: 'cfg', titulo: 'Configuración', valor: (p) => this.s.configuracion(p.idConfiguracion)?.claveEntidad, tipo: 'mono' },
    { clave: 'orden', titulo: 'Orden', valor: (p) => p.ordenEjecucion, tipo: 'numero' },
    { clave: 'obj', titulo: 'Objeto', valor: (p) => p.objetoEjecucion, tipo: 'mono' },
    { clave: 'cx', titulo: 'Conexión', valor: (p) => this.s.conexion(p.idConexion)?.claveConexion },
    { clave: 'params', titulo: 'Parámetros', valor: (p) => JSON.stringify(p.parametrosEjecucion), tipo: 'mono' },
    { clave: 'activo', titulo: 'Estado', valor: (p) => p.activo, tipo: 'estado' },
  ];
  ir(p: ConfiguracionProcedure) { this.router.navigate(['/configuracion/configuraciones', p.idConfiguracion]); }
}
