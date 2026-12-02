import { Component, effect, inject, signal } from '@angular/core';
import { MatTabsModule } from '@angular/material/tabs';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ControlStore } from '../../core/data/control-store.service';
import { Router } from '@angular/router';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { BloqueoLog, Checkpoint, Ejecucion, EjecucionDetalle, EjecucionMonitoreo, EtlError, FiltroMonitoreo, Notificacion, Pagina } from '../../core/models/control.models';

const FILTRO = 'etl.monitoreo.filtro';
import { Columna, Tabla } from '../../shared/tabla';
import { Encabezado } from '../../shared/encabezado';
import { Confirmar } from '../../shared/confirmar';
import { CheckpointDialog } from './checkpoint-dialog';

@Component({
  selector: 'app-monitoreo',
  imports: [MatTabsModule, MatSelectModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatIconModule, MatProgressBarModule, Tabla, Encabezado],
  template: `
    <app-encabezado titulo="Monitoreo y trazabilidad" subtitulo="Consulta de las tablas operativas que escribe el motor ETL. Solo lectura, salvo el checkpoint con confirmación.">
      <button mat-stroked-button (click)="recargar()"><mat-icon>refresh</mat-icon> Actualizar</button>
    </app-encabezado>
    <div class="card filtros">
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="f"><mat-label>Proceso</mat-label>
        <mat-select [value]="filtro().idProceso ?? 0" (valueChange)="poner('idProceso', $event)">
          <mat-option [value]="0">Todos</mat-option>
          @for (p of s.procesos(); track p.idProceso) { <mat-option [value]="p.idProceso">{{ p.claveProceso }}</mat-option> }
        </mat-select></mat-form-field>
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="f"><mat-label>Estado</mat-label>
        <mat-select [value]="filtro().estado ?? ''" (valueChange)="poner('estado', $event)">
          <mat-option value="">Todos</mat-option>
          @for (e of estados; track e) { <mat-option [value]="e">{{ e }}</mat-option> }
        </mat-select></mat-form-field>
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="f"><mat-label>Desde</mat-label>
        <input matInput type="date" [value]="filtro().desde ?? ''" (change)="poner('desde', $any($event.target).value)" /></mat-form-field>
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="f"><mat-label>Hasta (sin incluir)</mat-label>
        <input matInput type="date" [value]="filtro().hasta ?? ''" (change)="poner('hasta', $any($event.target).value)" /></mat-form-field>
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="corrida"><mat-label>UUID de corrida</mat-label>
        <input matInput [value]="filtro().idCorrida ?? ''" (change)="poner('idCorrida', $any($event.target).value)" placeholder="pega el id_corrida" /></mat-form-field>
      <button mat-button (click)="limpiar()">Limpiar filtros</button>
    </div>
    @if (cargando()) { <mat-progress-bar mode="indeterminate" /> }
    <mat-tab-group animationDuration="0" class="tabs">
      <mat-tab [label]="etiqueta('Ejecuciones', ejecuciones())">
        <div class="t"><p class="muted nota">Selecciona una ejecución para ver su trazabilidad completa.</p>
          <app-tabla [datos]="ejecuciones().items" [columnas]="colEj" (seleccionar)="abrir($event)" /></div></mat-tab>
      <mat-tab [label]="etiqueta('Detalles', detalles())"><div class="t"><app-tabla [datos]="detalles().items" [columnas]="colDet" (seleccionar)="abrirId($event.idEjecucion)" /></div></mat-tab>
      <mat-tab [label]="etiqueta('Errores', errores())"><div class="t"><app-tabla [datos]="errores().items" [columnas]="colErr" (seleccionar)="$any($event).idEjecucion && abrirId($any($event).idEjecucion)" /></div></mat-tab>
      <mat-tab [label]="etiqueta('Checkpoints', checkpoints())"><div class="t">
        <div class="prototype-note"><mat-icon>lock</mat-icon> Modificar una marca de agua cambia qué datos extrae el motor en la siguiente corrida. Solo el checkpoint más reciente de cada configuración se puede editar, con doble confirmación (D5).</div>
        <app-tabla [datos]="checkpoints().items" [columnas]="colChk" (seleccionar)="editarCheckpoint($event)" /></div></mat-tab>
      <mat-tab [label]="etiqueta('Notificaciones', notificaciones())"><div class="t"><app-tabla [datos]="notificaciones().items" [columnas]="colNot" (seleccionar)="abrirId($event.idEjecucion)" /></div></mat-tab>
      <mat-tab [label]="etiqueta('Bloqueos', bloqueos())"><div class="t"><app-tabla [datos]="bloqueos().items" [columnas]="colBlq" /></div></mat-tab>
    </mat-tab-group>`,
  styles: `.filtros { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; margin-bottom: 12px; padding: 12px 14px; }
    .f { width: 190px; } .corrida { width: 320px; max-width: 100%; } .t { padding-top: 14px; } .prototype-note { margin-bottom: 12px; } .nota { margin: 0 0 8px; }`,
})
export class Monitoreo {
  readonly s = inject(ControlStore);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  private readonly router = inject(Router);
  readonly estados = ['OK', 'ERROR', 'EN_PROCESO', 'ENVIADO', 'PENDIENTE'];
  readonly filtro = signal<FiltroMonitoreo>(Monitoreo.leerFiltro());
  readonly cargando = signal(false);
  private readonly version = signal(0);
  private static vacia<T>(): Pagina<T> { return { items: [], total: 0, numeroPagina: 1, tamano: 0 }; }
  readonly ejecuciones = signal(Monitoreo.vacia<EjecucionMonitoreo>());
  readonly detalles = signal(Monitoreo.vacia<EjecucionDetalle>());
  readonly errores = signal(Monitoreo.vacia<EtlError & { idEjecucion?: number | null }>());
  readonly checkpoints = signal(Monitoreo.vacia<Checkpoint>());
  readonly notificaciones = signal(Monitoreo.vacia<Notificacion>());
  readonly bloqueos = signal(Monitoreo.vacia<BloqueoLog>());

