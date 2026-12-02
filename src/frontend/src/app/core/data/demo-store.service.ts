// PROTOTIPO (Fase 2): almacén en memoria con datos DEMO.
// El diagnóstico aquí es una muestra visual de las reglas de documentacion/04; en la Fase 4
// las reglas viven solo en el backend (C#) y Angular solo muestra los hallazgos.
import { Injectable, computed, signal } from '@angular/core';
import {
  DEMO_BITACORA, DEMO_BLOQUEOS, DEMO_CHECKPOINTS, DEMO_CONEXIONES, DEMO_CONFIGURACIONES, DEMO_CORREOS,
  DEMO_DETALLES, DEMO_EJECUCIONES, DEMO_ERRORES, DEMO_NOTIFICACIONES, DEMO_PROCEDIMIENTOS, DEMO_PROCESOS,
  DEMO_PROPIEDADES, DEMO_REGLAS,
} from './demo-data';
import { Conexion, Configuracion, Hallazgo, Proceso } from '../models/control.models';

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

@Injectable({ providedIn: 'root' })
export class DemoStore {
  readonly conexiones = signal(DEMO_CONEXIONES);
  readonly propiedades = signal(DEMO_PROPIEDADES);
  readonly procesos = signal(DEMO_PROCESOS);
  readonly correos = signal(DEMO_CORREOS);
  readonly configuraciones = signal(DEMO_CONFIGURACIONES);
  readonly procedimientos = signal(DEMO_PROCEDIMIENTOS);
  readonly ejecuciones = signal(DEMO_EJECUCIONES);
  readonly detalles = signal(DEMO_DETALLES);
  readonly errores = signal(DEMO_ERRORES);
  readonly checkpoints = signal(DEMO_CHECKPOINTS);
  readonly notificaciones = signal(DEMO_NOTIFICACIONES);
  readonly bloqueos = signal(DEMO_BLOQUEOS);
  readonly reglas = signal(DEMO_REGLAS);
  readonly bitacora = signal(DEMO_BITACORA);

  conexion(id: number) { return this.conexiones().find((c) => c.idConexion === id); }
  proceso(id: number) { return this.procesos().find((p) => p.idProceso === id); }
  configuracion(id: number) { return this.configuraciones().find((c) => c.idConfiguracion === id); }
  propiedadesDe(id: number) { return this.propiedades().filter((p) => p.idConexion === id); }
  correosDe(id: number) { return this.correos().filter((c) => c.idProceso === id); }
  configuracionesDe(idProceso: number) {
    return this.configuraciones().filter((c) => c.idProceso === idProceso).sort((a, b) => a.ordenEjecucion - b.ordenEjecucion);
  }
  procedimientosDe(idConfiguracion: number) {
    return this.procedimientos().filter((p) => p.idConfiguracion === idConfiguracion).sort((a, b) => a.ordenEjecucion - b.ordenEjecucion);
  }

  /** Dependencias inversas de una conexión (documentacion/03 §3.4). */
  usosDeConexion(id: number) {
    const usos: { rol: string; configuracion: Configuracion; proceso?: Proceso }[] = [];
    for (const c of this.configuraciones()) {
      if (c.idConexionOrigen === id) usos.push({ rol: 'ORIGEN', configuracion: c, proceso: this.proceso(c.idProceso) });
      if (c.idConexionDestino === id) usos.push({ rol: 'DESTINO', configuracion: c, proceso: this.proceso(c.idProceso) });
    }
    for (const s of this.procedimientos().filter((p) => p.idConexion === id)) {
      const c = this.configuracion(s.idConfiguracion)!;
      usos.push({ rol: 'PROCEDIMIENTO', configuracion: c, proceso: this.proceso(c.idProceso) });
    }
    return usos;
  }

  // ---------------- Diagnóstico (muestra) ----------------

