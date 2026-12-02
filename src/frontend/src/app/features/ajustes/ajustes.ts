import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatTabsModule } from '@angular/material/tabs';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { DemoStore } from '../../core/data/demo-store.service';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Columna, Tabla } from '../../shared/tabla';

type Registro = (typeof import('../../core/data/demo-data'))['DEMO_BITACORA'][number];

@Component({
  selector: 'app-ajustes',
  imports: [FormsModule, MatTabsModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatIconModule, MatSelectModule, Encabezado, Estado, Tabla],
  templateUrl: './ajustes.html',
  styles: `
    .t { padding-top: 16px; }
    .health { list-style: none; padding: 0; display: grid; gap: 6px; margin: 12px 0 0; li { display: flex; gap: 8px; align-items: center; } }
    textarea.json { width: 100%; min-height: 380px; font: 12.5px/1.5 'JetBrains Mono', monospace; border: 1px solid var(--line); border-radius: 10px; padding: 12px; background: #fbfcfd; }
    .dos { display: grid; grid-template-columns: 1.3fr 1fr; gap: 16px; align-items: start; @media (max-width: 1100px) { grid-template-columns: 1fr; } }
    .inf { width: 100%; border-collapse: collapse; font-size: 13px; td, th { padding: 5px 4px; border-bottom: 1px solid var(--line); text-align: left; } th { color: var(--muted); font-size: 12px; } }
    .err { color: var(--err); }
  `,
})
export class Ajustes {
  readonly s = inject(DemoStore);
  private readonly snack = inject(MatSnackBar);
  readonly bd = { host: 'localhost', puerto: 5432, base: 'etl_control', usuario: 'postgres', password: 'postgres', ssl: 'Disable' };
  readonly prueba = signal<{ ok: boolean; texto: string }[] | null>(null);
  readonly json = signal(JSON.stringify(this.s.reglas(), null, 2));
  readonly errorJson = computed(() => { try { JSON.parse(this.json()); return ''; } catch (e) { return (e as Error).message; } });

  /** "Proponer reglas desde los datos": qué propiedades usan las conexiones existentes de cada tipo. */
  readonly inferencia = computed(() => {
    const porTipo = new Map<string, { conexiones: number; props: Map<string, number> }>();
    for (const c of this.s.conexiones()) {
      const t = porTipo.get(c.tipoConexion) ?? { conexiones: 0, props: new Map() };
      t.conexiones++;
      for (const n of new Set(this.s.propiedadesDe(c.idConexion).map((p) => p.nombrePropiedad.toLowerCase()))) t.props.set(n, (t.props.get(n) ?? 0) + 1);
      porTipo.set(c.tipoConexion, t);
    }
    return [...porTipo.entries()].map(([tipo, v]) => ({ tipo, conexiones: v.conexiones, props: [...v.props.entries()].map(([n, k]) => `${n} (${k}/${v.conexiones})`).join(', ') || '—' }));
  });

  readonly colBit: Columna<Registro>[] = [
    { clave: 'fecha', titulo: 'Fecha', valor: (r) => r.fecha, tipo: 'fecha' },
    { clave: 'op', titulo: 'Operador', valor: (r) => r.operador },
    { clave: 'ip', titulo: 'IP', valor: (r) => r.ip, tipo: 'mono' },
    { clave: 'acc', titulo: 'Acción', valor: (r) => r.accion },
    { clave: 'tabla', titulo: 'Tabla', valor: (r) => r.tabla, tipo: 'mono' },
    { clave: 'det', titulo: 'Detalle', valor: (r) => r.detalle },
    { clave: 'res', titulo: 'Resultado', valor: (r) => r.resultado },
  ];

  probar() {
    this.prueba.set([
      { ok: true, texto: 'Conexión establecida (PostgreSQL 18)' },
      { ok: true, texto: 'Esquema control encontrado' },
      { ok: true, texto: '12 de 12 tablas esperadas' },
      { ok: true, texto: '4 de 4 triggers trg_auditoria_modificacion' },
      { ok: true, texto: 'Permisos de escritura en las 6 tablas de configuración' },
    ]);
  }
  guardarBd() { this.snack.open('Prototipo: en la Fase 3 se escribe config/conexion.json y se aplica sin reiniciar.', 'OK'); }
  guardarReglas() { this.snack.open('Prototipo: en la Fase 3 se valida y se escribe config/reglas-tipo-conexion.json.', 'OK'); }
}
