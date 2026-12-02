import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { ControlStore } from '../../core/data/control-store.service';
import { Severidad } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';
import { Hallazgos, peorSeveridad } from '../../shared/hallazgos';

interface Nodo { id: string; x: number; y: number; w: number; h: number; titulo: string; sub: string; tipo: string; sev: Severidad | 'NEUTRO'; ruta?: unknown[]; info: string[]; }
interface Arista { de: string; a: string; etiqueta?: string; punteada?: boolean; }

const W = 210, H = 62, GAP_Y = 22;

@Component({
  selector: 'app-flujos',
  imports: [RouterLink, MatButtonToggleModule, MatSelectModule, MatFormFieldModule, MatButtonModule, MatIconModule, Encabezado, Hallazgos],
  templateUrl: './flujos.html',
  styleUrl: './flujos.scss',
})
export class Flujos {
  readonly s = inject(ControlStore);
  readonly vista = signal<'proceso' | 'mapa'>('proceso');
  readonly proceso = signal(Number(inject(ActivatedRoute).snapshot.queryParamMap.get('proceso')) || 1);
  readonly sel = signal<Nodo | null>(null);

  private sevConexion(id: number): Severidad {
    return peorSeveridad(this.s.diagnosticarConexion(this.s.conexion(id), 'x'));
  }

  readonly grafoProceso = computed(() => {
    const p = this.s.proceso(this.proceso());
    const nodos: Nodo[] = []; const aristas: Arista[] = [];
    if (!p) return { nodos, aristas, w: 0, h: 0 };
    const cfgs = this.s.configuracionesDe(p.idProceso);
    const colX = [20, 300, 580, 860];
    const origenes = [...new Set(cfgs.map((c) => c.idConexionOrigen))];
    const destinos = [...new Set(cfgs.map((c) => c.idConexionDestino))];
    const altoCfg = Math.max(cfgs.length, 1) * (H + GAP_Y);
    const yProceso = 20;
    nodos.push({ id: 'p', x: colX[1], y: yProceso, w: W, h: H, titulo: p.claveProceso, sub: `Proceso · ${p.activo ? 'activo' : 'inactivo'}`, tipo: 'proceso', sev: peorSeveridad(this.s.diagnosticarProceso(p)), ruta: ['/catalogos/procesos', p.idProceso], info: [p.nombre, `Correo: ${p.enviarCorreo ? 'sí' : 'no'}`, `Destinatarios: ${this.s.correosDe(p.idProceso).length}`] });
    const y0 = yProceso + H + 40;
    const centrar = (n: number, i: number) => y0 + (altoCfg - n * (H + GAP_Y)) / 2 + i * (H + GAP_Y);
    origenes.forEach((id, i) => { const c = this.s.conexion(id)!; nodos.push({ id: `o${id}`, x: colX[0], y: centrar(origenes.length, i), w: W, h: H, titulo: c.claveConexion, sub: `Origen · ${c.tipoConexion}`, tipo: 'conexion', sev: this.sevConexion(id), ruta: ['/catalogos/conexiones', id], info: [c.nombre, `${this.s.propiedadesDe(id).length} propiedades`, c.activo ? 'Activa' : 'Inactiva'] }); });
    destinos.forEach((id, i) => { const c = this.s.conexion(id)!; nodos.push({ id: `d${id}`, x: colX[2], y: centrar(destinos.length, i), w: W, h: H, titulo: c.claveConexion, sub: `Destino · ${c.tipoConexion}`, tipo: 'conexion', sev: this.sevConexion(id), ruta: ['/catalogos/conexiones', id], info: [c.nombre, `${this.s.propiedadesDe(id).length} propiedades`, c.activo ? 'Activa' : 'Inactiva'] }); });
    let yp = y0;
    cfgs.forEach((c, i) => {
      const y = y0 + i * (H + GAP_Y);
      nodos.push({ id: `c${c.idConfiguracion}`, x: colX[1], y, w: W, h: H, titulo: `${c.ordenEjecucion}. ${c.claveEntidad}`, sub: `${c.tipoTarea} · ${c.tipoCarga}`, tipo: 'configuracion', sev: peorSeveridad(this.s.diagnosticarConfiguracion(c)), ruta: ['/configuracion/configuraciones', c.idConfiguracion], info: [`${c.esquemaOrigen}.${c.objetoOrigen} → ${c.esquemaDestino}.${c.objetoDestino}`, c.expresionDelta ? `Delta: ${c.expresionDelta}` : 'Sin delta', c.preTruncate ? 'Pre-truncate' : ''] });
      aristas.push({ de: 'p', a: `c${c.idConfiguracion}`, punteada: true });
      aristas.push({ de: `o${c.idConexionOrigen}`, a: `c${c.idConfiguracion}`, etiqueta: 'extrae' });
      aristas.push({ de: `c${c.idConfiguracion}`, a: `d${c.idConexionDestino}`, etiqueta: 'carga' });
      const procs = this.s.procedimientosDe(c.idConfiguracion);
      if (c.ejecutaProcedure && !procs.length) {
        nodos.push({ id: `f${c.idConfiguracion}`, x: colX[3], y: Math.max(yp, y), w: W, h: H, titulo: 'Procedimiento faltante', sub: 'ejecuta_procedure = true', tipo: 'faltante', sev: 'ERROR', ruta: ['/configuracion/configuraciones', c.idConfiguracion], info: ['Regla SP-001'] });
        aristas.push({ de: `c${c.idConfiguracion}`, a: `f${c.idConfiguracion}`, punteada: true });
        yp = Math.max(yp, y) + H + GAP_Y;
      }
      for (const sp of procs) {
        nodos.push({ id: `s${sp.idConfiguracionProcedure}`, x: colX[3], y: Math.max(yp, y), w: W, h: H, titulo: sp.objetoEjecucion, sub: `Procedimiento #${sp.ordenEjecucion}`, tipo: 'procedimiento', sev: sp.activo ? 'CORRECTO' : 'ADVERTENCIA', ruta: ['/configuracion/configuraciones', c.idConfiguracion], info: [JSON.stringify(sp.parametrosEjecucion)] });
        aristas.push({ de: `c${c.idConfiguracion}`, a: `s${sp.idConfiguracionProcedure}`, etiqueta: 'después' });
        yp = Math.max(yp, y) + H + GAP_Y;
      }
    });
    const h = Math.max(...nodos.map((n) => n.y + n.h)) + 20;
    return { nodos, aristas, w: colX[3] + W + 20, h };
  });

