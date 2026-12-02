import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatTabsModule } from '@angular/material/tabs';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ControlStore } from '../../core/data/control-store.service';
import { Encabezado } from '../../shared/encabezado';
import { Estado } from '../../shared/estado';
import { Columna, Tabla } from '../../shared/tabla';

import { ConexionBd, RegistroBitacora as Registro, ResultadoVerificacion } from '../../core/models/control.models';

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
export class Ajustes implements OnInit {
  readonly s = inject(ControlStore);
  private readonly snack = inject(MatSnackBar);
  bd: ConexionBd = { host: '', puerto: 5432, base: '', usuario: '', password: '', ssl: 'Disable' };
  readonly prueba = signal<ResultadoVerificacion | null>(null);
  readonly probando = signal(false);
  readonly json = signal(JSON.stringify(this.s.reglas(), null, 2));
  readonly inferencia = signal<{ tipo: string; conexiones: number; props: string }[]>([]);

  async ngOnInit() {
    try { this.bd = await this.s.conexionBd(); } catch { /* sin API */ }
    try {
      const r = await this.s.inferirReglas();
      this.inferencia.set(r.map((t) => ({ tipo: t.tipo, conexiones: t.conexiones,
        props: t.propiedades.map((p) => `${p.nombre} (${p.conexiones}/${t.conexiones})`).join(', ') || '—' })));
    } catch { /* sin API */ }
    try { await this.s.cargarBitacora(); } catch { /* sin API */ }
  }
  readonly errorJson = computed(() => { try { JSON.parse(this.json()); return ''; } catch (e) { return (e as Error).message; } });

  readonly colBit: Columna<Registro>[] = [
    { clave: 'fecha', titulo: 'Fecha', valor: (r) => r.fecha, tipo: 'fecha' },
    { clave: 'op', titulo: 'Operador', valor: (r) => r.operador },
    { clave: 'ip', titulo: 'IP', valor: (r) => r.ip, tipo: 'mono' },
    { clave: 'acc', titulo: 'Acción', valor: (r) => r.accion },
    { clave: 'tabla', titulo: 'Tabla', valor: (r) => r.tabla, tipo: 'mono' },
    { clave: 'det', titulo: 'Detalle', valor: (r) => r.detalle },
    { clave: 'res', titulo: 'Resultado', valor: (r) => r.resultado },
  ];

  async probar() {
    this.probando.set(true);
    try { this.prueba.set(await this.s.probarConexionBd(this.bd)); } catch { /* aviso */ } finally { this.probando.set(false); }
  }
  /** Guarda config/conexion.json y aplica sin reiniciar. Si el health check falla, la API no lo guarda. */
  async guardarBd() {
    try {
      const r = await this.s.guardarConexionBd(this.bd);
      this.prueba.set(r);
      this.snack.open(`Conexión guardada: ${this.bd.base}@${this.bd.host}. Datos recargados.`, 'OK');
    } catch { /* aviso del interceptor */ }
  }
  async guardarReglas() {
    try {
      await this.s.guardarReglas(this.json());
      this.json.set(JSON.stringify(this.s.reglas(), null, 2));
      this.snack.open('Reglas guardadas en config/reglas-tipo-conexion.json', 'OK');
    } catch { /* aviso del interceptor */ }
  }
}
