import { AfterViewInit, Component, effect, input, output, viewChild } from '@angular/core';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import { MatPaginator, MatPaginatorModule } from '@angular/material/paginator';
import { MatSort, MatSortModule } from '@angular/material/sort';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatIconModule } from '@angular/material/icon';
import { Estado } from './estado';

export interface Columna<T> {
  clave: string;
  titulo: string;
  valor: (fila: T) => unknown;
  tipo?: 'texto' | 'estado' | 'mono' | 'numero' | 'fecha';
}

/** Tabla genérica con búsqueda, orden y paginación. En la Fase 3 la paginación pasa al servidor. */
@Component({
  selector: 'app-tabla',
  imports: [MatTableModule, MatPaginatorModule, MatSortModule, MatFormFieldModule, MatInputModule, MatIconModule, Estado],
  template: `
    <div class="barra">
      <mat-form-field appearance="outline" subscriptSizing="dynamic" class="buscar">
        <mat-icon matPrefix>search</mat-icon>
        <input matInput placeholder="Buscar" (input)="buscar($any($event.target).value)" />
      </mat-form-field>
      <ng-content select="[filtros]" />
      <span class="spacer"></span>
      <ng-content select="[acciones]" />
    </div>
    <div class="wrap">
      <table mat-table [dataSource]="ds" matSort>
        @for (c of columnas(); track c.clave) {
          <ng-container [matColumnDef]="c.clave">
            <th mat-header-cell *matHeaderCellDef mat-sort-header>{{ c.titulo }}</th>
            <td mat-cell *matCellDef="let f" [class.num]="c.tipo === 'numero'">
              @switch (c.tipo) {
                @case ('estado') { <app-estado [valor]="$any(c.valor(f))" /> }
                @case ('mono') { <span class="mono">{{ c.valor(f) }}</span> }
                @case ('fecha') { {{ fecha(c.valor(f)) }} }
                @case ('numero') { {{ numero(c.valor(f)) }} }
                @default { {{ c.valor(f) ?? '—' }} }
              }
            </td>
          </ng-container>
        }
        <tr mat-header-row *matHeaderRowDef="claves"></tr>
        <tr mat-row *matRowDef="let f; columns: claves" (click)="seleccionar.emit(f)" [class.sel]="f === seleccionada()"></tr>
        <tr class="mat-row" *matNoDataRow><td class="vacio" [attr.colspan]="claves.length">Sin registros</td></tr>
      </table>
    </div>
    <mat-paginator [pageSizeOptions]="[10, 25, 50]" [pageSize]="10" showFirstLastButtons />`,
  styles: `
    :host { display: block; background: var(--surface); border: 1px solid var(--line); border-radius: var(--radius); padding: 14px 16px 4px; }
    .barra { display: flex; gap: 12px; align-items: center; flex-wrap: wrap; margin-bottom: 8px; }
    .buscar { width: 280px; max-width: 100%; }
    .wrap { overflow-x: auto; }
    td.mat-mdc-cell { white-space: nowrap; max-width: 380px; overflow: hidden; text-overflow: ellipsis; }
    td.num { text-align: right; font-variant-numeric: tabular-nums; }
    tr.sel { background: var(--brand-soft) !important; }
    .vacio { padding: 24px; text-align: center; color: var(--muted); }
  `,
})
export class Tabla<T> implements AfterViewInit {
  readonly datos = input.required<T[]>();
  readonly columnas = input.required<Columna<T>[]>();
  readonly seleccionada = input<T | null>(null);
  readonly seleccionar = output<T>();
  readonly ds = new MatTableDataSource<T>([]);
  readonly paginator = viewChild.required(MatPaginator);
  readonly sort = viewChild.required(MatSort);
  claves: string[] = [];

  constructor() {
    effect(() => {
      this.ds.data = this.datos();
      this.claves = this.columnas().map((c) => c.clave);
      const cols = this.columnas();
      this.ds.sortingDataAccessor = (f, k) => {
        const v = cols.find((c) => c.clave === k)?.valor(f);
        return typeof v === 'number' ? v : String(v ?? '');
      };
      this.ds.filterPredicate = (f, filtro) => cols.some((c) => String(c.valor(f) ?? '').toLowerCase().includes(filtro));
    });
  }

  ngAfterViewInit() {
    this.ds.paginator = this.paginator();
    this.ds.sort = this.sort();
  }

  buscar(t: string) { this.ds.filter = t.trim().toLowerCase(); }
  fecha(v: unknown) { return v ? new Date(String(v)).toLocaleString('es-MX', { dateStyle: 'short', timeStyle: 'short' }) : '—'; }
  numero(v: unknown) { return v == null ? '—' : Number(v).toLocaleString('es-MX'); }
}
