namespace ServicarSossa.Domain.Enums;

/// <summary>
/// Todos estos enums se persisten como <c>string</c> en PostgreSQL mediante
/// <c>HasConversion&lt;string&gt;()</c>. Los nombres de los miembros deben coincidir
/// EXACTAMENTE con los valores permitidos por los CHECK constraints del DDL
/// (taller_automotriz_bd.sql); cualquier cambio aquí obliga a cambiar el CHECK.
/// </summary>

public enum EstadoUsuario { Activo, Inactivo }

public enum EstadoCliente { Activo, Inactivo }

/// <summary>
/// Documento con el que se identifica a un cliente: cédula de identidad o NIT
/// para Bolivia y DNI para Argentina. Cada uno tiene su propio formato.
/// </summary>
public enum TipoDocumento { CI, NIT, DNI }

/// <summary>
/// País de la placa de un vehículo. Bermejo es frontera: al taller entran
/// vehículos con placa boliviana y con placa argentina, y cada país tiene su
/// propio formato.
/// </summary>
public enum PaisPlaca { Bolivia, Argentina }

public enum EstadoServicio { Activo, Inactivo }

public enum EstadoOrden { Abierta, EnProceso, Finalizada, Cerrada, Cancelada }

/// <summary>
/// Estado del documento de cobro del taller (tabla proformas).
/// </summary>
public enum EstadoProforma { Emitida, Anulada }

/// <summary>Estado de una venta de mostrador (tabla ventas).</summary>
public enum EstadoVenta { Emitida, Anulada }

public enum EstadoPago { Pendiente, Pagado }

public enum EstadoDiag { Registrado, Revisado, Anulado }

/// <summary>
/// Respuesta del cliente al presupuesto aproximado del diagnóstico (tabla diagnosticos):
///   * <c>Pendiente</c> — se le presentó el estimado y aún no decide.
///   * <c>Aprobado</c>  — aceptó; recién ahí se puede crear la orden de trabajo.
///   * <c>Rechazado</c> — no acepta y retira el vehículo; no se genera orden.
/// </summary>
public enum RespuestaCliente { Pendiente, Aprobado, Rechazado }

/// <summary>Estado de cada servicio dentro de una orden (tabla orden_servicios).</summary>
public enum EstadoServicioOrden { Pendiente, EnProceso, Completado }

/// <summary>
/// De dónde sale el repuesto usado en una orden (tabla orden_repuestos):
///   * <c>Inventario</c>    — sale del stock del taller; se cobra y descuenta stock.
///   * <c>ClienteTrae</c>   — lo consigue el propio cliente; no se cobra ni afecta stock.
///   * <c>CompraExterna</c> — se compra fuera (otra tienda/depósito); se cobra al costo, sin stock.
/// </summary>
public enum OrigenRepuesto { Inventario, ClienteTrae, CompraExterna }

public enum MetodoPago { Efectivo, QR, Otro }

public enum FormatoReporte { Pdf, Excel, Csv }

/// <summary>
/// Acción registrada en la bitácora de auditoría (tabla auditoria).
/// <c>Excepcion</c> marca lo que una regla de negocio no permite y el
/// Administrador hizo igual con un motivo escrito: un segundo mecánico en una
/// orden o un servicio completado sin registrar su repuesto.
/// </summary>
public enum AccionAuditoria { Crear, Editar, Eliminar, Anular, Ajustar, CambiarEstado, Excepcion }

/// <summary>
/// Motivo de un ajuste manual de stock. No se persiste como columna: viaja en
/// el DTO y queda escrito en la descripción del registro de auditoría, para
/// justificar por qué el stock subió o bajó fuera de compras/ventas/órdenes.
/// </summary>
public enum TipoAjusteStock { ConteoFisico, MermaRotura, Correccion, Otro }

/// <summary>
/// Tipo de movimiento del kárdex. SaldoInicial: lo que había antes de que
/// existiera el kárdex; StockInicial: lo cargado al crear el repuesto (sin compra).
/// </summary>
public enum TipoMovimientoInventario
{
    SaldoInicial, StockInicial, Compra, SalidaOrden, DevolucionOrden, Venta, AnulacionVenta, Ajuste
}

/// <summary>
/// Para qué vehículos sirve un repuesto. Universal: insumos que van en
/// cualquier auto (aceite, líquido de frenos, fusibles). Específico: piezas que
/// solo calzan en ciertos vehículos (filtros, pastillas, discos, bujías); sus
/// vehículos están en <c>repuesto_compatibilidad</c>.
/// </summary>
public enum TipoAplicacionRepuesto { Universal, Especifico }

/// <summary>Qué tan adecuado es un repuesto para un vehículo dado.</summary>
public enum NivelCompatibilidad { Compatible, Universal, NoIndicado }

/// <summary>
/// Silueta vectorial a usar para el diagrama del vehículo (diagnóstico/orden).
/// No se persiste como columna: se infiere de Marca/Modelo vía
/// <see cref="ServicarSossa.Domain.Catalogos.CatalogoCarrocerias"/> en cada respuesta,
/// así que agregar un tipo nuevo no requiere migración de BD.
/// </summary>
public enum TipoCarroceria { Sedan, Suv, Pickup, Furgon, Moto, Camion, Hatchback, Generico }

/// <summary>Estado de una zona del vehículo marcada sobre el diagrama (tabla vehiculo_zonas).</summary>
public enum EstadoZonaVehiculo { Ok, Atencion, EnReparacion }
