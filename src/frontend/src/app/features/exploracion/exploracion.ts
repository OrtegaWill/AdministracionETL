import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ApiService } from '../../core/api/api.service';
import { ControlStore } from '../../core/data/control-store.service';
import { Encabezado } from '../../shared/encabezado';
import { Confirmar } from '../../shared/confirmar';
import { ConexionForm } from '../catalogos/conexion-form';
import {
  ContextoExploracion, DdlTabla, ErrorExploracion, EsquemaBd, ParametroConsulta, ResultadoConsulta, ResultadoMetadatos, ResultadoPrueba,
  ResumenConexion, TablaBd,
} from './exploracion.models';

type Lado = 'origen' | 'destino';

/**
 * Módulo de Exploración ETL: desde un registro de etl_configuracion toma su conexión (secundaria: PostgreSQL, SQL Server u Oracle),
 * ejecuta o reescribe query_origen, guía la corrección de los parámetros si la conexión falla y muestra tablas y DDL.
 */
@Component({
  selector: 'app-exploracion',
  imports: [DecimalPipe, RouterLink, MatButtonModule, MatButtonToggleModule, MatFormFieldModule, MatIconModule, MatInputModule, MatSelectModule,
    MatTabsModule, MatTooltipModule, MatProgressBarModule, Encabezado],
  templateUrl: './exploracion.html',
  styleUrl: './exploracion.scss',
})
export class Exploracion {
  readonly s = inject(ControlStore);
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  private readonly router = inject(Router);
  private readonly query = toSignal(inject(ActivatedRoute).queryParamMap);

  // ---------- Selección ----------
  readonly idConfiguracion = computed(() => Number(this.query()?.get('configuracion')) || null);
  readonly lado = computed<Lado>(() => (this.query()?.get('lado') === 'destino' ? 'destino' : 'origen'));
  readonly idConexionLibre = computed(() => Number(this.query()?.get('conexion')) || null);
  readonly ctx = signal<ContextoExploracion | null>(null);
  readonly conexion = computed<ResumenConexion | null>(() => {
    const c = this.ctx();
    if (c) return this.lado() === 'origen' ? c.origen : c.destino;
    return this.resumenLibre();
  });
  private readonly resumenLibre = signal<ResumenConexion | null>(null);
  readonly configuracionesOrdenadas = computed(() =>
    [...this.s.configuraciones()].sort((a, b) => a.claveEntidad.localeCompare(b.claveEntidad)));
  readonly conexionesOrdenadas = computed(() => [...this.s.conexiones()].sort((a, b) => a.claveConexion.localeCompare(b.claveConexion)));

  // ---------- Estado de la conexión ----------
  readonly prueba = signal<ResultadoPrueba | null>(null);
  readonly probando = signal(false);
  /** Último error que pide revisar los parámetros de la conexión (de cualquier operación). */
  readonly errorConexion = signal<ErrorExploracion | null>(null);

  // ---------- Editor ----------
  readonly sql = signal('');
  readonly valores = signal<Record<string, string>>({});
  readonly parametros = signal<ParametroConsulta[]>([]);
  readonly maxFilas = signal(200);
  readonly ejecutando = signal(false);
  readonly resultado = signal<ResultadoConsulta | null>(null);
  readonly guardando = signal(false);
  /** Texto del editor que se ejecutó con éxito por última vez (para avisar al guardar una consulta sin probar). */
  readonly sqlProbada = signal<string | null>(null);
  readonly tab = signal(0);
  readonly modificada = computed(() => {
    const c = this.ctx();
    return !!c && this.lado() === 'origen' && this.sql().trim() !== (c.queryOrigen ?? '').trim();
  });
  /** Etiqueta del estado del editor respecto a query_origen. */
  readonly estadoQuery = computed<{ texto: string; clase: string }>(() => {
    const c = this.ctx();
    if (!c) return { texto: '', clase: '' };
    if (this.lado() === 'destino') return { texto: 'conexión destino: solo exploración', clase: '' };
    if (!c.queryOrigen && this.sql().trim() === c.consultaSugerida.trim()) return { texto: 'sugerida (query_origen vacía)', clase: 'pend' };
    return this.modificada() ? { texto: 'modificada sin guardar', clase: 'warn' } : { texto: 'query_origen guardada', clase: 'brand' };
  });