  diagnosticarConexion(cx: Conexion | undefined, rol: string): Hallazgo[] {
    if (!cx) return [{ regla: 'CNX-001', severidad: 'ERROR', titulo: `No existe la conexión de ${rol}`, tabla: 'etl_conexion', porQue: 'La configuración apunta a una conexión inexistente.' }];
    const h: Hallazgo[] = [];
    const ruta = `/catalogos/conexiones/${cx.idConexion}`;
    h.push(cx.activo
      ? { regla: 'CNX-002', severidad: 'CORRECTO', titulo: `Conexión de ${rol} ${cx.claveConexion} activa`, tabla: 'etl_conexion', porQue: 'El motor solo puede usar conexiones activas.' }
      : { regla: 'CNX-002', severidad: 'ERROR', titulo: `La conexión de ${rol} ${cx.claveConexion} está inactiva`, tabla: 'etl_conexion', porQue: 'Una configuración activa no puede usar una conexión inactiva.', alternativas: ['Activar la conexión', 'Seleccionar otra conexión del mismo tipo', 'Replicar la conexión'], accion: { etiqueta: 'Abrir conexión', ruta } });
    const props = this.propiedadesDe(cx.idConexion);
    const regla = this.reglas().tipos[cx.tipoConexion];
    if (props.length === 0) {
      h.push({ regla: 'PROP-001', severidad: regla ? 'ERROR' : 'ADVERTENCIA', titulo: `${cx.claveConexion} no tiene propiedades`, tabla: 'etl_conexion_propiedad', porQue: `El tipo ${cx.tipoConexion} necesita parámetros de conexión.`, alternativas: ['Capturar las propiedades requeridas', 'Copiarlas de otra conexión del mismo tipo'], accion: { etiqueta: 'Agregar propiedades', ruta } });
    }
    if (regla) {
      const nombres = props.map((p) => p.nombrePropiedad.toLowerCase());
      for (const r of regla.requeridas) {
        const candidatos = [r.nombre, ...(r.alias ?? [])];
        const p = props.find((x) => candidatos.includes(x.nombrePropiedad.toLowerCase()));
        if (!p) {
          if (props.length) h.push({ regla: 'PROP-002', severidad: 'ERROR', titulo: `Falta la propiedad "${r.nombre}" en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: `Es requerida para ${cx.tipoConexion} (regla ${regla.origen === 'DOC' ? 'documentada' : 'propuesta'}).`, accion: { etiqueta: 'Agregar propiedad', ruta } });
        } else if (!p.valorPropiedad) {
          h.push({ regla: 'PROP-003', severidad: 'ERROR', titulo: `"${p.nombrePropiedad}" está vacía en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: 'Una propiedad requerida sin valor deja la conexión inutilizable.', accion: { etiqueta: 'Editar propiedad', ruta } });
        } else if (r.formato === 'entero' && !/^\d+$/.test(p.valorPropiedad)) {
          h.push({ regla: 'PROP-007', severidad: 'ADVERTENCIA', titulo: `"${p.nombrePropiedad}" no es numérico en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: 'Se esperaba un número entero.' });
        }
        if (p && p.nombrePropiedad.toLowerCase() !== r.nombre) {
          h.push({ regla: 'PROP-002', severidad: 'CORRECTO', titulo: `"${p.nombrePropiedad}" se acepta como alias de "${r.nombre}"`, tabla: 'etl_conexion_propiedad', porQue: 'La documentación usa ambos nombres (inconsistencia I-8).' });
        }
      }
      const dup = nombres.filter((n, i) => nombres.indexOf(n) !== i);
      for (const d of new Set(dup)) h.push({ regla: 'PROP-004', severidad: 'ADVERTENCIA', titulo: `Propiedad "${d}" duplicada en ${cx.claveConexion}`, tabla: 'etl_conexion_propiedad', porQue: 'La BD lo permite, pero el motor podría tomar cualquiera de los dos valores.', accion: { etiqueta: 'Revisar propiedades', ruta } });
    } else {
      h.push({ regla: 'CNX-005', severidad: 'ADVERTENCIA', titulo: `Tipo ${cx.tipoConexion} sin reglas en el JSON`, tabla: 'config', porQue: 'No se pueden verificar sus propiedades requeridas.', accion: { etiqueta: 'Editar reglas', ruta: '/ajustes' } });
    }
    if (!h.some((x) => x.regla.startsWith('PROP') && x.severidad !== 'CORRECTO') && props.length) {
      h.push({ regla: 'PROP-002', severidad: 'CORRECTO', titulo: `Propiedades de ${cx.claveConexion} completas`, tabla: 'etl_conexion_propiedad', porQue: `Cumple las requeridas para ${cx.tipoConexion}.` });
    }
    return h;
  }

  diagnosticarProceso(p: Proceso | undefined): Hallazgo[] {
    if (!p) return [{ regla: 'PRC-001', severidad: 'ERROR', titulo: 'El proceso no existe', tabla: 'etl_proceso', porQue: 'Toda configuración pertenece a un proceso.' }];
    const h: Hallazgo[] = [];
    const ruta = `/catalogos/procesos/${p.idProceso}`;
    h.push(p.activo
      ? { regla: 'PRC-002', severidad: 'CORRECTO', titulo: `Proceso ${p.claveProceso} activo`, tabla: 'etl_proceso', porQue: 'El proceso habilita la ejecución global.' }
      : { regla: 'PRC-002', severidad: 'ADVERTENCIA', titulo: `El proceso ${p.claveProceso} está inactivo`, tabla: 'etl_proceso', porQue: 'Sus configuraciones no se ejecutarán hasta activarlo.', accion: { etiqueta: 'Abrir proceso', ruta } });
    const correos = this.correosDe(p.idProceso);
    if (!p.enviarCorreo && !p.enviarCorreoDiario) {
      h.push({ regla: 'COR-006', severidad: 'NO_APLICA', titulo: 'Notificaciones por correo', tabla: 'etl_proceso_correo', porQue: 'El proceso no tiene activadas las banderas de envío.' });
    } else {
      const activos = correos.filter((c) => c.activo);
      if (!activos.length) h.push({ regla: 'COR-001', severidad: 'ADVERTENCIA', titulo: `${p.claveProceso} envía correo pero no tiene destinatarios activos`, tabla: 'etl_proceso_correo', porQue: 'enviar_correo o enviar_correo_diario están activos.', alternativas: ['Agregar destinatarios', 'Desactivar el envío de correo'], accion: { etiqueta: 'Agregar destinatarios', ruta } });
      else if (!activos.some((c) => c.tipo === 'TO')) h.push({ regla: 'COR-002', severidad: 'ADVERTENCIA', titulo: 'No hay destinatario TO activo', tabla: 'etl_proceso_correo', porQue: 'Solo hay copias (CC/BCC).', accion: { etiqueta: 'Revisar destinatarios', ruta } });
      else h.push({ regla: 'COR-001', severidad: 'CORRECTO', titulo: `${activos.length} destinatario(s) activo(s)`, tabla: 'etl_proceso_correo', porQue: 'El proceso tiene a quién notificar.' });
    }
    for (const c of correos.filter((x) => !EMAIL.test(x.correo))) {
      h.push({ regla: 'COR-003', severidad: 'ADVERTENCIA', titulo: `Correo inválido: "${c.correo}"`, tabla: 'etl_proceso_correo', porQue: 'No tiene formato de correo electrónico.', accion: { etiqueta: 'Corregir', ruta } });
    }
    return h;
  }

  diagnosticarConfiguracion(c: Configuracion): Hallazgo[] {
    const h: Hallazgo[] = [];
    const ruta = `/configuracion/configuraciones/${c.idConfiguracion}`;
    h.push(...this.diagnosticarProceso(this.proceso(c.idProceso)));
    h.push(...this.diagnosticarConexion(this.conexion(c.idConexionOrigen), 'origen'));
    if (c.idConexionDestino !== c.idConexionOrigen) h.push(...this.diagnosticarConexion(this.conexion(c.idConexionDestino), 'destino'));
    if (!c.objetoOrigen && !c.queryOrigen) h.push({ regla: 'CFG-005', severidad: 'ADVERTENCIA', titulo: 'Sin objeto ni query de origen', tabla: 'etl_configuracion', porQue: 'No queda claro qué se extrae.', accion: { etiqueta: 'Editar configuración', ruta } });
    const esDelta = c.tipoCarga === 'DELTA' || c.tipoCarga === 'INCREMENTAL';
    if (esDelta && !c.expresionDelta) h.push({ regla: 'CFG-010', severidad: 'ADVERTENCIA', titulo: `Carga ${c.tipoCarga} sin expresión delta`, tabla: 'etl_configuracion', porQue: 'La carga incremental necesita el campo o expresión de filtro.', accion: { etiqueta: 'Capturar expresión delta', ruta } });
    else if (esDelta) h.push({ regla: 'CFG-010', severidad: 'CORRECTO', titulo: `Expresión delta: ${c.expresionDelta}`, tabla: 'etl_configuracion', porQue: 'La carga incremental tiene su filtro.' });
    if (!esDelta && c.queryOrigen?.includes(':LAST_DELTA')) h.push({ regla: 'CFG-011', severidad: 'ADVERTENCIA', titulo: 'La query usa :LAST_DELTA pero la carga no es incremental', tabla: 'etl_configuracion', porQue: 'El marcador solo tiene sentido en cargas DELTA/INCREMENTAL.' });
    const mismoOrden = this.configuracionesDe(c.idProceso).filter((x) => x.idConfiguracion !== c.idConfiguracion && x.ordenEjecucion === c.ordenEjecucion);
    if (mismoOrden.length) h.push({ regla: 'CFG-013', severidad: 'ADVERTENCIA', titulo: `Orden ${c.ordenEjecucion} repetido`, tabla: 'etl_configuracion', porQue: `También lo usa ${mismoOrden.map((x) => x.claveEntidad).join(', ')}.` });
    const procs = this.procedimientosDe(c.idConfiguracion);
    if (c.ejecutaProcedure) {
      const activos = procs.filter((p) => p.activo);
      if (!activos.length) h.push({ regla: 'SP-001', severidad: 'ERROR', titulo: 'ejecuta_procedure = true sin procedimientos activos', tabla: 'etl_configuracion_procedure', porQue: 'El motor intentará ejecutar procedimientos que no existen.', alternativas: ['Registrar el procedimiento', 'Replicar los procedimientos de otra configuración', 'Desactivar ejecuta_procedure'], accion: { etiqueta: 'Registrar procedimiento', ruta } });
      for (const p of activos) {
        const cx = this.conexion(p.idConexion);
        if (!cx?.activo) h.push({ regla: 'SP-004', severidad: 'ERROR', titulo: `Procedimiento ${p.objetoEjecucion} usa una conexión inactiva`, tabla: 'etl_configuracion_procedure', porQue: 'No podrá ejecutarse.' });
        if (p.objetoEjecucion === 'control.sp_sync_tabla') {
          const faltan = ['p_tabla_landing', 'p_tabla_staging', 'p_pk'].filter((k) => !p.parametrosEjecucion?.[k]);
          h.push(faltan.length
            ? { regla: 'SP-006', severidad: 'ADVERTENCIA', titulo: `Faltan parámetros de sp_sync_tabla: ${faltan.join(', ')}`, tabla: 'etl_configuracion_procedure', porQue: 'Son parámetros de la firma del procedimiento.' }
            : { regla: 'SP-006', severidad: 'CORRECTO', titulo: `sp_sync_tabla (orden ${p.ordenEjecucion}) con parámetros completos`, tabla: 'etl_configuracion_procedure', porQue: 'Coincide con la firma del procedimiento.' });
        }
      }
    } else {
      h.push(procs.some((p) => p.activo)
        ? { regla: 'SP-002', severidad: 'ADVERTENCIA', titulo: 'Tiene procedimientos activos pero ejecuta_procedure = false', tabla: 'etl_configuracion', porQue: 'Los procedimientos no se ejecutarán.' }
        : { regla: 'SP-001', severidad: 'NO_APLICA', titulo: 'Procedimientos asociados', tabla: 'etl_configuracion_procedure', porQue: 'La configuración no ejecuta procedimientos.' });
    }
    return h;
  }

  readonly resumen = computed(() => {
    const cfgs = this.configuraciones();
    const diag = cfgs.map((c) => ({ c, h: this.diagnosticarConfiguracion(c) }));
    return {
      conexiones: this.conexiones().length,
      conexionesActivas: this.conexiones().filter((c) => c.activo).length,
      procesos: this.procesos().length,
      procesosActivos: this.procesos().filter((p) => p.activo).length,
      configuraciones: cfgs.length,
      configuracionesActivas: cfgs.filter((c) => c.activo).length,
      ejecucionesOk: this.ejecuciones().filter((e) => e.estado === 'OK').length,
      ejecucionesError: this.ejecuciones().filter((e) => e.estado === 'ERROR').length,
      conexionesSinPropiedades: this.conexiones().filter((c) => !this.propiedadesDe(c.idConexion).length),
      procesosSinCorreo: this.procesos().filter((p) => (p.enviarCorreo || p.enviarCorreoDiario) && !this.correosDe(p.idProceso).some((c) => c.activo)),
      configuracionesConErrores: diag.filter((d) => d.h.some((x) => x.severidad === 'ERROR')).map((d) => d.c),
      configuracionesConAdvertencias: diag.filter((d) => !d.h.some((x) => x.severidad === 'ERROR') && d.h.some((x) => x.severidad === 'ADVERTENCIA')).map((d) => d.c),
    };
  });
}
