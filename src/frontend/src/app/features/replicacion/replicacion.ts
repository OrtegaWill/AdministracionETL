import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatRadioModule } from '@angular/material/radio';
import { MatStepperModule } from '@angular/material/stepper';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ControlStore } from '../../core/data/control-store.service';
import { OperadorService } from '../../core/layout/operador.service';
import { Hallazgo } from '../../core/models/control.models';
import { Encabezado } from '../../shared/encabezado';
import { Hallazgos } from '../../shared/hallazgos';
import { Estado } from '../../shared/estado';

type Tabla = 'conexion' | 'proceso' | 'configuracion';
type Politica = 'NuevoId' | 'Conservar' | 'DebeCambiar' | 'Sugerir' | 'Relacion' | 'Auditoria' | 'Revisar';

interface Campo { columna: string; etiqueta: string; politica: Politica; original: unknown; propuesto: string; }
interface Hijo { id: number; tabla: string; descripcion: string; detalle: string; incluir: boolean; sensible?: boolean; }

const ACCION: Record<Politica, string> = {
  NuevoId: 'Generar (BD)', Conservar: 'Copiar', DebeCambiar: 'Debe cambiar', Sugerir: 'Cambiar (sugerido)',
  Relacion: 'Conservar o reasignar', Auditoria: 'Automático (BD)', Revisar: 'Copiar y revisar',
};

/** PROTOTIPO del motor de replicación (documentacion/05). Las políticas por columna vivirán en el backend. */
@Component({
  selector: 'app-replicacion',
  imports: [FormsModule, MatButtonModule, MatIconModule, MatSelectModule, MatFormFieldModule, MatInputModule, MatCheckboxModule, MatRadioModule, MatStepperModule, MatTooltipModule, Encabezado, Hallazgos, Estado],
  templateUrl: './replicacion.html',
  styleUrl: './replicacion.scss',
})
export class Replicacion {
  readonly s = inject(ControlStore);
  readonly operador = inject(OperadorService);
  private readonly qp = inject(ActivatedRoute).snapshot.queryParamMap;

  readonly tabla = signal<Tabla>((this.qp.get('tabla') as Tabla) ?? 'conexion');
  readonly idOrigen = signal<number | null>(Number(this.qp.get('id')) || null);
  readonly alcance = signal<string>('completo');
  readonly procesoDestino = signal<number | null>(null);
  readonly crearInactivo = signal(true);
  readonly campos = signal<Campo[]>([]);
  readonly hijos = signal<Hijo[]>([]);
  readonly resultado = signal<{ nuevos: string[]; reutilizados: string[] } | null>(null);

  readonly registros = computed(() => {
    switch (this.tabla()) {
      case 'conexion': return this.s.conexiones().map((c) => ({ id: c.idConexion, texto: `${c.claveConexion} · ${c.tipoConexion}` }));
      case 'proceso': return this.s.procesos().map((p) => ({ id: p.idProceso, texto: `${p.claveProceso} · ${p.nombre}` }));
      default: return this.s.configuraciones().map((c) => ({ id: c.idConfiguracion, texto: `${this.s.proceso(c.idProceso)?.claveProceso} / ${c.claveEntidad}` }));
    }
  });

  readonly alcances = computed(() => ({
    conexion: [{ v: 'solo', t: 'Solo la conexión' }, { v: 'completo', t: 'Conexión + propiedades seleccionadas' }],
    proceso: [{ v: 'solo', t: 'Solo el proceso' }, { v: 'correos', t: 'Proceso + destinatarios' }, { v: 'configs', t: 'Proceso + configuraciones' }, { v: 'completo', t: 'Completo (destinatarios, configuraciones y procedimientos)' }],
    configuracion: [{ v: 'solo', t: 'Solo la configuración' }, { v: 'completo', t: 'Configuración + procedimientos' }],
  })[this.tabla()]);

  constructor() {
    if (this.idOrigen()) this.preparar();
  }

  cambiarTabla(t: Tabla) { this.tabla.set(t); this.idOrigen.set(null); this.campos.set([]); this.hijos.set([]); this.resultado.set(null); }

