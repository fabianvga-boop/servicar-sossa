import { Directive, HostListener } from '@angular/core';

/**
 * Para los campos numéricos que guardan enteros (kilometraje, año, stock):
 * no deja escribir punto, coma, signos ni la "e" del exponente. Así "1.500"
 * no llega como 1,5 y el servidor no rechaza el dato.
 */
@Directive({ selector: 'input[appSoloEnteros]' })
export class SoloEnteros {
  @HostListener('keydown', ['$event'])
  protected alPresionar(evento: KeyboardEvent): void {
    if (['.', ',', 'e', 'E', '+', '-'].includes(evento.key)) evento.preventDefault();
  }

  @HostListener('paste', ['$event'])
  protected alPegar(evento: ClipboardEvent): void {
    const texto = evento.clipboardData?.getData('text') ?? '';
    if (!/^\d*$/.test(texto.trim())) evento.preventDefault();
  }
}
