import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import { PaisPlaca, TipoDocumento } from '../core/models/enums';

/** Los dos países con los que trabaja el taller, que está en la frontera. */
export type Pais = 'Bolivia' | 'Argentina';

/**
 * Formatos de los datos que se cargan a mano. Son los mismos que valida la API
 * (ServicarSossa.Application.Common.Formatos): acá solo se adelantan para que
 * el aviso salga mientras se escribe, sin ir y volver del servidor.
 */

// --------------------------------------------------------------- Teléfonos

/**
 * Bermejo es frontera, así que un cliente puede tener número de Bolivia o de
 * Argentina. El prefijo se elige en un selector: el de Bolivia se da por
 * supuesto y el número se guarda con sus 8 dígitos, como siempre; el de
 * Argentina se guarda con el +54 adelante, que es lo que los distingue.
 */
export const PREFIJOS = [
  { codigo: '+591', pais: 'Bolivia' },
  { codigo: '+54', pais: 'Argentina' },
] as const;

export type Prefijo = (typeof PREFIJOS)[number]['codigo'];

const BOLIVIA = /^[2-46-7]\d{7}$/;
const ARGENTINA = /^9?\d{10}$/;

export const MENSAJE_TELEFONO: Record<Prefijo, string> = {
  '+591': 'El número de Bolivia debe tener 8 dígitos: celular que empiece con 6 o 7, o fijo con 2, 3 o 4.',
  '+54': 'El número de Argentina debe tener 10 u 11 dígitos, sin el 0 inicial (por ejemplo, 9 3751 234567).',
};

export const AYUDA_TELEFONO: Record<Prefijo, string> = {
  '+591': '8 dígitos.',
  '+54': '10 u 11 dígitos, sin el 0.',
};

/**
 * Separa lo guardado en prefijo y número. Devuelve las dos claves con el
 * nombre que tienen los controles del formulario, para cargarlo de una vez.
 */
export function separarTelefono(valor: string | null | undefined): { prefijo: Prefijo; telefono: string } {
  const v = String(valor ?? '').replace(/[\s()-]/g, '');
  if (v.startsWith('+54')) return { prefijo: '+54', telefono: v.slice(3) };
  if (v.startsWith('+591')) return { prefijo: '+591', telefono: v.slice(4) };
  return { prefijo: '+591', telefono: v };
}

/** Arma el valor que se guarda: Bolivia sin prefijo, Argentina con +54. */
export function componerTelefono(prefijo: Prefijo | string, numero: string | null | undefined): string {
  const n = String(numero ?? '').replace(/\D/g, '');
  if (!n) return '';
  return prefijo === '+54' ? `+54${n}` : n;
}

/** Enlace a WhatsApp: respeta el país del número en vez de asumir Bolivia. */
export function enlaceWhatsapp(telefono: string): string {
  const digitos = telefono.replace(/\D/g, '');
  const conCodigo = telefono.trim().startsWith('+') || digitos.startsWith('591') ? digitos : `591${digitos}`;
  return `https://wa.me/${conCodigo}`;
}

/** Enlace para llamar, con el código de país que corresponde. */
export function enlaceLlamada(telefono: string): string {
  const t = telefono.replace(/[^\d+]/g, '');
  return `tel:${t.startsWith('+') ? t : `+591${t}`}`;
}

const CI = /^\d{5,10}(-[0-9A-Z]{1,2})?$/;
const NIT = /^\d{7,15}$/;
const DNI = /^\d{7,8}$/;

export const MENSAJE_CI = 'La cédula debe tener de 5 a 10 dígitos, con complemento opcional (1234567-1K).';
export const MENSAJE_NIT = 'El NIT debe tener de 7 a 15 dígitos, sin letras ni espacios.';
export const MENSAJE_DNI = 'El DNI de Argentina debe tener 7 u 8 dígitos, sin puntos.';

/** Documentos que se aceptan, con el país al que pertenece cada uno. */
export const DOCUMENTOS: { tipo: TipoDocumento; etiqueta: string; pais: Pais }[] = [
  { tipo: TipoDocumento.CI, etiqueta: 'CI', pais: 'Bolivia' },
  { tipo: TipoDocumento.NIT, etiqueta: 'NIT', pais: 'Bolivia' },
  { tipo: TipoDocumento.DNI, etiqueta: 'DNI', pais: 'Argentina' },
];

export const AYUDA_DOCUMENTO: Record<TipoDocumento, string> = {
  [TipoDocumento.CI]: '5 a 10 dígitos.',
  [TipoDocumento.NIT]: '7 a 15 dígitos.',
  [TipoDocumento.DNI]: '7 u 8 dígitos.',
};

const MENSAJE_DOCUMENTO: Record<string, string> = { ci: MENSAJE_CI, nit: MENSAJE_NIT, dni: MENSAJE_DNI };

/** Mensaje del error que dejó validadorDocumento. */
export const mensajeDocumento = (error: string): string => MENSAJE_DOCUMENTO[error] ?? MENSAJE_CI;

