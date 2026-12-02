import { Component, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { BreakpointObserver } from '@angular/cdk/layout';
import { toSignal } from '@angular/core/rxjs-interop';
import { map } from 'rxjs';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatDialog } from '@angular/material/dialog';
import { MENU } from './menu';
import { OperadorService } from './operador.service';
import { OperadorDialog } from './operador-dialog';
import { ControlStore } from '../data/control-store.service';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MatSidenavModule, MatIconModule, MatButtonModule, MatTooltipModule],
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
})
export class Shell {
  readonly menu = MENU;
  readonly operador = inject(OperadorService);
  readonly store = inject(ControlStore);
  private readonly dialog = inject(MatDialog);
  readonly movil = toSignal(inject(BreakpointObserver).observe('(max-width: 900px)').pipe(map((r) => r.matches)), { initialValue: false });
  readonly abiertos = signal<Record<string, boolean>>({ 'Catálogos': true, 'Configuración ETL': true });

  constructor() {
    this.store.cargar();
    if (!this.operador.nombre()) setTimeout(() => this.cambiarOperador(), 300);
  }

  alternar(etiqueta: string) {
    this.abiertos.update((a) => ({ ...a, [etiqueta]: !a[etiqueta] }));
  }

  cambiarOperador() {
    this.dialog.open(OperadorDialog, { width: '420px', data: this.operador.nombre() })
      .afterClosed().subscribe((n?: string) => n && this.operador.establecer(n));
  }
}
