import { Component, computed, inject, signal } from '@angular/core';
import { MatTabsModule } from '@angular/material/tabs';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ControlStore } from '../../core/data/control-store.service';
import { BloqueoLog, Checkpoint, Ejecucion, EjecucionDetalle, EtlError, Notificacion } from '../../core/models/control.models';
import { Columna, Tabla } from '../../shared/tabla';
import { Encabezado } from '../../shared/encabezado';
import { Confirmar } from '../../shared/confirmar';
import { CheckpointDialog } from './checkpoint-dialog';

@Component({
  selector: 'app-monitoreo',
  imports: [MatTabsModule, MatSelectModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatIconModule, Tabla, Encabezado],
  template: `
    <app-encabezado titulo="Monitoreo y trazabilidad" subtitulo="Consulta de las tablas operativas que escribe el motor ETL. Solo lectura, salvo el checkpoint con confirmación.">
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="f"><mat-label>Proceso</mat-label>
        <mat-select [value]="proceso()" (valueChange)="proceso.set($event)">
          <mat-option [value]="0">Todos</mat-option>
          @for (p of s.procesos(); track p.idProceso) { <mat-option [value]="p.idProceso">{{ p.claveProceso }}</mat-option> }
        </mat-select></mat-form-field>
    </app-encabezado>
    <mat-tab-group animationDuration="0" class="tabs">
      <mat-tab [label]="'Ejecuciones (' + ejecuciones().length + ')'"><div class="t"><app-tabla [datos]="ejecuciones()" [columnas]="colEj" (seleccionar)="corrida.set($event.idCorrida)" /></div></mat-tab>
      <mat-tab [label]="'Detalles (' + detalles().length + ')'"><div class="t"><app-tabla [datos]="detalles()" [columnas]="colDet" /></div></mat-tab>
      <mat-tab [label]="'Errores (' + errores().length + ')'"><div class="t"><app-tabla [datos]="errores()" [columnas]="colErr" /></div></mat-tab>
      <mat-tab [label]="'Checkpoints (' + s.checkpoints().length + ')'"><div class="t">
        <div class="prototype-note"><mat-icon>lock</mat-icon> Modificar una marca de agua cambia qué datos extrae el motor en la siguiente corrida. Solo el checkpoint más reciente de cada configuración se puede editar, con doble confirmación (D5).</div>
        <app-tabla [datos]="s.checkpoints()" [columnas]="colChk" (seleccionar)="editarCheckpoint($event)" /></div></mat-tab>
      <mat-tab [label]="'Notificaciones (' + notificaciones().length + ')'"><div class="t"><app-tabla [datos]="notificaciones()" [columnas]="colNot" /></div></mat-tab>
      <mat-tab [label]="'Bloqueos (' + s.bloqueos().length + ')'"><div class="t"><app-tabla [datos]="s.bloqueos()" [columnas]="colBlq" /></div></mat-tab>
    </mat-tab-group>`,
  styles: `.f { width: 220px; } .t { padding-top: 14px; } .prototype-note { margin-bottom: 12px; }`,
})
export class Monitoreo {
  readonly s = inject(ControlStore);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  readonly proceso = signal(0);
  readonly corrida = signal<string | null>(null);

  private ejecucionesIds = computed(() => new Set(this.ejecuciones().map((e) => e.idEjecucion)));
  readonly ejecuciones = computed(() => this.s.ejecuciones().filter((e) => !this.proceso() || e.idProceso === this.proceso()));
  readonly detalles = computed(() => this.s.detalles().filter((d) => this.ejecucionesIds().has(d.idEjecucion)));
  readonly errores = computed(() => this.s.errores().filter((e) => this.detalles().some((d) => d.idEjecucionDetalle === e.idEjecucionDetalle)));
  readonly notificaciones = computed(() => this.s.notificaciones().filter((n) => this.ejecucionesIds().has(n.idEjecucion)));