  preparar() {
    const id = this.idOrigen();
    if (!id) return;
    this.resultado.set(null);
    const sufijo = '_COPIA';
    if (this.tabla() === 'conexion') {
      const c = this.s.conexion(id)!;
      this.campos.set([
        { columna: 'id_conexion', etiqueta: 'ID', politica: 'NuevoId', original: c.idConexion, propuesto: '(nuevo)' },
        { columna: 'clave_conexion', etiqueta: 'Clave', politica: 'DebeCambiar', original: c.claveConexion, propuesto: c.claveConexion + sufijo },
        { columna: 'nombre', etiqueta: 'Nombre', politica: 'Sugerir', original: c.nombre, propuesto: c.nombre + ' (copia)' },
        { columna: 'tipo_conexion', etiqueta: 'Tipo', politica: 'Conservar', original: c.tipoConexion, propuesto: c.tipoConexion },
        { columna: 'descripcion', etiqueta: 'Descripción', politica: 'Conservar', original: c.descripcion, propuesto: c.descripcion ?? '' },
        { columna: 'fecha_alta / usuario_alta', etiqueta: 'Auditoría', politica: 'Auditoria', original: `${c.usuarioAlta} · ${c.fechaAlta?.slice(0, 10)}`, propuesto: '(BD)' },
      ]);
      this.hijos.set(this.s.propiedadesDe(id).map((p) => {
        const sensible = this.s.reglas().sensibles.includes(p.nombrePropiedad.toLowerCase());
        return { id: p.idPropiedad, tabla: 'etl_conexion_propiedad', descripcion: p.nombrePropiedad, detalle: p.valorPropiedad || '(vacío)', incluir: !sensible, sensible };
      }));
    } else if (this.tabla() === 'proceso') {
      const p = this.s.proceso(id)!;
      this.campos.set([
        { columna: 'id_proceso', etiqueta: 'ID', politica: 'NuevoId', original: p.idProceso, propuesto: '(nuevo)' },
        { columna: 'clave_proceso', etiqueta: 'Clave', politica: 'DebeCambiar', original: p.claveProceso, propuesto: p.claveProceso + sufijo },
        { columna: 'nombre', etiqueta: 'Nombre', politica: 'Sugerir', original: p.nombre, propuesto: p.nombre + ' (copia)' },
        { columna: 'descripcion', etiqueta: 'Descripción', politica: 'Conservar', original: p.descripcion, propuesto: p.descripcion ?? '' },
        { columna: 'enviar_correo', etiqueta: 'Envía correo', politica: 'Conservar', original: p.enviarCorreo, propuesto: String(p.enviarCorreo) },
        { columna: 'enviar_correo_diario', etiqueta: 'Correo diario', politica: 'Conservar', original: p.enviarCorreoDiario, propuesto: String(p.enviarCorreoDiario) },
        { columna: 'fecha_creacion / fecha_alta', etiqueta: 'Auditoría', politica: 'Auditoria', original: p.fechaAlta?.slice(0, 10), propuesto: '(BD)' },
      ]);
      this.hijos.set([
        ...this.s.correosDe(id).map((c) => ({ id: c.idProcesoCorreo, tabla: 'etl_proceso_correo', descripcion: `${c.tipo} ${c.correo}`, detalle: c.activo ? 'activo' : 'inactivo', incluir: c.activo })),
        ...this.s.configuracionesDe(id).map((c) => ({ id: c.idConfiguracion, tabla: 'etl_configuracion', descripcion: c.claveEntidad, detalle: `${c.tipoCarga} · reutiliza conexiones ${this.s.conexion(c.idConexionOrigen)?.claveConexion} → ${this.s.conexion(c.idConexionDestino)?.claveConexion}`, incluir: true })),
        ...this.s.configuracionesDe(id).flatMap((c) => this.s.procedimientosDe(c.idConfiguracion).map((sp) => ({ id: sp.idConfiguracionProcedure, tabla: 'etl_configuracion_procedure', descripcion: `${c.claveEntidad} #${sp.ordenEjecucion} ${sp.objetoEjecucion}`, detalle: 'parámetros a revisar', incluir: true }))),
      ]);
    } else {
      const c = this.s.configuracion(id)!;
      this.procesoDestino.set(c.idProceso);
      this.campos.set([
        { columna: 'id_configuracion', etiqueta: 'ID', politica: 'NuevoId', original: c.idConfiguracion, propuesto: '(nuevo)' },
        { columna: 'id_proceso', etiqueta: 'Proceso', politica: 'Relacion', original: this.s.proceso(c.idProceso)?.claveProceso, propuesto: this.s.proceso(c.idProceso)?.claveProceso ?? '' },
        { columna: 'clave_entidad', etiqueta: 'Clave de entidad', politica: 'DebeCambiar', original: c.claveEntidad, propuesto: c.claveEntidad + sufijo },
        { columna: 'orden_ejecucion', etiqueta: 'Orden', politica: 'Sugerir', original: c.ordenEjecucion, propuesto: String(Math.max(...this.s.configuracionesDe(c.idProceso).map((x) => x.ordenEjecucion)) + 1) },
        { columna: 'id_conexion_origen', etiqueta: 'Conexión origen', politica: 'Relacion', original: this.s.conexion(c.idConexionOrigen)?.claveConexion, propuesto: this.s.conexion(c.idConexionOrigen)?.claveConexion ?? '' },
        { columna: 'esquema_origen / objeto_origen', etiqueta: 'Origen', politica: 'Conservar', original: `${c.esquemaOrigen}.${c.objetoOrigen}`, propuesto: `${c.esquemaOrigen}.${c.objetoOrigen}` },
        { columna: 'query_origen', etiqueta: 'Query', politica: 'Revisar', original: c.queryOrigen, propuesto: c.queryOrigen ?? '' },
        { columna: 'id_conexion_destino', etiqueta: 'Conexión destino', politica: 'Relacion', original: this.s.conexion(c.idConexionDestino)?.claveConexion, propuesto: this.s.conexion(c.idConexionDestino)?.claveConexion ?? '' },
        { columna: 'esquema_destino / objeto_destino', etiqueta: 'Destino', politica: 'Revisar', original: `${c.esquemaDestino}.${c.objetoDestino}`, propuesto: `${c.esquemaDestino}.${c.objetoDestino}` },
        { columna: 'tipo_carga', etiqueta: 'Tipo de carga', politica: 'Conservar', original: c.tipoCarga, propuesto: c.tipoCarga },
        { columna: 'expresion_delta', etiqueta: 'Expresión delta', politica: 'Revisar', original: c.expresionDelta, propuesto: c.expresionDelta ?? '' },
        { columna: 'batch_size', etiqueta: 'Batch size', politica: 'Conservar', original: c.batchSize, propuesto: String(c.batchSize ?? '') },
        { columna: 'tipo_tarea', etiqueta: 'Tipo de tarea', politica: 'Conservar', original: c.tipoTarea, propuesto: c.tipoTarea },
        { columna: 'ejecuta_procedure', etiqueta: 'Ejecuta procedure', politica: 'Conservar', original: c.ejecutaProcedure, propuesto: String(c.ejecutaProcedure) },
      ]);
      this.hijos.set(this.s.procedimientosDe(id).map((sp) => ({ id: sp.idConfiguracionProcedure, tabla: 'etl_configuracion_procedure', descripcion: `#${sp.ordenEjecucion} ${sp.objetoEjecucion}`, detalle: JSON.stringify(sp.parametrosEjecucion), incluir: true })));
    }
  }