  /** Mapa de dependencias: conexiones ↔ procesos, resaltando conexiones compartidas. */
  readonly grafoMapa = computed(() => {
    const nodos: Nodo[] = []; const aristas: Arista[] = [];
    const procesos = this.s.procesos();
    const conexiones = this.s.conexiones();
    conexiones.forEach((c, i) => {
      const procs = new Set(this.s.usosDeConexion(c.idConexion).map((u) => u.proceso?.idProceso));
      nodos.push({ id: `x${c.idConexion}`, x: 20, y: 20 + i * (H + GAP_Y), w: W + 40, h: H, titulo: c.claveConexion, sub: `${c.tipoConexion} · ${procs.size} proceso(s)${procs.size > 1 ? ' · compartida' : ''}`, tipo: procs.size > 1 ? 'compartida' : 'conexion', sev: this.sevConexion(c.idConexion), ruta: ['/catalogos/conexiones', c.idConexion], info: this.s.usosDeConexion(c.idConexion).map((u) => `${u.rol}: ${u.proceso?.claveProceso} / ${u.configuracion.claveEntidad}`) });
      for (const pid of procs) if (pid) aristas.push({ de: `x${c.idConexion}`, a: `p${pid}` });
    });
    const alto = conexiones.length * (H + GAP_Y);
    procesos.forEach((p, i) => nodos.push({ id: `p${p.idProceso}`, x: 520, y: 20 + (alto - procesos.length * (H + GAP_Y)) / 2 + i * (H + GAP_Y), w: W, h: H, titulo: p.claveProceso, sub: `${this.s.configuracionesDe(p.idProceso).length} configuraciones`, tipo: 'proceso', sev: peorSeveridad(this.s.diagnosticarProceso(p)), ruta: ['/catalogos/procesos', p.idProceso], info: [p.nombre] }));
    return { nodos, aristas, w: 520 + W + 20, h: Math.max(...nodos.map((n) => n.y + n.h)) + 20 };
  });

  readonly grafo = computed(() => (this.vista() === 'proceso' ? this.grafoProceso() : this.grafoMapa()));

  camino(a: Arista) {
    const g = this.grafo();
    const n1 = g.nodos.find((n) => n.id === a.de)!; const n2 = g.nodos.find((n) => n.id === a.a)!;
    if (!n1 || !n2) return '';
    if (a.de === 'p') { // proceso → configuraciones: línea vertical por la izquierda del bloque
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
    if (n.id.startsWith('c') || n.id.startsWith('f')) return this.s.diagnosticarConfiguracion(this.s.configuracion(Number(n.id.slice(1)))!).filter((h) => h.severidad !== 'CORRECTO');
    if (n.id === 'p' || n.id.startsWith('p')) return this.s.diagnosticarProceso(this.s.proceso(n.id === 'p' ? this.proceso() : Number(n.id.slice(1)))).filter((h) => h.severidad !== 'CORRECTO');
    if (/^[odx]/.test(n.id)) return this.s.diagnosticarConexion(this.s.conexion(Number(n.id.slice(1))), 'la conexión').filter((h) => h.severidad !== 'CORRECTO');
    return [];
  });
}
