import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ControlStore } from './core/data/control-store.service';
import { peorSeveridad } from './shared/hallazgos';
import * as D from './testing/datos-demo';

// Los casos DEMO_ (03_datos_ejemplo.sql) deben producir los hallazgos documentados.
describe('ControlStore · diagnóstico de ejemplo', () => {
  let s: ControlStore;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    s = TestBed.inject(ControlStore);
    s.sembrar({
      conexiones: D.DEMO_CONEXIONES, propiedades: D.DEMO_PROPIEDADES, procesos: D.DEMO_PROCESOS, correos: D.DEMO_CORREOS,
      configuraciones: D.DEMO_CONFIGURACIONES, procedimientos: D.DEMO_PROCEDIMIENTOS, reglas: D.DEMO_REGLAS,
    });
  });
  const diag = (clave: string) => s.diagnosticarConfiguracion(s.configuraciones().find((c) => c.claveEntidad === clave)!);
  it('la configuración completa queda correcta', () => {
    expect(peorSeveridad(diag('DEMO_EXT_VENTAS_CABECERA'))).toBe('CORRECTO');
  });
  it('ejecuta_procedure sin procedimientos es error SP-001', () => {
    expect(diag('DEMO_EXT_VENTAS_DETALLE').some((h) => h.regla === 'SP-001' && h.severidad === 'ERROR')).toBe(true);
  });
  it('conexión sin propiedades y DELTA sin expresión', () => {
    const h = diag('DEMO_EXT_POLIZAS');
    expect(h.some((x) => x.regla === 'PROP-001' && x.severidad === 'ERROR')).toBe(true);
    expect(h.some((x) => x.regla === 'CFG-010' && x.severidad === 'ADVERTENCIA')).toBe(true);
  });
  it('conexión inactiva y propiedad requerida vacía', () => {
    const h = diag('DEMO_EXT_EMPLEADOS');
    expect(h.some((x) => x.regla === 'CNX-002' && x.severidad === 'ERROR')).toBe(true);
    expect(h.some((x) => x.regla === 'PROP-003')).toBe(true);
  });
  it('db_name se acepta como alias de database', () => {
    const h = s.diagnosticarConexion(s.conexiones().find((c) => c.claveConexion === 'DEMO_CX_PG_DWH'), 'destino');
    expect(h.some((x) => x.severidad === 'ERROR')).toBe(false);
  });
  it('propiedad duplicada es advertencia PROP-004', () => {
    const h = s.diagnosticarConexion(s.conexiones().find((c) => c.claveConexion === 'DEMO_CX_S3_LAKE'), 'origen');
    expect(h.some((x) => x.regla === 'PROP-004')).toBe(true);
  });
  it('proceso que envía correo sin destinatarios activos es advertencia COR-001', () => {
    const h = s.diagnosticarProceso(s.procesos().find((p) => p.claveProceso === 'DEMO_PRC_FINANZAS'));
    expect(h.some((x) => x.regla === 'COR-001' && x.severidad === 'ADVERTENCIA')).toBe(true);
  });
});