  readonly colEj: Columna<Ejecucion>[] = [
    { clave: 'id', titulo: 'ID', valor: (e) => e.idEjecucion, tipo: 'numero' },
    { clave: 'corrida', titulo: 'UUID corrida', valor: (e) => e.idCorrida, tipo: 'mono' },
    { clave: 'proc', titulo: 'Proceso', valor: (e) => this.s.proceso(e.idProceso)?.claveProceso },
    { clave: 'ini', titulo: 'Inicio', valor: (e) => e.fechaInicio, tipo: 'fecha' },
    { clave: 'fin', titulo: 'Fin', valor: (e) => e.fechaFin, tipo: 'fecha' },
    { clave: 'estado', titulo: 'Estado', valor: (e) => e.estado, tipo: 'estado' },
    { clave: 'usr', titulo: 'Usuario', valor: (e) => e.usuarioEjecucion },
    { clave: 'host', titulo: 'Host', valor: (e) => e.hostEjecucion },
  ];
  readonly colDet: Columna<EjecucionDetalle>[] = [
    { clave: 'ej', titulo: 'Ejecución', valor: (d) => d.idEjecucion, tipo: 'numero' },
    { clave: 'cfg', titulo: 'Configuración', valor: (d) => this.s.configuracion(d.idConfiguracion)?.claveEntidad, tipo: 'mono' },
    { clave: 'tipo', titulo: 'Tipo', valor: (d) => d.tipoDetalle },
    { clave: 'estado', titulo: 'Estado', valor: (d) => d.estado, tipo: 'estado' },
    { clave: 'leidos', titulo: 'Leídos', valor: (d) => d.registrosLeidos, tipo: 'numero' },
    { clave: 'ins', titulo: 'Insertados', valor: (d) => d.registrosInsertados, tipo: 'numero' },
    { clave: 'act', titulo: 'Actualizados', valor: (d) => d.registrosActualizados, tipo: 'numero' },
    { clave: 'sc', titulo: 'Sin cambios', valor: (d) => d.registrosSinCambios, tipo: 'numero' },
    { clave: 'err', titulo: 'Errores', valor: (d) => d.registrosError, tipo: 'numero' },
    { clave: 'dur', titulo: 'Duración (ms)', valor: (d) => d.duracionMin, tipo: 'numero' },
    { clave: 'msg', titulo: 'Mensaje', valor: (d) => d.mensaje },
  ];
  readonly colErr: Columna<EtlError>[] = [
    { clave: 'fecha', titulo: 'Fecha', valor: (e) => e.fechaError, tipo: 'fecha' },
    { clave: 'det', titulo: 'Detalle', valor: (e) => e.idEjecucionDetalle, tipo: 'numero' },
    { clave: 'origen', titulo: 'Origen', valor: (e) => e.origenError },
    { clave: 'cod', titulo: 'Código', valor: (e) => e.codigoError, tipo: 'mono' },
    { clave: 'msg', titulo: 'Mensaje', valor: (e) => e.mensajeError },
  ];
  readonly colChk: Columna<Checkpoint>[] = [
    { clave: 'cfg', titulo: 'Configuración', valor: (c) => this.s.configuracion(c.idConfiguracion)?.claveEntidad, tipo: 'mono' },
    { clave: 'ej', titulo: 'Ejecución', valor: (c) => c.idEjecucion, tipo: 'numero' },
    { clave: 'valor', titulo: 'Valor delta', valor: (c) => c.valorDelta, tipo: 'mono' },
    { clave: 'fecha', titulo: 'Actualizado', valor: (c) => c.fechaActualizacion, tipo: 'fecha' },
    { clave: 'ultimo', titulo: 'Editable', valor: (c) => (c.esUltimo ? 'Más reciente' : 'Histórico') },
  ];
  readonly colNot: Columna<Notificacion>[] = [
    { clave: 'ej', titulo: 'Ejecución', valor: (n) => n.idEjecucion, tipo: 'numero' },
    { clave: 'estado', titulo: 'Estado', valor: (n) => n.estado, tipo: 'estado' },
    { clave: 'dest', titulo: 'Destinatarios', valor: (n) => n.destinatarios },
    { clave: 'asunto', titulo: 'Asunto', valor: (n) => n.asunto },
    { clave: 'creada', titulo: 'Creada', valor: (n) => n.fechaCreacion, tipo: 'fecha' },
    { clave: 'envio', titulo: 'Enviada', valor: (n) => n.fechaEnvio, tipo: 'fecha' },
    { clave: 'err', titulo: 'Error', valor: (n) => n.mensajeError },
  ];
  readonly colBlq: Columna<BloqueoLog>[] = [
    { clave: 'fecha', titulo: 'Detectado', valor: (b) => b.fechaDeteccion, tipo: 'fecha' },
    { clave: 'corrida', titulo: 'Corrida', valor: (b) => b.idCorrida, tipo: 'mono' },
    { clave: 'tabla', titulo: 'Tabla', valor: (b) => b.tablaDestino, tipo: 'mono' },
    { clave: 'op', titulo: 'Operación', valor: (b) => b.operacion },
    { clave: 'pids', titulo: 'PID bloqueado / bloqueador', valor: (b) => `${b.pidBloqueado} / ${b.pidBloqueador}` },
    { clave: 'usr', titulo: 'Bloqueador', valor: (b) => `${b.usuarioBloqueador} · ${b.aplicacionBloqueadora}` },
    { clave: 'estado', titulo: 'Estado bloqueador', valor: (b) => b.estadoBloqueador },
    { clave: 'q', titulo: 'Consulta bloqueadora', valor: (b) => b.consultaBloqueadora, tipo: 'mono' },
    { clave: 'wait', titulo: 'Espera', valor: (b) => `${b.waitEventType}/${b.waitEvent}` },
  ];

  editarCheckpoint(c: Checkpoint) {
    if (!c.esUltimo) { this.snack.open('Solo se puede editar el checkpoint más reciente de la configuración.', 'OK'); return; }
    const cfg = this.s.configuracion(c.idConfiguracion);
    this.dialog.open(Confirmar, { width: '560px', data: {
      titulo: `Modificar marca de agua de ${cfg?.claveEntidad}`,
      mensaje: `Valor actual: ${c.valorDelta ?? '(vacío)'}. En el siguiente paso capturas el nuevo valor y confirmas escribiendo la clave de la entidad.`,
      consecuencias: [
        'Un valor anterior hará que el motor vuelva a extraer datos ya cargados (posibles duplicados si la carga es APPEND).',
        'Un valor posterior hará que el motor omita datos que aún no se han cargado.',
        'El cambio quedará en la bitácora con el valor anterior y el nuevo.',
      ],
      boton: 'Entiendo, continuar', peligro: true,
    } }).afterClosed().subscribe((ok) => ok && this.dialog.open(CheckpointDialog, { width: '560px', data: { checkpoint: c, claveEntidad: c.claveEntidad ?? cfg?.claveEntidad ?? '' } })
      .afterClosed().subscribe((g) => g && this.snack.open('Checkpoint actualizado y registrado en la bitácora', 'OK')));
  }
}
