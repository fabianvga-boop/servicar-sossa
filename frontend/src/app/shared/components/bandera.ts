import { Component, input } from '@angular/core';
import { Pais } from '../formatos';

/**
 * Bandera de Bolivia o de Argentina, para los botones de país del documento,
 * el teléfono y la placa: ver la bandera dice de un vistazo a qué país
 * pertenece el dato, que en Bermejo es una distinción de todos los días.
 *
 * Va dibujada en SVG y no con el emoji de bandera: en Windows ese emoji no se
 * dibuja y en su lugar aparecen las dos letras del país.
 */
@Component({
  selector: 'app-bandera',
  template: `
    <!-- Cada franja lleva su propio "y": sin eso todas parten de cero y la
         última dibujada tapa a las anteriores. -->
    @if (pais() === 'Argentina') {
      <svg viewBox="0 0 3 2" [attr.aria-label]="titulo()" role="img">
        <title>{{ titulo() }}</title>
        <rect width="3" height="0.67" y="0" fill="#74acdf" />
        <rect width="3" height="0.67" y="0.67" fill="#ffffff" />
        <rect width="3" height="0.66" y="1.34" fill="#74acdf" />
        <circle cx="1.5" cy="1" r="0.26" fill="#f6b40e" />
      </svg>
    } @else {
      <svg viewBox="0 0 3 2" [attr.aria-label]="titulo()" role="img">
        <title>{{ titulo() }}</title>
        <rect width="3" height="0.67" y="0" fill="#d52b1e" />
        <rect width="3" height="0.67" y="0.67" fill="#f9e300" />
        <rect width="3" height="0.66" y="1.34" fill="#007934" />
      </svg>
    }
  `,
  styles: `
    :host {
      display: inline-flex;
      flex-shrink: 0;
    }

    svg {
      width: 20px;
      height: 14px;
      border-radius: 2px;
      /* Un borde propio, porque el blanco de la bandera argentina se pierde
         contra el fondo del campo. */
      box-shadow: inset 0 0 0 1px rgb(0 0 0 / 0.18);
    }
  `,
})
export class Bandera {
  readonly pais = input.required<Pais>();

  protected titulo(): string {
    return this.pais();
  }
}