  editar(i: number, valor: string) { this.campos.update((l) => l.map((c, j) => (j === i ? { ...c, propuesto: valor } : c))); }
  alternarHijo(i: number) { this.hijos.update((l) => l.map((h, j) => (j === i ? { ...h, incluir: !h.incluir } : h))); }

  validacion(c: Campo): { sev: string; msg: string } {
    const v = c.propuesto.trim();
    if (c.politica === 'DebeCambiar') {
      if (!v) return { sev: 'ERROR', msg: 'Obligatorio' };
      if (v === String(c.original) && !(this.tabla() === 'configuracion' && this.procesoDestino() !== this.s.configuracion(this.idOrigen()!)?.idProceso)) return { sev: 'ERROR', msg: 'Igual al original: violaría UNIQUE' };
      const existe = this.tabla() === 'conexion' ? this.s.conexiones().some((x) => x.claveConexion === v)
        : this.tabla() === 'proceso' ? this.s.procesos().some((x) => x.claveProceso === v)
        : this.s.configuracionesDe(this.procesoDestino() ?? 0).some((x) => x.claveEntidad === v);
      return existe ? { sev: 'ERROR', msg: 'Ya existe' } : { sev: 'CORRECTO', msg: 'Disponible' };
    }
    if (c.politica === 'Revisar' && v && v === String(c.original ?? '')) return { sev: 'ADVERTENCIA', msg: 'Igual al original; revisa que apunte al objeto correcto' };
    return { sev: 'CORRECTO', msg: '' };
  }

  readonly errores = computed(() => this.campos().filter((c) => this.validacion(c).sev === 'ERROR').length);

