import { TestBed } from '@angular/core/testing';
import { DemoStore } from './core/data/demo-store.service';
import { peorSeveridad } from './shared/hallazgos';

// Pruebas del prototipo: los casos DEMO_ deben producir los hallazgos documentados en 03_datos_ejemplo.sql.
describe('DemoStore · diagnóstico de ejemplo', () => {
  let s: DemoStore;
  beforeEach(() => { TestBed.configureTestingModule({}); s = TestBed.inject(DemoStore); });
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