  // ---------- Esquema ----------
  readonly esquemas = signal<EsquemaBd[]>([]);
  readonly esquema = signal<string>('');
  readonly tablas = signal<TablaBd[]>([]);
  readonly filtro = signal('');
  readonly cargandoTablas = signal(false);
  readonly errorEsquema = signal<ErrorExploracion | null>(null);
  readonly tablasFiltradas = computed(() => {
    const f = this.filtro().trim().toLowerCase();
    return f ? this.tablas().filter((t) => t.nombre.toLowerCase().includes(f) || (t.comentario ?? '').toLowerCase().includes(f)) : this.tablas();
  });
  readonly ddl = signal<DdlTabla | null>(null);
  readonly cargandoDdl = signal(false);
  readonly errorDdl = signal<ErrorExploracion | null>(null);

  constructor() {
    // Cambió la configuración o la conexión de la URL: recargar todo.
    effect(() => {
      const idCfg = this.idConfiguracion();
      const idCx = this.idConexionLibre();
      untracked(() => this.cargarContexto(idCfg, idCx));
    });
    // Cambió el lado (origen/destino): la conexión es otra.
    effect(() => {
      this.lado();
      untracked(() => { if (this.ctx()) this.alCambiarConexion(); });
    });
  }

  // ---------- Navegación ----------

  elegirConfiguracion(id: number | null) {
    this.router.navigate([], { queryParams: { configuracion: id || null, lado: null, conexion: null }, queryParamsHandling: 'merge' });
  }
  elegirLado(lado: Lado) { this.router.navigate([], { queryParams: { lado: lado === 'origen' ? null : lado }, queryParamsHandling: 'merge' }); }
  elegirConexion(id: number | null) {
    this.router.navigate([], { queryParams: { conexion: id || null, configuracion: null, lado: null }, queryParamsHandling: 'merge' });
  }

  private async cargarContexto(idCfg: number | null, idCx: number | null) {
    this.ctx.set(null);
    this.resumenLibre.set(null);
    this.resultado.set(null);
    if (idCfg) {
      try {
        const c = await this.api.get<ContextoExploracion>(`exploracion/configuraciones/${idCfg}`);
        this.ctx.set(c);
        this.sql.set(c.queryOrigen?.trim() ? c.queryOrigen : c.consultaSugerida);
        this.aplicarParametros(c.parametros);
      } catch { return; }
    } else if (idCx) {
      this.sql.set('');
      this.aplicarParametros([]);
    } else return;
    await this.alCambiarConexion();
  }

  private aplicarParametros(ps: ParametroConsulta[]) {
    this.parametros.set(ps);
    this.valores.set(Object.fromEntries(ps.filter((p) => p.valorSugerido != null).map((p) => [p.nombre, p.valorSugerido!])));
  }

