import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface Pagina<T> { items: T[]; total: number; numeroPagina: number; tamano: number; }
type Params = Record<string, string | number | boolean | null | undefined>;

/** Cliente HTTP de la API (/api). Ruta relativa: funciona servido por ASP.NET o con el proxy de ng serve. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = 'api/';

  private params(p?: Params) {
    let hp = new HttpParams();
    for (const [k, v] of Object.entries(p ?? {})) if (v !== null && v !== undefined && v !== '') hp = hp.set(k, String(v));
    return hp;
  }

  get<T>(ruta: string, p?: Params) { return firstValueFrom(this.http.get<T>(this.base + ruta, { params: this.params(p) })); }
  getTexto(ruta: string) { return firstValueFrom(this.http.get(this.base + ruta, { responseType: 'text' })); }
  post<T>(ruta: string, cuerpo: unknown, p?: Params) { return firstValueFrom(this.http.post<T>(this.base + ruta, cuerpo, { params: this.params(p) })); }
  put<T>(ruta: string, cuerpo: unknown, p?: Params) { return firstValueFrom(this.http.put<T>(this.base + ruta, cuerpo, { params: this.params(p) })); }
  putTexto(ruta: string, json: string) {
    return firstValueFrom(this.http.put(this.base + ruta, json, { responseType: 'text', headers: { 'Content-Type': 'application/json' } }));
  }
  patch<T>(ruta: string, cuerpo: unknown) { return firstValueFrom(this.http.patch<T>(this.base + ruta, cuerpo)); }
  delete(ruta: string, p?: Params) { return firstValueFrom(this.http.delete<void>(this.base + ruta, { params: this.params(p) })); }

  /** Lista completa (hasta 1000) para los catálogos de configuración, que son pequeños. */
  async todos<T>(ruta: string, p?: Params) { return (await this.get<Pagina<T>>(ruta, { tamano: 1000, ...p })).items; }
}
