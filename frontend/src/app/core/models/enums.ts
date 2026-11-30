/**
 * Espejo de los enums de ServicarSossa.Domain.Enums.
 * El backend los serializa como número (índice del enum de C#), por eso aquí
 * se declaran como enums numéricos con el mismo orden que en el DDL.
 * Cambiar el orden aquí o allá rompe la correspondencia.
 */

export enum EstadoUsuario {
  Activo = 0,
  Inactivo = 1,
}

export enum EstadoCliente {
  Activo = 0,
  Inactivo = 1,
}

/** Documento del cliente: CI o NIT de Bolivia, DNI de Argentina. */
export enum TipoDocumento {
  CI = 0,
  NIT = 1,
  DNI = 2,
}

/** País de la placa de un vehículo: cada uno tiene su formato. */
export enum PaisPlaca {
  Bolivia = 0,
  Argentina = 1,
}

export enum EstadoServicio {
  Activo = 0,
  Inactivo = 1,
}

export enum EstadoOrden {
  Abierta = 0,
  EnProceso = 1,
  Finalizada = 2,
  Cerrada = 3,
  Cancelada = 4,
}

export enum EstadoServicioOrden {
  Pendiente = 0,
  EnProceso = 1,
  Completado = 2,
}

export enum EstadoDiag {
  Registrado = 0,
  Revisado = 1,
  Anulado = 2,
}

export enum RespuestaCliente {
  Pendiente = 0,
  Aprobado = 1,
  Rechazado = 2,
}

export enum EstadoProforma {
  Emitida = 0,
  Anulada = 1,
}

export enum EstadoVenta {
  Emitida = 0,
  Anulada = 1,
}

export enum EstadoPago {
  Pendiente = 0,
  Pagado = 1,
}

export enum MetodoPago {
  Efectivo = 0,
  QR = 1,
  Otro = 2,
}

export enum FormatoReporte {
  Pdf = 0,
  Excel = 1,
  Csv = 2,
}

export enum OrigenRepuesto {
  Inventario = 0,
  ClienteTrae = 1,
  CompraExterna = 2,
}

export enum TipoReporte {
  Ventas = 0,
  Comisiones = 1,
  Inventario = 2,
  Ordenes = 3,
  DetalleVentas = 4,
}

/**
 * Para qué vehículos sirve un repuesto; debe coincidir con el backend.
 * Universal: aceite, líquidos, fusibles. Específico: filtros, pastillas, bujías…
 */
export enum TipoAplicacionRepuesto {
  Universal = 0,
  Especifico = 1,
}

/** Qué tan adecuado es un repuesto para el vehículo de una orden. */
export enum NivelCompatibilidad {
  Compatible = 0,
  Universal = 1,
  NoIndicado = 2,
}

/** Motivo de un ajuste manual de stock; debe coincidir con el backend. */
export enum TipoAjusteStock {
  ConteoFisico = 0,
  MermaRotura = 1,
  Correccion = 2,
  Otro = 3,
}

/** Movimiento del kárdex de un repuesto (mismo orden que el enum del backend). */
export enum TipoMovimientoInventario {
  SaldoInicial = 0,
  StockInicial = 1,
  Compra = 2,
  SalidaOrden = 3,
  DevolucionOrden = 4,
  Venta = 5,
  AnulacionVenta = 6,
  Ajuste = 7,
}

/** Estado de una parte del vehículo en la inspección (Sin novedad, Con daño, En reparación). */
export enum EstadoZonaVehiculo {
  Ok = 0,
  Atencion = 1,
  EnReparacion = 2,
}

export enum AccionAuditoria {
  Crear = 0,
  Editar = 1,
  Eliminar = 2,
  Anular = 3,
  Ajustar = 4,
  CambiarEstado = 5,
  /** Lo que una regla no permite y el Administrador hizo igual, con motivo. */
  Excepcion = 6,
}

/** Etiquetas legibles para mostrar en pantalla. */
export const ETIQUETAS = {
  estadoOrden: {
    [EstadoOrden.Abierta]: 'Abierta',
    [EstadoOrden.EnProceso]: 'En proceso',
    [EstadoOrden.Finalizada]: 'Finalizada',
    [EstadoOrden.Cerrada]: 'Cerrada',
    [EstadoOrden.Cancelada]: 'Cancelada',
  },
  estadoServicioOrden: {
    [EstadoServicioOrden.Pendiente]: 'Pendiente',
    [EstadoServicioOrden.EnProceso]: 'En proceso',
    [EstadoServicioOrden.Completado]: 'Completado',
  },
  estadoDiag: {
    [EstadoDiag.Registrado]: 'Registrado',
    [EstadoDiag.Revisado]: 'Revisado',
    [EstadoDiag.Anulado]: 'Anulado',
  },
  respuestaCliente: {
    [RespuestaCliente.Pendiente]: 'Pendiente',
    [RespuestaCliente.Aprobado]: 'Aprobado',
    [RespuestaCliente.Rechazado]: 'Rechazado',
  },
  estadoProforma: {
    [EstadoProforma.Emitida]: 'Emitida',
    [EstadoProforma.Anulada]: 'Anulada',
  },
  estadoVenta: {
    [EstadoVenta.Emitida]: 'Emitida',
    [EstadoVenta.Anulada]: 'Anulada',
  },
  estadoPago: {
    [EstadoPago.Pendiente]: 'Pendiente',
    [EstadoPago.Pagado]: 'Pagado',
  },
  metodoPago: {
    [MetodoPago.Efectivo]: 'Efectivo',
    [MetodoPago.QR]: 'QR',
    [MetodoPago.Otro]: 'Otro',
  },
  origenRepuesto: {
    [OrigenRepuesto.Inventario]: 'Del inventario',
    [OrigenRepuesto.ClienteTrae]: 'Lo trae el cliente',
    [OrigenRepuesto.CompraExterna]: 'Compra externa',
  },
  activoInactivo: {
    0: 'Activo',
    1: 'Inactivo',
  },
  estadoZonaVehiculo: {
    [EstadoZonaVehiculo.Ok]: 'Ok',
    [EstadoZonaVehiculo.Atencion]: 'Atención',
    [EstadoZonaVehiculo.EnReparacion]: 'En reparación',
  },
  accionAuditoria: {
    [AccionAuditoria.Crear]: 'Creó',
    [AccionAuditoria.Editar]: 'Editó',
    [AccionAuditoria.Eliminar]: 'Eliminó',
    [AccionAuditoria.Anular]: 'Anuló',
    [AccionAuditoria.Ajustar]: 'Ajustó',
    [AccionAuditoria.CambiarEstado]: 'Cambió estado',
    [AccionAuditoria.Excepcion]: 'Excepción',
  },
} as const;

/** Rol del usuario. El sistema solo maneja estos dos. */
export type Rol = 'Administrador' | 'Mecanico';