  readonly diagnostico = computed<Hallazgo[]>(() => {
    const h: Hallazgo[] = [];
    const id = this.idOrigen();
    if (!id) return h;
    if (this.tabla() === 'conexion') {
      const c = this.s.conexion(id)!;
      const incluidas = this.hijos().filter((x) => x.incluir).map((x) => x.descripcion.toLowerCase());
      const regla = this.s.reglas().tipos[c.tipoConexion];
      for (const r of regla?.requeridas ?? []) {
        const ok = [r.nombre, ...(r.alias ?? [])].some((n) => incluidas.includes(n));
        h.push(ok ? { regla: 'PROP-002', severidad: 'CORRECTO', titulo: `Incluye "${r.nombre}"`, tabla: 'etl_conexion_propiedad', porQue: 'Requerida por el tipo.' }
          : { regla: 'PROP-002', severidad: this.alcance() === 'solo' ? 'PENDIENTE' : 'ERROR', titulo: `La réplica no tendrá "${r.nombre}"`, tabla: 'etl_conexion_propiedad', porQue: `${c.tipoConexion} la requiere; captúrala o márcala para copiar.` });
      }
      const sensibles = this.hijos().filter((x) => x.sensible && !x.incluir);
      if (sensibles.length) h.push({ regla: 'D3', severidad: 'PENDIENTE', titulo: `${sensibles.map((x) => x.descripcion).join(', ')} no se copiará`, tabla: 'etl_conexion_propiedad', porQue: 'Las propiedades sensibles requieren decisión explícita. Márcala o captura un valor nuevo después.' });
    } else if (this.tabla() === 'configuracion') {
      const c = this.s.configuracion(id)!;
      const procs = this.hijos().filter((x) => x.incluir).length;
      if (c.ejecutaProcedure && (this.alcance() === 'solo' || !procs)) h.push({ regla: 'SP-001', severidad: 'ERROR', titulo: 'La réplica tendrá ejecuta_procedure = true sin procedimientos', tabla: 'etl_configuracion_procedure', porQue: 'Incluye los procedimientos o desactiva la bandera.' });
      h.push(...this.s.diagnosticarConexion(this.s.conexion(c.idConexionOrigen), 'origen').filter((x) => x.severidad !== 'CORRECTO'));
      if (this.hijos().some((x) => x.incluir)) h.push({ regla: 'SP-006', severidad: 'ADVERTENCIA', titulo: 'Revisa los parámetros de los procedimientos copiados', tabla: 'etl_configuracion_procedure', porQue: 'Suelen nombrar tablas del original (p_tabla_landing, p_tabla_staging).' });
    } else {
      const p = this.s.proceso(id)!;
      h.push(...this.s.diagnosticarProceso(p).filter((x) => x.severidad !== 'CORRECTO'));
      if (this.alcance() === 'completo' || this.alcance() === 'configs') h.push({ regla: 'CFG-015', severidad: 'ADVERTENCIA', titulo: 'Las configuraciones copiadas escribirán en los mismos destinos', tabla: 'etl_configuracion', porQue: 'Reasigna los objetos de destino si el nuevo proceso no debe compartirlos.' });
    }
    if (!h.length) h.push({ regla: 'PLAN', severidad: 'CORRECTO', titulo: 'Sin hallazgos', tabla: '—', porQue: 'La réplica sería funcional.' });
    return h;
  });

  readonly plan = computed(() => {
    const ops: string[] = [];
    const principal = { conexion: 'etl_conexion', proceso: 'etl_proceso', configuracion: 'etl_configuracion' }[this.tabla()];
    const clave = this.campos().find((c) => c.politica === 'DebeCambiar')?.propuesto;
    ops.push(`INSERT ${principal} ${clave}${this.crearInactivo() ? ' (inactivo)' : ''} → $nuevo`);
    if (this.alcance() !== 'solo') {
      for (const h of this.hijos().filter((x) => x.incluir)) {
        if (this.tabla() === 'proceso' && this.alcance() === 'correos' && h.tabla !== 'etl_proceso_correo') continue;
        if (this.tabla() === 'proceso' && this.alcance() === 'configs' && h.tabla === 'etl_proceso_correo') continue;
        ops.push(`INSERT ${h.tabla} ${h.descripcion} (relación → $nuevo)`);
      }
    }
    return ops;
  });

  ejecutar() {
    const nuevos = this.plan().map((p, i) => `${p.split(' ')[1]} #${900 + i}`);
    const reutilizados = this.tabla() === 'proceso' ? [...new Set(this.s.configuracionesDe(this.idOrigen()!).flatMap((c) => [c.idConexionOrigen, c.idConexionDestino]))].map((id) => `etl_conexion ${this.s.conexion(id)?.claveConexion}`) : [];
    this.resultado.set({ nuevos, reutilizados });
  }

  texto(v: unknown) { return v === null || v === undefined || v === '' ? '—' : String(v); }
  accion(p: Politica) { return ACCION[p]; }
}