  /** Detecta :PARAMETROS en el SQL del editor (misma regla que el servidor, simplificada). */
  detectarParametros() {
    const limpio = this.sql().replace(/'([^']|'')*'/g, '').replace(/"[^"]*"/g, '').replace(/--.*$/gm, '').replace(/\/\*[\s\S]*?\*\//g, '');
    const nombres = [...new Set([...limpio.matchAll(/(?<![:\w]):([A-Za-z_]\w*)/g)].map((m) => m[1]))];
    const previos = this.parametros();
    this.parametros.set(nombres.map((n) => previos.find((p) => p.nombre.toLowerCase() === n.toLowerCase()) ?? { nombre: n }));
  }

  private async alCambiarConexion() {
    this.prueba.set(null);
    this.errorConexion.set(null);
    this.esquemas.set([]);
    this.tablas.set([]);
    this.ddl.set(null);
    this.errorEsquema.set(null);
    const id = this.idConexionActual();
    if (!id) return;
    await this.probar();
    if (this.prueba()?.ok) await this.cargarEsquemas();
  }

  idConexionActual() {
    const c = this.ctx();
    if (c) return this.lado() === 'origen' ? c.origen.idConexion : c.destino.idConexion;
    return this.idConexionLibre();
  }

  // ---------- Conexión ----------

  async probar() {
    const id = this.idConexionActual();
    if (!id) return;
    this.probando.set(true);
    try {
      const r = await this.api.post<ResultadoPrueba>(`exploracion/conexiones/${id}/probar`, {});
      this.prueba.set(r);
      if (!this.ctx()) this.resumenLibre.set(r.conexion);
      else this.actualizarResumen(r.conexion);
      this.errorConexion.set(r.error ?? null);
    } catch { /* aviso del interceptor */ } finally { this.probando.set(false); }
  }

  private actualizarResumen(r: ResumenConexion) {
    const c = this.ctx();
    if (!c) return;
    this.ctx.set({ ...c, origen: c.origen.idConexion === r.idConexion ? r : c.origen, destino: c.destino.idConexion === r.idConexion ? r : c.destino });
  }

  /** Abre el formulario de la conexión para corregir sus parámetros y, al guardar, vuelve a probar (y a ejecutar si venía de ahí). */
  revisarParametros() {
    const id = this.idConexionActual();
    const cx = id ? this.s.conexion(id) : undefined;
    if (!cx) { this.snack.open('La conexión no está en el catálogo cargado. Recarga la página.', 'OK'); return; }
    const reintentarConsulta = this.resultado()?.error?.etapa === 'CONEXION';
    this.dialog.open(ConexionForm, { width: '720px', data: cx }).afterClosed().subscribe(async (ok) => {
      if (!ok) return;
      this.snack.open(`${cx.claveConexion} actualizada. Probando de nuevo…`, 'OK', { duration: 2500 });
      await this.probar();
      if (this.prueba()?.ok) {
        await this.cargarEsquemas();
        if (reintentarConsulta) await this.ejecutar();
      }
    });
  }

  // ---------- Consulta ----------

  async ejecutar() {
    const id = this.idConexionActual();
    if (!id || this.ejecutando()) return;
    this.detectarParametros();
    this.ejecutando.set(true);
    this.tab.set(0);
    try {
      const valores = this.valores();
      const parametros = Object.fromEntries(this.parametros().map((p) => [p.nombre, valores[p.nombre] ?? null]));
      const r = await this.api.post<ResultadoConsulta>(`exploracion/conexiones/${id}/consulta`,
        { sql: this.sql(), maxFilas: this.maxFilas(), parametros, idConfiguracion: this.ctx()?.idConfiguracion });
      this.resultado.set(r);
      if (r.error?.revisarParametros) this.errorConexion.set(r.error);
      else if (r.ok) { this.errorConexion.set(null); this.sqlProbada.set(this.sql().trim()); }
    } catch { /* aviso */ } finally { this.ejecutando.set(false); }
  }

  teclado(e: KeyboardEvent) {
    if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') { e.preventDefault(); this.ejecutar(); }
  }

  setValor(nombre: string, v: string) { this.valores.update((x) => ({ ...x, [nombre]: v })); }

  restaurar() {
    const c = this.ctx();
    if (!c) return;
    this.sql.set(c.queryOrigen ?? '');
    this.detectarParametros();
  }
  usarSugerida() {
    const c = this.ctx();
    if (!c) return;
    this.sql.set(c.consultaSugerida);
    this.detectarParametros();
  }

  guardar() {
    const c = this.ctx();
    if (!c || !this.modificada()) return;
    const nueva = this.sql().trim();
    const probada = !nueva || this.sqlProbada() === nueva;
    this.dialog.open(Confirmar, { width: '560px', data: {
      titulo: `Guardar consulta de ${c.claveEntidad}`,
      mensaje: nueva ? 'Se actualizará etl_configuracion.query_origen. El motor ETL usará esta consulta en la siguiente corrida.'
        : 'La consulta quedará vacía (NULL): el motor leerá el objeto origen completo.',
      consecuencias: [
        ...(probada ? [] : ['La consulta no se ha ejecutado con éxito en esta pantalla. Te recomiendo probarla antes de guardar.']),
        ...(c.queryOrigen ? ['La consulta anterior queda en la bitácora (log de auditoría) por si necesitas recuperarla.'] : []),
      ],
      boton: 'Guardar', peligro: !probada,
    } }).afterClosed().subscribe(async (ok) => {
      if (!ok) return;
      this.guardando.set(true);
      try {
        const r = await this.api.put<ContextoExploracion>(`exploracion/configuraciones/${c.idConfiguracion}/query`, { queryOrigen: nueva || null, version: c.version });
        this.ctx.set({ ...r, origen: c.origen, destino: c.destino });
        this.snack.open('Consulta guardada en etl_configuracion', 'OK');
        await this.s.cargarCatalogos();
      } catch { /* 409 si otro administrador la modificó: aviso del interceptor */ } finally { this.guardando.set(false); }
    });
  }

  // ---------- Esquema y DDL ----------

  async cargarEsquemas() {
    const id = this.idConexionActual();
    if (!id) return;
    try {
      const r = await this.api.get<ResultadoMetadatos<EsquemaBd[]>>(`exploracion/conexiones/${id}/esquemas`);
      if (!r.ok) { this.errorEsquema.set(r.error ?? null); if (r.error?.revisarParametros) this.errorConexion.set(r.error); return; }
      this.esquemas.set(r.datos ?? []);
      const c = this.ctx();
      const preferido = c ? (this.lado() === 'origen' ? c.esquemaOrigen : c.esquemaDestino) : null;
      const encontrado = r.datos?.find((e) => preferido && e.nombre.toLowerCase() === preferido.toLowerCase())
        ?? r.datos?.find((e) => e.esDelUsuario) ?? r.datos?.[0];
      this.esquema.set(encontrado?.nombre ?? '');
      await this.cargarTablas();
      const objeto = c ? (this.lado() === 'origen' ? c.objetoOrigen : c.objetoDestino) : null;
      const t = objeto ? this.tablas().find((x) => x.nombre.toLowerCase() === objeto.toLowerCase()) : undefined;
      if (t) await this.verDdl(t, false);
    } catch { /* aviso */ }
  }

  async cargarTablas() {
    const id = this.idConexionActual();
    if (!id || !this.esquema()) { this.tablas.set([]); return; }
    this.cargandoTablas.set(true);
    this.errorEsquema.set(null);
    try {
      const r = await this.api.get<ResultadoMetadatos<TablaBd[]>>(`exploracion/conexiones/${id}/tablas`, { esquema: this.esquema() });
      this.tablas.set(r.datos ?? []);
      this.errorEsquema.set(r.error ?? null);
    } catch { /* aviso */ } finally { this.cargandoTablas.set(false); }
  }

  async elegirEsquema(e: string) { this.esquema.set(e); this.filtro.set(''); await this.cargarTablas(); }

  async verDdl(t: TablaBd, abrirTab = true) {
    const id = this.idConexionActual();
    if (!id) return;
    this.cargandoDdl.set(true);
    this.errorDdl.set(null);
    if (abrirTab) this.tab.set(1);
    try {
      const r = await this.api.get<ResultadoMetadatos<DdlTabla>>(`exploracion/conexiones/${id}/ddl`, { esquema: t.esquema, tabla: t.nombre });
      this.ddl.set(r.datos ?? null);
      this.errorDdl.set(r.error ?? null);
    } catch { /* aviso */ } finally { this.cargandoDdl.set(false); }
  }

  insertarSelect(t: TablaBd, ev?: Event) {
    ev?.stopPropagation();
    const motor = this.conexion()?.motor;
    const q = (n: string) => (motor === 'SqlServer' ? `[${n}]` : /^[a-z_][a-z0-9_$]*$/.test(n) || motor === 'Oracle' && /^[A-Z_][A-Z0-9_$#]*$/.test(n) ? n : `"${n}"`);
    const cols = this.ddl()?.nombre === t.nombre && this.ddl()?.esquema === t.esquema ? this.ddl()!.columnas.map((c) => q(c.nombre)).join(', ') : '*';
    this.sql.set(`SELECT ${cols}\nFROM ${q(t.esquema)}.${q(t.nombre)}`);
    this.detectarParametros();
  }

  copiar(texto: string) {
    navigator.clipboard?.writeText(texto).then(() => this.snack.open('Copiado al portapapeles', 'OK', { duration: 2000 }));
  }

  // ---------- Presentación ----------

  celda(v: unknown) { return v === null || v === undefined ? null : typeof v === 'object' ? JSON.stringify(v) : String(v); }
  iconoTabla(t: TablaBd) { return t.tipo === 'TABLE' ? 'table_chart' : t.tipo.includes('VIEW') ? 'preview' : 'dataset'; }
  etiquetaEtapa(e: ErrorExploracion) {
    return e.etapa === 'CONEXION' ? 'Error de conexión' : e.etapa === 'CONFIGURACION' ? 'Parámetros de conexión' : 'Error en la consulta';
  }
}
