import { Injectable } from '@angular/core';
import { MatPaginatorIntl } from '@angular/material/paginator';

@Injectable()
export class PaginadorEs extends MatPaginatorIntl {
  override itemsPerPageLabel = 'Filas por página';
  override nextPageLabel = 'Siguiente';
  override previousPageLabel = 'Anterior';
  override firstPageLabel = 'Primera';
  override lastPageLabel = 'Última';
  override getRangeLabel = (page: number, size: number, length: number) =>
    length === 0 ? '0 de 0' : `${page * size + 1} – ${Math.min((page + 1) * size, length)} de ${length}`;
}
