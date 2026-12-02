import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { catchError, throwError } from 'rxjs';
import { OperadorService } from '../layout/operador.service';

/** Respuesta de error de la API (application/problem+json). */
export interface Problema { title?: string; status?: number; codigo?: string; detalles?: string[]; campo?: string; }

export function problemaDe(e: unknown): Problema {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 0) return { title: 'No hay comunicación con la API. ¿Está en ejecución?', codigo: 'SIN_API' };
    if (e.error && typeof e.error === 'object') return e.error as Problema;
    return { title: `Error ${e.status}`, status: e.status };
  }
  return { title: String(e) };
}

/** D1: envía el operador en X-Operador y muestra los errores de la API en un aviso. */
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const operador = inject(OperadorService).nombre();
  const snack = inject(MatSnackBar);
  const r = operador ? req.clone({ setHeaders: { 'X-Operador': encodeURIComponent(operador) } }) : req;
  return next(r).pipe(catchError((e: unknown) => {
    const p = problemaDe(e);
    // Las confirmaciones (CONFIRMAR_*) y las validaciones 422 de ajustes las maneja la pantalla.
    if ((!p.codigo?.startsWith('CONFIRMAR_') && r.method !== 'GET') || p.codigo === 'SIN_API') {
      const det = p.detalles?.length ? ` · ${p.detalles.slice(0, 3).join(' · ')}` : '';
      snack.open(`${p.title ?? 'Error'}${det}`, 'Cerrar', { duration: 8000, panelClass: 'snack-error' });
    }
    return throwError(() => e);
  }));
};
