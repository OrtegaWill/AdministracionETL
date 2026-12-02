import { Component, computed, effect, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { ControlStore } from '../../core/data/control-store.service';
import { problemaDe } from '../../core/api/api.interceptor';
import { GrafoDependencias, Hallazgo, NodoGrafo, Severidad } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';
import { Hallazgos, peorSeveridad } from '../../shared/hallazgos';

interface Nodo { id: string; x: number; y: number; w: number; h: number; titulo: string; sub: string; tipo: string; sev: Severidad | 'NEUTRO'; ruta?: unknown; info: string[]; tabla?: string; idRegistro?: number | null; }
interface Arista { de: string; a: string; etiqueta?: string; punteada?: boolean; vertical?: boolean; }
const TIPO: Record<string, string> = { conexion: 'Conexión', proceso: 'Proceso', configuracion: 'Configuración', procedimiento: 'Procedimiento', correos: 'Destinatarios', faltante: 'Dependencia faltante' };

const W = 210, H = 62, GAP_Y = 22;

@Component({
  selector: 'app-flujos',
  imports: [RouterLink, MatButtonToggleModule, MatSelectModule, MatFormFieldModule, MatButtonModule, MatIconModule, Encabezado, Hallazgos],
  templateUrl: './flujos.html',
  styleUrl: './flujos.scss',
})
export class Flujos {
  readonly s = inject(ControlStore);
  readonly vista = signal<'proceso' | 'conexion' | 'mapa'>('proceso');
  readonly proceso = signal(Number(inject(ActivatedRoute).snapshot.queryParamMap.get('proceso')) || 1);
  readonly sel = signal<Nodo | null>(null);

  private sevConexion(id: number): Severidad {
    return peorSeveridad(this.s.diagnosticarConexion(this.s.conexion(id), 'x'));
  }

  // ---------- Grafo de la API (proceso o conexión) ----------

  readonly conexion = signal(Number(inject(ActivatedRoute).snapshot.queryParamMap.get('conexion')) || 1);
  readonly datos = signal<GrafoDependencias | null>(null);
  readonly error = signal('');

  constructor() {
    // Los enlaces a /flujos?proceso=… o ?conexion=… cambian la vista aunque la pantalla ya esté abierta.
    inject(ActivatedRoute).queryParamMap.pipe(takeUntilDestroyed()).subscribe((q) => {
      if (q.get('conexion')) { this.vista.set('conexion'); this.conexion.set(Number(q.get('conexion'))); this.sel.set(null); }
      else if (q.get('proceso')) { this.vista.set('proceso'); this.proceso.set(Number(q.get('proceso'))); this.sel.set(null); }
    });
    effect(() => {
      const vista = this.vista();
      if (vista === 'mapa') return;
      const id = vista === 'proceso' ? this.proceso() : this.conexion();
      this.s.diagnostico(); // se vuelve a pedir cuando cambian los datos
      this.s.grafo(vista, id).then((g) => { this.datos.set(g); this.error.set(''); })
        .catch((e) => { this.datos.set(null); this.error.set(problemaDe(e).title ?? 'No se pudo cargar el grafo'); });
    });
  }

  /** Columna de cada nodo. Proceso: origen · proceso/configuraciones · destino · procedimientos. Conexión: procesos · configuraciones · conexión · procedimientos. */
  private columna(n: NodoGrafo, g: GrafoDependencias): number {
    if (g.tipo === 'conexion') return { proceso: 0, configuracion: 1, conexion: 2 }[n.tipo as string] ?? 3;
    if (n.tipo === 'conexion') return g.aristas.some((a) => a.de === n.id && a.relacion === 'R4') ? 0 : 2;
    return n.tipo === 'proceso' || n.tipo === 'configuracion' ? 1 : 3;
  }

  readonly grafoApi = computed(() => {
    const g = this.datos();
    const nodos: Nodo[] = []; const aristas: Arista[] = [];
    if (!g) return { nodos, aristas, w: 0, h: 0 };
    const colX = [20, 300, 580, 860];
    const cols: NodoGrafo[][] = [[], [], [], []];
    for (const n of g.nodos) cols[this.columna(n, g)].push(n);
    const yIni = g.tipo === 'proceso' ? 20 + H + 40 : 20;
    const alto = Math.max(...cols.map((c) => c.filter((n) => n.tipo !== 'proceso' || g.tipo !== 'proceso').length), 1) * (H + GAP_Y);
    cols.forEach((col, ci) => {
      const resto = col.filter((n) => !(g.tipo === 'proceso' && n.tipo === 'proceso'));
      const y0 = ci === 1 || ci === 3 ? yIni : yIni + (alto - resto.length * (H + GAP_Y)) / 2;
      for (const n of col) {
        const y = g.tipo === 'proceso' && n.tipo === 'proceso' ? 20 : y0 + resto.indexOf(n) * (H + GAP_Y);
        nodos.push({ id: n.id, x: colX[ci], y, w: W, h: H, titulo: n.titulo, sub: n.subtitulo, tipo: n.tipo, sev: n.severidad, ruta: n.ruta ?? undefined,
          info: [TIPO[n.tipo] ?? n.tipo, n.activo ? 'Activo' : 'Inactivo', n.hallazgos ? `${n.hallazgos} hallazgo(s) por revisar` : 'Sin pendientes', n.tabla],
          tabla: n.tabla, idRegistro: n.idRegistro });
      }
    });
    for (const a of g.aristas) aristas.push({ de: a.de, a: a.a, etiqueta: a.relacion === 'R3' ? undefined : a.etiqueta, punteada: ['R2', 'R3'].includes(a.relacion) || a.etiqueta === 'falta', vertical: g.tipo === 'proceso' && a.relacion === 'R3' });
    return { nodos, aristas, w: colX[3] + W + 20, h: Math.max(...nodos.map((n) => n.y + n.h), 0) + 20 };
  });

  /** Mapa de dependencias: conexiones ↔ procesos, resaltando conexiones compartidas. */
  readonly grafoMapa = computed(() => {
    const nodos: Nodo[] = []; const aristas: Arista[] = [];
    const procesos = this.s.procesos();
    const conexiones = this.s.conexiones();
    conexiones.forEach((c, i) => {
      const procs = new Set(this.s.usosDeConexion(c.idConexion).map((u) => u.proceso?.idProceso));
      nodos.push({ id: `x${c.idConexion}`, x: 20, y: 20 + i * (H + GAP_Y), w: W + 40, h: H, titulo: c.claveConexion, sub: `${c.tipoConexion} · ${procs.size} proceso(s)${procs.size > 1 ? ' · compartida' : ''}`, tipo: procs.size > 1 ? 'compartida' : 'conexion', sev: this.sevConexion(c.idConexion), ruta: ['/catalogos/conexiones', c.idConexion], tabla: 'etl_conexion', idRegistro: c.idConexion, info: this.s.usosDeConexion(c.idConexion).map((u) => `${u.rol}: ${u.proceso?.claveProceso} / ${u.configuracion.claveEntidad}`) });
      for (const pid of procs) if (pid) aristas.push({ de: `x${c.idConexion}`, a: `p${pid}` });
    });
    const alto = conexiones.length * (H + GAP_Y);
    procesos.forEach((p, i) => nodos.push({ id: `p${p.idProceso}`, x: 520, y: 20 + (alto - procesos.length * (H + GAP_Y)) / 2 + i * (H + GAP_Y), w: W, h: H, titulo: p.claveProceso, sub: `${this.s.configuracionesDe(p.idProceso).length} configuraciones`, tipo: 'proceso', sev: peorSeveridad(this.s.diagnosticarProceso(p)), ruta: ['/catalogos/procesos', p.idProceso], tabla: 'etl_proceso', idRegistro: p.idProceso, info: [p.nombre] }));
    return { nodos, aristas, w: 520 + W + 20, h: Math.max(...nodos.map((n) => n.y + n.h)) + 20 };
  });

  readonly grafo = computed(() => (this.vista() === 'mapa' ? this.grafoMapa() : this.grafoApi()));

  camino(a: Arista) {
    const g = this.grafo();
    const n1 = g.nodos.find((n) => n.id === a.de)!; const n2 = g.nodos.find((n) => n.id === a.a)!;
    if (!n1 || !n2) return '';
    if (a.vertical) { // proceso → configuraciones: línea vertical por la izquierda del bloque
      const x = n1.x - 16; return `M ${n1.x} ${n1.y + n1.h / 2} L ${x} ${n1.y + n1.h / 2} L ${x} ${n2.y + n2.h / 2} L ${n2.x} ${n2.y + n2.h / 2}`;
    }
    const x1 = n1.x + n1.w, y1 = n1.y + n1.h / 2, x2 = n2.x, y2 = n2.y + n2.h / 2, m = (x1 + x2) / 2;
    return `M ${x1} ${y1} C ${m} ${y1}, ${m} ${y2}, ${x2} ${y2}`;
  }
  medio(a: Arista) {
    const g = this.grafo();
    const n1 = g.nodos.find((n) => n.id === a.de)!; const n2 = g.nodos.find((n) => n.id === a.a)!;
    return { x: (n1.x + n1.w + n2.x) / 2, y: (n1.y + n1.h / 2 + n2.y + n2.h / 2) / 2 - 4 };
  }
  hallazgosSel = computed(() => {
    const n = this.sel();
    if (!n) return [];
    const id = n.idRegistro ?? Number(n.id.slice(1));
    const pend = (h: Hallazgo[]) => h.filter((x) => x.severidad !== 'CORRECTO' && x.severidad !== 'NO_APLICA');
    if (n.tipo === 'faltante') return pend(this.s.diagnosticarConfiguracion(this.s.configuracion(Number(n.id.slice(2)))!)).filter((h) => h.regla.startsWith('SP'));
    switch (n.tabla) {
      case 'etl_configuracion': { const c = this.s.configuracion(id); return c ? pend(this.s.diagnosticarConfiguracion(c)) : []; }
      case 'etl_proceso': return pend(this.s.diagnosticarProceso(this.s.proceso(id)));
      case 'etl_conexion': return pend(this.s.diagnosticarConexion(this.s.conexion(id), 'la conexión'));
      default: return [];
    }
  });
}
