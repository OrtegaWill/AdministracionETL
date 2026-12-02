import { Injectable, signal } from '@angular/core';

/** D1: sin login, el operador escribe su nombre; se recuerda en el navegador y se envía en X-Operador. */
@Injectable({ providedIn: 'root' })
export class OperadorService {
  private static readonly KEY = 'etl-cm.operador';
  readonly nombre = signal<string>(OperadorService.leer());

  private static leer(): string {
    try { return localStorage.getItem(OperadorService.KEY) ?? ''; } catch { return ''; }
  }

  establecer(nombre: string) {
    this.nombre.set(nombre.trim());
    try { localStorage.setItem(OperadorService.KEY, nombre.trim()); } catch { /* sin almacenamiento */ }
  }
}
