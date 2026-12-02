import { Component, input } from '@angular/core';

@Component({
  selector: 'app-encabezado',
  template: `
    <div class="enc">
      <div>
        <h1>{{ titulo() }}</h1>
        @if (subtitulo()) { <p class="muted">{{ subtitulo() }}</p> }
      </div>
      <span class="spacer"></span>
      <ng-content />
    </div>`,
  styles: `
    .enc { display: flex; align-items: flex-end; gap: 12px; flex-wrap: wrap; margin-bottom: 20px; }
    p { margin: 4px 0 0; }
  `,
})
export class Encabezado {
  readonly titulo = input.required<string>();
  readonly subtitulo = input<string>();
}