  constructor() {
    // Los filtros se aplican en el servidor: las tablas operativas crecen sin límite.
    effect(() => {
      const f = this.filtro(); this.version();
      try { sessionStorage.setItem(FILTRO, JSON.stringify(f)); } catch { /* */ }
      void this.cargar(f);
    });
  }

  private async cargar(f: FiltroMonitoreo) {
    this.cargando.set(true);
    try {
      const [ej, de, er, ck, no, bl] = await Promise.all([
        this.s.monitoreo<EjecucionMonitoreo>('ejecuciones', f), this.s.monitoreo<EjecucionDetalle>('detalles', f),
        this.s.monitoreo<EtlError>('errores', { ...f, estado: null }), this.s.monitoreo<Checkpoint>('checkpoints', { idProceso: null, idCorrida: null }),
        this.s.monitoreo<Notificacion>('notificaciones', f), this.s.monitoreo<BloqueoLog>('bloqueos', { desde: f.desde, hasta: f.hasta, idCorrida: f.idCorrida }),
      ]);
      this.ejecuciones.set(ej); this.detalles.set(de); this.errores.set(er); this.checkpoints.set(ck); this.notificaciones.set(no); this.bloqueos.set(bl);
    } catch { /* el interceptor avisa */ } finally { this.cargando.set(false); }
  }

  private static leerFiltro(): FiltroMonitoreo {
    try { return JSON.parse(sessionStorage.getItem(FILTRO) ?? '{}'); } catch { return {}; }
  }
  poner(k: keyof FiltroMonitoreo, v: string | number) { this.filtro.update((f) => ({ ...f, [k]: v === '' || v === 0 ? null : typeof v === 'string' ? v.trim() : v })); }
  limpiar() { this.filtro.set({}); }
  recargar() { this.version.update((v) => v + 1); }
  etiqueta(t: string, p: Pagina<unknown>) { return p.total > p.items.length ? `${t} (${p.items.length} de ${p.total})` : `${t} (${p.total})`; }
  abrir(e: Ejecucion) { this.abrirId(e.idEjecucion); }
  abrirId(id: number) { void this.router.navigate(['/monitoreo/ejecuciones', id]); }

  readonly colEj: Columna<Ejecucion>[] = [
    { clave: 'id', titulo: 'ID', valor: (e) => e.idEjecucion, tipo: 'numero' },
    { clave: 'corrida', titulo: 'UUID corrida', valor: (e) => e.idCorrida, tipo: 'mono' },
    { clave: 'proc', titulo: 'Proceso', valor: (e) => (e as EjecucionMonitoreo).claveProceso ?? this.s.proceso(e.idProceso)?.claveProceso },
    { clave: 'det', titulo: 'Detalles', valor: (e) => (e as EjecucionMonitoreo).numDetalles, tipo: 'numero' },
    { clave: 'errs', titulo: 'Errores', valor: (e) => (e as EjecucionMonitoreo).numErrores, tipo: 'numero' },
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
      .afterClosed().subscribe((g) => { if (g) { this.snack.open('Checkpoint actualizado y registrado en la bitácora', 'OK'); this.recargar(); } }));
  }
}