/**
 * Valida el número según el prefijo elegido en el mismo formulario. Al cambiar
 * el selector hay que revalidar el campo a mano (updateValueAndValidity).
 * Deja pasar el campo vacío, porque el teléfono es opcional.
 */
export const validadorTelefono: ValidatorFn = (c: AbstractControl): ValidationErrors | null => {
  const n = String(c.value ?? '').replace(/\D/g, '');
  if (!n) return null;
  const prefijo: Prefijo = c.parent?.get('prefijo')?.value ?? '+591';
  const ok = prefijo === '+54' ? ARGENTINA.test(n) : BOLIVIA.test(n);
  return ok ? null : { telefono: prefijo };
};

/**
 * Valida el documento según el tipo elegido en el mismo formulario. Al cambiar
 * el selector hay que revalidar el campo a mano (updateValueAndValidity).
 */
export const validadorDocumento: ValidatorFn = (c: AbstractControl): ValidationErrors | null => {
  const v = String(c.value ?? '').trim().toUpperCase();
  if (!v) return null; // de lo obligatorio se encarga Validators.required
  const tipo = c.parent?.get('tipoDocumento')?.value ?? TipoDocumento.CI;
  if (tipo === TipoDocumento.NIT) return NIT.test(v) ? null : { documento: 'nit' };
  if (tipo === TipoDocumento.DNI) return DNI.test(v) ? null : { documento: 'dni' };
  return CI.test(v) ? null : { documento: 'ci' };
};

/** Etiqueta corta del documento, para mostrarlo en las fichas y los listados. */
export const etiquetaDocumento = (tipo: TipoDocumento | undefined): string =>
  DOCUMENTOS.find((d) => d.tipo === tipo)?.etiqueta ?? 'CI';

// ------------------------------------------------------------------ Placas

/** Bolivia: 4 números y 3 letras, o las antiguas de 3 números. */
const PLACA_BOLIVIA = /^\d{3,4}[A-Z]{3}$/;

/** Argentina: auto Mercosur AB123CD, auto anterior ABC123, moto A123BCD o 123BCD. */
const PLACA_ARGENTINA = /^([A-Z]{2}\d{3}[A-Z]{2}|[A-Z]{3}\d{3}|[A-Z]\d{3}[A-Z]{3}|\d{3}[A-Z]{3})$/;

/** Con abreviatura, para que los dos botones entren junto al rótulo. */
export const PAISES_PLACA: { valor: PaisPlaca; pais: Pais; corto: string }[] = [
  { valor: PaisPlaca.Bolivia, pais: 'Bolivia', corto: 'BOL' },
  { valor: PaisPlaca.Argentina, pais: 'Argentina', corto: 'ARG' },
];

export const MENSAJE_PLACA: Record<PaisPlaca, string> = {
  [PaisPlaca.Bolivia]: 'La placa de Bolivia son 4 números y 3 letras (1234ABC); las antiguas, 3 números y 3 letras.',
  [PaisPlaca.Argentina]: 'La placa de Argentina es AB123CD o ABC123; en motos, A123BCD o 123BCD.',
};

export const AYUDA_PLACA: Record<PaisPlaca, string> = {
  [PaisPlaca.Bolivia]: '1234ABC o 123ABC.',
  [PaisPlaca.Argentina]: 'AB123CD, ABC123, A123BCD o 123BCD.',
};

/** Deja la placa como se guarda: en mayúsculas y sin espacios ni guiones. */
export const normalizarPlaca = (valor: string | null | undefined): string =>
  String(valor ?? '').replace(/[^0-9a-z]/gi, '').toUpperCase();

/**
 * Valida la placa según el país elegido en el mismo formulario. Al cambiar el
 * país hay que revalidar el campo a mano. Deja pasar el vacío: de lo
 * obligatorio se encarga Validators.required donde corresponde.
 */
export const validadorPlaca: ValidatorFn = (c: AbstractControl): ValidationErrors | null => {
  const v = normalizarPlaca(c.value);
  if (!v) return null;
  const pais: PaisPlaca = c.parent?.get('paisPlaca')?.value ?? PaisPlaca.Bolivia;
  const ok = pais === PaisPlaca.Argentina ? PLACA_ARGENTINA.test(v) : PLACA_BOLIVIA.test(v);
  // Se devuelve un objeto y no el número del país: Bolivia vale 0 y Angular
  // tomaría ese 0 como «sin error» en hasError().
  return ok ? null : { placa: { pais } };
};

/**
 * País de una placa cuando la pantalla solo tiene el texto (órdenes,
 * diagnósticos, panel). Lo que tiene forma boliviana se toma como boliviana,
 * incluido 123ABC, que también es una moto argentina antigua: en Bermejo lo
 * habitual es la placa boliviana.
 */
export const paisDePlaca = (placa: string | null | undefined): Pais => {
  const v = normalizarPlaca(placa);
  return !PLACA_BOLIVIA.test(v) && PLACA_ARGENTINA.test(v) ? 'Argentina' : 'Bolivia';
};

export const nombrePais = (pais: PaisPlaca | null | undefined): Pais =>
  pais === PaisPlaca.Argentina ? 'Argentina' : 'Bolivia';
