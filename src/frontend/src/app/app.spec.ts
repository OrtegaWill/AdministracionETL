import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ControlStore } from './core/data/control-store.service';
import { DiagnosticoGlobal } from './core/models/control.models';
import { peorSeveridad } from './shared/hallazgos';
import * as D from './testing/datos-demo';

// Las reglas de diagnóstico viven en el backend (sus pruebas están en tests/EtlControl.Integration.Tests).
// Aquí se prueba que el almacén consulta y presenta lo que calcula la API.
const DIAG: DiagnosticoGlobal = {
  configuraciones: [
    { tabla: 'etl_configuracion', id: 2, clave: 'DEMO_EXT_VENTAS_DETALLE', peor: 'ERROR', hallazgos: [
      { regla: 'SP-001', severidad: 'ERROR', titulo: 'ejecuta_procedure = true sin procedimientos activos', tabla: 'etl_configuracion_procedure', porQue: '' }] },
    { tabla: 'etl_configuracion', id: 1, clave: 'DEMO_EXT_VENTAS_CABECERA', peor: 'CORRECTO', hallazgos: [
      { regla: 'CFG-010', severidad: 'CORRECTO', titulo: 'Expresión delta', tabla: 'etl_configuracion', porQue: '' }] },
  ],
  procesos: [{ tabla: 'etl_proceso', id: 2, clave: 'DEMO_PRC_FINANZAS', peor: 'ADVERTENCIA', hallazgos: [
    { regla: 'COR-001', severidad: 'ADVERTENCIA', titulo: 'Sin destinatarios', tabla: 'etl_proceso_correo', porQue: '' }] }],
  conexiones: [{ tabla: 'etl_conexion', id: 5, clave: 'DEMO_CX_S3_LAKE', peor: 'ADVERTENCIA', hallazgos: [
    { regla: 'PROP-004', severidad: 'ADVERTENCIA', titulo: 'Propiedad "region" duplicada', tabla: 'etl_conexion_propiedad', porQue: '' }] }],
  configuracionesPorEstado: { CORRECTO: 1, ADVERTENCIA: 0, PENDIENTE: 0, ERROR: 1 },
};

describe('ControlStore · diagnóstico calculado en el backend', () => {
  let s: ControlStore;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    s = TestBed.inject(ControlStore);
    s.sembrar({
      conexiones: D.DEMO_CONEXIONES, propiedades: D.DEMO_PROPIEDADES, procesos: D.DEMO_PROCESOS, correos: D.DEMO_CORREOS,
      configuraciones: D.DEMO_CONFIGURACIONES, procedimientos: D.DEMO_PROCEDIMIENTOS, reglas: D.DEMO_REGLAS, diagnostico: DIAG,
    });
  });
  const cfg = (clave: string) => s.configuraciones().find((c) => c.claveEntidad === clave)!;

  it('presenta los hallazgos de cada configuración por id', () => {
    expect(peorSeveridad(s.diagnosticarConfiguracion(cfg('DEMO_EXT_VENTAS_CABECERA')))).toBe('CORRECTO');
    expect(s.diagnosticarConfiguracion(cfg('DEMO_EXT_VENTAS_DETALLE')).some((h) => h.regla === 'SP-001' && h.severidad === 'ERROR')).toBe(true);
  });
  it('presenta los hallazgos de procesos y conexiones', () => {
    expect(s.diagnosticarProceso(s.procesos().find((p) => p.claveProceso === 'DEMO_PRC_FINANZAS')).some((h) => h.regla === 'COR-001')).toBe(true);
    expect(s.diagnosticarConexion(s.conexiones().find((c) => c.claveConexion === 'DEMO_CX_S3_LAKE'), 'origen').some((h) => h.regla === 'PROP-004')).toBe(true);
  });
  it('un registro inexistente es error sin consultar la API', () => {
    expect(s.diagnosticarConexion(undefined, 'origen')[0].regla).toBe('CNX-001');
    expect(s.diagnosticarProceso(undefined)[0].regla).toBe('PRC-001');
  });
  it('el resumen del dashboard usa el diagnóstico del backend', () => {
    expect(s.resumen().configuracionesConErrores.map((c) => c.claveEntidad)).toEqual(['DEMO_EXT_VENTAS_DETALLE']);
  });
  it('replicación y comparador llaman a la API', async () => {
    const http = TestBed.inject(HttpTestingController);
    const plan = s.planReplicacion({ tabla: 'conexion', id: 1, alcance: 'completo', crearInactivo: true });
    const req = http.expectOne((r) => r.url.endsWith('api/replicacion/plan'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body.tabla).toBe('conexion');
    req.flush({ tabla: 'conexion', idOrigen: 1, alcance: 'completo', idProcesoDestino: null, crearInactivo: true, operaciones: [], reutilizados: [], hallazgos: [], errores: 0, funcional: true });
    expect((await plan).funcional).toBe(true);

    const cmp = s.comparar('configuracion', 1, 2);
    const r2 = http.expectOne((r) => r.url.endsWith('api/comparador'));
    expect(r2.request.params.get('idB')).toBe('2');
    r2.flush({ tabla: 'configuracion', idA: 1, idB: 2, claveA: 'A', claveB: 'B', diferencias: 0, filas: [] });
    expect((await cmp).claveB).toBe('B');
    http.verify();
  });
  it('el asistente valida y ejecuta en el servidor', async () => {
    const http = TestBed.inject(HttpTestingController);
    const sol = { proceso: { id: 1 }, correos: [], origen: { id: 1 }, destino: { id: 2 }, configuracion: { clave_entidad: 'X' }, procedimientos: [] };
    const v = s.validarAsistente(sol);
    const req = http.expectOne((r) => r.url.endsWith('api/asistente/validar'));
    expect(req.request.body.configuracion.clave_entidad).toBe('X');
    req.flush({ tabla: 'asistente', idOrigen: 0, alcance: '', idProcesoDestino: null, crearInactivo: false, operaciones: [], reutilizados: [], hallazgos: [], errores: 0, funcional: true });
    expect((await v).funcional).toBe(true);
    http.verify();
  });
});
