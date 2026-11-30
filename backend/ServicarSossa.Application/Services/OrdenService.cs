using ServicarSossa.Application.Common;
using ServicarSossa.Application.DTOs.CategoriasRepuesto;
using ServicarSossa.Application.DTOs.Ordenes;
using ServicarSossa.Application.Interfaces;
using ServicarSossa.Domain.Entities;
using ServicarSossa.Domain.Enums;

namespace ServicarSossa.Application.Services;

/// <summary>
/// USU021-USU025 — órdenes de trabajo. La orden es la raíz de agregado: sus
/// mecánicos, servicios y repuestos se manipulan siempre a través de este servicio,
/// que es quien hace valer las reglas de estado y de stock.
/// </summary>
public class OrdenService(
    IOrdenRepository ordenes,
    IVehiculoRepository vehiculos,
    IUsuarioRepository usuarios,
    ITipoServicioRepository tiposServicio,
    IRepository<Repuesto> repuestos,
    IDiagnosticoRepository diagnosticos,
    IRepository<ComisionConfig> comisionesConfig,
    IRepository<Comision> comisiones,
    IRepository<OrdenServicio> ordenServicios,
    IRepository<OrdenRepuesto> ordenRepuestos,
    IProformaRepository proformas,
    IGeneradorId generadorId,
    IUnitOfWork unitOfWork,
    IAuditor auditor,
    IKardex kardex) : IOrdenService
{
    /// <summary>
    /// Transiciones permitidas. Cerrada y Cancelada son terminales: una orden
    /// cobrada o anulada no puede reabrirse sin falsear el histórico.
    /// </summary>
    private static readonly Dictionary<EstadoOrden, EstadoOrden[]> TransicionesValidas = new()
    {
        [EstadoOrden.Abierta] = [EstadoOrden.EnProceso, EstadoOrden.Cancelada],
        [EstadoOrden.EnProceso] = [EstadoOrden.Finalizada, EstadoOrden.Cancelada],
        [EstadoOrden.Finalizada] = [EstadoOrden.Cerrada, EstadoOrden.Cancelada],
        [EstadoOrden.Cerrada] = [],
        [EstadoOrden.Cancelada] = []
    };

    /// <summary>
    /// Estados en los que la orden todavía admite cambios en mecánicos asignados
    /// y en sus datos generales (fecha estimada, observaciones).
    /// </summary>
    private static bool EsEditable(EstadoOrden estado)
        => estado is EstadoOrden.Abierta or EstadoOrden.EnProceso;

    /// <summary>
    /// Servicios y repuestos solo se cargan una vez que el trabajo arrancó
    /// físicamente (orden En Proceso). Mientras la orden está Abierta el
    /// administrador solo arma el equipo de mecánicos; recién al Iniciar el
    /// trabajo tiene sentido registrar qué se hizo y qué se consumió.
    /// </summary>
    private static bool EsEditableParaTrabajo(EstadoOrden estado)
        => estado is EstadoOrden.EnProceso;

    /// <summary>
    /// Estados en los que aún se puede registrar el avance de un servicio.
    ///
    /// Incluye Finalizada a propósito: marcar un servicio como completado es
    /// registrar trabajo hecho, no alterar el contenido de la orden. Sin esto,
    /// una orden finalizada con un servicio pendiente quedaría atrapada — no se
    /// podría completar el servicio ni cerrar la orden.
    /// </summary>
    private static bool AdmiteAvanceDeServicios(EstadoOrden estado)
        => estado is EstadoOrden.Abierta or EstadoOrden.EnProceso or EstadoOrden.Finalizada;

    // ====================================================================== ORDEN

    public async Task<Result<IEnumerable<OrdenResponseDto>>> GetAllAsync(
        string? clienteId, string? vehiculoId, string? mecanicoId,
        EstadoOrden? estado, CancellationToken ct = default)
    {
        var lista = await ordenes.BuscarAsync(clienteId, vehiculoId, mecanicoId, estado, ct);
        return Result<IEnumerable<OrdenResponseDto>>.Ok(lista.Select(MapearResumen));
    }

    public async Task<Result<OrdenDetalleResponseDto>> GetByIdAsync(
        string id, CancellationToken ct = default)
    {
        var orden = await ordenes.GetDetalleAsync(id, ct);

        return orden is null
            ? Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {id}.")
            : Result<OrdenDetalleResponseDto>.Ok(MapearDetalle(orden));
    }

    /// <summary>
    /// Toda orden nace de un diagnóstico (regla de negocio): vehículo y
    /// cliente se deducen de él, así ninguna orden queda sin un motivo de
    /// ingreso registrado. Al crearla, el diagnóstico pasa a Revisado.
    /// </summary>
    public async Task<Result<OrdenDetalleResponseDto>> CreateAsync(
        OrdenRequestDto dto, string administradorId, CancellationToken ct = default)
    {
        var diagnostico = await diagnosticos.FirstOrDefaultAsync(
            d => d.DiagnosticoId == dto.DiagnosticoId, ct);

        if (diagnostico is null)
            return Result<OrdenDetalleResponseDto>.Fail(
                $"El diagnóstico {dto.DiagnosticoId} no existe.");

        if (diagnostico.Estado == EstadoDiag.Anulado)
            return Result<OrdenDetalleResponseDto>.Fail(
                "El diagnóstico está anulado: no puede generar una orden de trabajo.");

        // El cliente debe haber aprobado el presupuesto aproximado antes de abrir la orden.
        if (diagnostico.RespuestaCliente != RespuestaCliente.Aprobado)
            return Result<OrdenDetalleResponseDto>.Conflicto(
                diagnostico.RespuestaCliente == RespuestaCliente.Rechazado
                    ? "El cliente rechazó el presupuesto del diagnóstico: no se puede crear la orden."
                    : "El cliente aún no aprobó el presupuesto del diagnóstico. " +
                      "Registre la aprobación antes de crear la orden.");

        // Un diagnóstico genera como máximo una orden: evita duplicar el mismo motivo.
        var yaConvertido = await ordenes.ExistsAsync(
            o => o.DiagnosticoId == dto.DiagnosticoId, ct);

        if (yaConvertido)
            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"El diagnóstico {dto.DiagnosticoId} ya generó una orden de trabajo.");

        var vehiculo = await vehiculos.FirstOrDefaultAsync(
            v => v.VehiculoId == diagnostico.VehiculoId, ct);

        if (vehiculo is null)
            return Result<OrdenDetalleResponseDto>.Fail(
                $"El vehículo {diagnostico.VehiculoId} del diagnóstico ya no existe.");

        // Una orden abierta por vehículo evita duplicar trabajo sobre el mismo auto.
        var abierta = await ordenes.FirstOrDefaultAsync(
            o => o.VehiculoId == vehiculo.VehiculoId &&
                 (o.Estado == EstadoOrden.Abierta || o.Estado == EstadoOrden.EnProceso), ct);

        if (abierta is not null)
            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"El vehículo {vehiculo.Placa} ya tiene la orden {abierta.OrdenId} en curso.");

        var orden = new OrdenTrabajo
        {
            OrdenId = await generadorId.SiguienteAsync<OrdenTrabajo>("ORD", ct),
            VehiculoId = vehiculo.VehiculoId,
            ClienteId = vehiculo.ClienteId,          // se deduce del vehículo
            AdministradorId = administradorId,
            DiagnosticoId = diagnostico.DiagnosticoId,
            FechaCreacion = DateTime.UtcNow,
            FechaEstimada = dto.FechaEstimada,
            Estado = EstadoOrden.Abierta,
            Observaciones = string.IsNullOrWhiteSpace(dto.Observaciones)
                ? null
                : dto.Observaciones.Trim()
        };

        await ordenes.AddAsync(orden, ct);
        await ordenes.SaveChangesAsync(ct);

        // El diagnóstico ya fue atendido: pasa de Registrado a Revisado.
        if (diagnostico.Estado == EstadoDiag.Registrado)
        {
            diagnostico.Estado = EstadoDiag.Revisado;
            diagnostico.FechaModificacion = DateTime.UtcNow;
            await diagnosticos.SaveChangesAsync(ct);
        }

        return await RecargarAsync(orden.OrdenId, "Orden de trabajo creada a partir del diagnóstico.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> UpdateAsync(
        string id, OrdenUpdateDto dto, string usuarioId, CancellationToken ct = default)
    {
        var orden = await ordenes.FirstOrDefaultAsync(o => o.OrdenId == id, ct);

        if (orden is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {id}.");

        if (!EsEditable(orden.Estado))
            return Result<OrdenDetalleResponseDto>.Fail(
                $"No se puede modificar una orden en estado {orden.Estado}.");

        orden.FechaEstimada = dto.FechaEstimada;
        orden.Observaciones = string.IsNullOrWhiteSpace(dto.Observaciones)
            ? null
            : dto.Observaciones.Trim();

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Editar, "Orden", id,
            $"Actualizó la fecha estimada y las observaciones de la orden {id}.", ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(id, "Orden actualizada correctamente.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> CambiarEstadoAsync(
        string id, CambiarEstadoOrdenDto dto, string usuarioId, bool esAdministrador,
        CancellationToken ct = default)
    {
        var orden = await ordenes.FirstOrDefaultAsync(o => o.OrdenId == id, ct);

        if (orden is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {id}.");

        // El Administrador asigna el mecánico e inicia el trabajo; el mecánico
        // asignado lo finaliza. Cancelar y cerrar también son del Administrador:
        // el cierre descuenta stock y calcula comisiones.
        if (!esAdministrador)
        {
            if (dto.Estado is EstadoOrden.EnProceso)
                return Result<OrdenDetalleResponseDto>.Fail(
                    "Solo el Administrador puede iniciar el trabajo de una orden.");

            if (dto.Estado is EstadoOrden.Cancelada or EstadoOrden.Cerrada)
                return Result<OrdenDetalleResponseDto>.Fail(
                    "Solo el Administrador puede cancelar o cerrar una orden.");

            var acceso = await ValidarResponsableAsync(id, usuarioId, esAdministrador, ct);
            if (acceso is not null) return acceso;
        }

        if (orden.Estado == dto.Estado)
            return Result<OrdenDetalleResponseDto>.Fail($"La orden ya está {dto.Estado}.");

        var permitidos = TransicionesValidas[orden.Estado];

        if (!permitidos.Contains(dto.Estado))
            return Result<OrdenDetalleResponseDto>.Fail(
                permitidos.Length == 0
                    ? $"La orden está {orden.Estado}: es un estado final y no admite cambios."
                    : $"No se puede pasar de {orden.Estado} a {dto.Estado}. " +
                      $"Estados válidos: {string.Join(", ", permitidos)}.");

        // Finalizar declara que el trabajo terminó. Permitirlo con servicios a
        // medias dejaría la orden sin salida: el cierre los exige completos y
        // los estados anteriores ya no son alcanzables.
        if (dto.Estado == EstadoOrden.Finalizada)
        {
            var hayPendientes = await ordenes.ExistsAsync(
                o => o.OrdenId == id &&
                     o.Servicios.Any(s => s.Estado != EstadoServicioOrden.Completado), ct);

            if (hayPendientes)
                return Result<OrdenDetalleResponseDto>.Fail(
                    "La orden tiene servicios sin completar. " +
                    "Márquelos como Completado antes de finalizar el trabajo.");

            // Un trabajo fuera de catálogo cargado por el mecánico queda sin precio
            // hasta que el Administrador lo pone; sin él, el total y la comisión salen mal.
            if (!esAdministrador)
            {
                var sinPrecio = await ordenes.GetServiciosDeOrdenAsync(id, ct);
                var falta = sinPrecio.FirstOrDefault(s => s.ServicioId is null && s.Precio == 0);
                if (falta is not null)
                    return Result<OrdenDetalleResponseDto>.Fail(
                        $"Falta el precio de “{NombreDe(falta)}”. Avise al Administrador para que lo ponga " +
                        "y después finalice el trabajo.");
            }
        }

        // El cierre no es un simple cambio de estado: mueve stock y genera comisiones.
        if (dto.Estado == EstadoOrden.Cerrada)
            return await CerrarOrdenAsync(id, usuarioId, ct);

        orden.Estado = dto.Estado;

        await auditor.RegistrarAsync(
            usuarioId,
            dto.Estado == EstadoOrden.Cancelada ? AccionAuditoria.Anular : AccionAuditoria.CambiarEstado,
            "Orden", id, $"Marcó la orden {id} como {Etiqueta(dto.Estado)}.", ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(id, $"Orden marcada como {Etiqueta(dto.Estado)}.", ct);
    }

    /// <summary>
    /// Regla de negocio 1 del proyecto. En una sola transacción:
    /// descuenta el stock de cada repuesto consumido, calcula la comisión de cada
    /// mecánico sobre los servicios que ejecutó, y sella la fecha de cierre.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>> CerrarOrdenAsync(
        string ordenId, string usuarioId, CancellationToken ct)
    {
        var orden = await ordenes.GetParaCierreAsync(ordenId, ct);

        if (orden is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {ordenId}.");

        // Cerrar con trabajo a medias dejaría comisiones mal calculadas.
        var pendientes = orden.Servicios
            .Where(s => s.Estado != EstadoServicioOrden.Completado)
            .ToList();

        if (pendientes.Count > 0)
            return Result<OrdenDetalleResponseDto>.Fail(
                $"La orden tiene {pendientes.Count} servicio(s) sin completar. " +
                "Complételos antes de cerrar la orden.");

        // Validación previa de stock: si falta, abortamos antes de tocar nada.
        // Solo los repuestos de inventario descuentan stock; el que trae el cliente
        // y la compra externa no salen del almacén del taller.
        var consumosInventario = orden.Repuestos
            .Where(r => r.Origen == OrigenRepuesto.Inventario && r.RepuestoId is not null)
            .ToList();

        foreach (var consumo in consumosInventario)
        {
            var repuesto = await repuestos.GetByIdAsync(consumo.RepuestoId!, ct);

            if (repuesto is null)
                return Result<OrdenDetalleResponseDto>.Fail(
                    $"El repuesto {consumo.RepuestoId} de la orden ya no existe.");

            if (repuesto.StockActual < consumo.Cantidad)
                return Result<OrdenDetalleResponseDto>.Conflicto(
                    $"Stock insuficiente de '{repuesto.Nombre}': " +
                    $"quedan {repuesto.StockActual} y la orden consume {consumo.Cantidad}.");
        }

        var resultado = await unitOfWork.EjecutarEnTransaccionAsync(async token =>
        {
            // 1. Descontar stock de cada repuesto de inventario consumido.
            foreach (var consumo in consumosInventario)
            {
                var repuesto = await repuestos.GetByIdAsync(consumo.RepuestoId!, token);
                repuesto!.StockActual -= consumo.Cantidad;

                await kardex.RegistrarAsync(
                    repuesto, TipoMovimientoInventario.SalidaOrden, -consumo.Cantidad, usuarioId,
                    ordenId, $"Usado en la orden {ordenId}", consumo.PrecioUnitario, token);
            }

            // 2. Comisión por mecánico sobre los servicios que ejecutó.
            var porMecanico = orden.Servicios
                .GroupBy(s => s.MecanicoId)
                .Select(g => new { MecanicoId = g.Key, Suma = g.Sum(s => s.Precio) })
                .Where(x => x.Suma > 0);

            foreach (var item in porMecanico)
            {
                var config = await comisionesConfig.FirstOrDefaultAsync(
                    c => c.MecanicoId == item.MecanicoId, token);

                // Sin porcentaje configurado no hay comisión que calcular.
                if (config is null || config.Porcentaje <= 0) continue;

                await comisiones.AddAsync(new Comision
                {
                    ComisionId = await generadorId.SiguienteAsync<Comision>("COM", token),
                    OrdenId = orden.OrdenId,
                    MecanicoId = item.MecanicoId,
                    Monto = Math.Round(item.Suma * config.Porcentaje / 100m, 2),
                    FechaCalculo = DateTime.UtcNow,
                    EstadoPago = EstadoPago.Pendiente
                }, token);

                // Se guarda dentro del bucle para que el generador de IDs vea la
                // comisión recién insertada y no repita el código en la siguiente vuelta.
                await comisiones.SaveChangesAsync(token);
            }

            // 3. Sellar el cierre.
            orden.Estado = EstadoOrden.Cerrada;
            orden.FechaCierre = DateTime.UtcNow;

            await auditor.RegistrarAsync(
                usuarioId, AccionAuditoria.CambiarEstado, "Orden", ordenId,
                $"Cerró la orden {ordenId}: stock descontado y comisiones calculadas.", token);

            await ordenes.SaveChangesAsync(token);

            return true;
        }, ct);

        return resultado
            ? await RecargarAsync(ordenId,
                "Orden cerrada: stock descontado y comisiones calculadas.", ct)
            : Result<OrdenDetalleResponseDto>.Fail("No se pudo cerrar la orden.");
    }

    // ================================================================= CORRECCIÓN

    public async Task<Result<OrdenDetalleResponseDto>> CorregirAsync(
        string ordenId, CorregirOrdenDto dto, string usuarioId, CancellationToken ct = default)
    {
        var orden = await ordenes.GetParaCierreAsync(ordenId, ct);

        if (orden is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {ordenId}.");

        if (orden.Estado is not (EstadoOrden.Finalizada or EstadoOrden.Cerrada))
            return Result<OrdenDetalleResponseDto>.Fail(orden.Estado == EstadoOrden.EnProceso
                ? "La orden está en proceso: sus servicios y repuestos ya se pueden editar."
                : $"Una orden {orden.Estado} no se puede corregir.");

        // Lo que ya salió del taller no se reescribe en silencio: pagos del
        // cliente o una comisión ya pagada al mecánico.
        var proforma = await proformas.FirstOrDefaultAsync(
            p => p.OrdenId == ordenId && p.Estado == EstadoProforma.Emitida, ct);

        if (proforma is not null && await proformas.TienePagosAsync(proforma.ProformaId, ct))
            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"La proforma {proforma.ProformaId} tiene pagos registrados: revierta primero los pagos " +
                "en Pagos y vuelva a intentar.");

        var comisionesOrden = (await comisiones.FindAsync(c => c.OrdenId == ordenId, ct)).ToList();
        var pagada = comisionesOrden.FirstOrDefault(c => c.EstadoPago == EstadoPago.Pagado);

        if (pagada is not null)
            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"La comisión {pagada.ComisionId} de esta orden ya se le pagó al mecánico: " +
                "por ahora una orden con comisión pagada no se puede corregir.");

        // Las proformas emitidas antes de guardar copias del detalle se copian
        // ahora, antes de que la orden cambie: así su PDF sigue mostrando lo
        // que se le entregó al cliente.
        var sinCopia = (await proformas.FindAsync(p => p.OrdenId == ordenId && p.Detalle == null, ct)).ToList();
        if (sinCopia.Count > 0 && await ordenes.GetDetalleAsync(ordenId, ct) is { } detalleActual)
        {
            var copia = ArmadorComprobantes.CopiaDetalle(detalleActual);
            foreach (var p in sinCopia)
            {
                if (proforma is not null && p.ProformaId == proforma.ProformaId)
                    proforma.Detalle = copia;
                else
                {
                    p.Detalle = copia;
                    proformas.Update(p);
                }
            }
        }

        var estabaCerrada = orden.Estado == EstadoOrden.Cerrada;
        var hechos = new List<string>();

        var resultado = await unitOfWork.EjecutarEnTransaccionAsync(async token =>
        {
            // Deshacer el cierre: al volver a cerrar se descuenta el stock y se
            // calculan las comisiones de nuevo, con los datos ya corregidos.
            if (estabaCerrada)
            {
                var devueltas = 0;
                foreach (var consumo in orden.Repuestos.Where(r => r.Origen == OrigenRepuesto.Inventario && r.RepuestoId is not null))
                {
                    var repuesto = await repuestos.GetByIdAsync(consumo.RepuestoId!, token);
                    if (repuesto is null) continue;
                    repuesto.StockActual += consumo.Cantidad;
                    devueltas += consumo.Cantidad;

                    await kardex.RegistrarAsync(
                        repuesto, TipoMovimientoInventario.DevolucionOrden, consumo.Cantidad, usuarioId,
                        ordenId, $"Devuelto al reabrir la orden {ordenId} para corregirla",
                        consumo.PrecioUnitario, token);
                }
                if (devueltas > 0) hechos.Add($"devolvió {devueltas} unidad(es) de repuesto al stock");

                foreach (var comision in comisionesOrden) comisiones.Remove(comision);
                if (comisionesOrden.Count > 0) hechos.Add($"quitó {comisionesOrden.Count} comisión(es) pendiente(s)");

                orden.FechaCierre = null;
            }

            if (proforma is not null)
            {
                proforma.Estado = EstadoProforma.Anulada;
                hechos.Add($"anuló la proforma {proforma.ProformaId}");
                await auditor.RegistrarAsync(
                    usuarioId, AccionAuditoria.Anular, "Proforma", proforma.ProformaId,
                    $"Anuló la proforma {proforma.ProformaId} para corregir la orden {ordenId}.", token);
            }

            orden.Estado = EstadoOrden.EnProceso;

            await auditor.RegistrarAsync(
                usuarioId, AccionAuditoria.Excepcion, "Orden", ordenId,
                $"Reabrió la orden {ordenId} ({(estabaCerrada ? "Cerrada" : "Finalizada")}) para corregirla" +
                (hechos.Count > 0 ? $": {string.Join(", ", hechos)}" : "") + $". Motivo: {dto.Motivo.Trim()}", token);

            await ordenes.SaveChangesAsync(token);
            return true;
        }, ct);

        return resultado
            ? await RecargarAsync(ordenId, "Orden reabierta para corregir.", ct)
            : Result<OrdenDetalleResponseDto>.Fail("No se pudo reabrir la orden.");
    }

    // ================================================================== MECÁNICOS

    public async Task<Result<OrdenDetalleResponseDto>> AsignarMecanicoAsync(
        string ordenId, AsignarMecanicoDto dto, string usuarioId, CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenEditableAsync(ordenId, ct);
        if (validacion is not null) return validacion;

        var mecanico = await usuarios.GetByIdConRolAsync(dto.MecanicoId, ct);

        if (mecanico is null)
            return Result<OrdenDetalleResponseDto>.Fail($"El usuario {dto.MecanicoId} no existe.");

        // El administrador (dueño) también trabaja vehículos cuando el taller se satura,
        // así que ambos roles pueden asignarse como trabajadores de una orden.
        if (mecanico.Rol.NombreRol is not ("Mecanico" or "Administrador"))
            return Result<OrdenDetalleResponseDto>.Fail(
                $"{mecanico.Nombre} {mecanico.Apellido} no puede asignarse a una orden.");

        if (mecanico.Estado == EstadoUsuario.Inactivo)
            return Result<OrdenDetalleResponseDto>.Fail(
                $"{mecanico.Nombre} {mecanico.Apellido} está inactivo.");

        var asignados = await ordenes.GetMecanicosAsignadosAsync(ordenId, ct);

        if (asignados.Any(a => a.MecanicoId == dto.MecanicoId))
            return Result<OrdenDetalleResponseDto>.Conflicto(
                "El mecánico ya está asignado a esta orden.");

        // Regla del taller: una orden la trabaja un solo mecánico. Sumar otro es
        // una excepción del Administrador y exige dejar escrito por qué.
        var motivo = dto.MotivoExcepcion?.Trim();
        var esExcepcion = asignados.Count > 0;

        if (esExcepcion && string.IsNullOrEmpty(motivo))
            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"La orden ya la trabaja {NombreDe(asignados[0].Mecanico)}. " +
                "Una orden se trabaja con un solo mecánico: para sumar a otro, " +
                "indique el motivo de la excepción.");

        // Aviso blando: no se bloquea trabajar dos vehículos, pero se advierte.
        var enOtraOrden = await ordenes.ExistsAsync(
            o => o.OrdenId != ordenId
                && (o.Estado == EstadoOrden.Abierta || o.Estado == EstadoOrden.EnProceso)
                && o.Mecanicos.Any(m => m.MecanicoId == dto.MecanicoId), ct);

        ordenes.AgregarMecanico(new OrdenMecanico
        {
            OrdenId = ordenId,
            MecanicoId = dto.MecanicoId,
            FechaAsignacion = DateTime.UtcNow
        });

        if (!esExcepcion)
            await auditor.RegistrarAsync(
                usuarioId, AccionAuditoria.Editar, "Orden", ordenId,
                $"Asignó a {NombreDe(mecanico)} como mecánico de la orden {ordenId}.", ct);
        else
            await auditor.RegistrarAsync(
                usuarioId, AccionAuditoria.Excepcion, "Orden", ordenId,
                $"Asignó a {NombreDe(mecanico)} como mecánico adicional de la orden {ordenId} " +
                $"(ya la trabajaba {string.Join(", ", asignados.Select(a => NombreDe(a.Mecanico)))}). " +
                $"Motivo: {motivo}", ct);

        await ordenes.SaveChangesAsync(ct);

        var mensaje = esExcepcion
            ? "Mecánico asignado como excepción: quedó registrado en auditoría."
            : enOtraOrden
                ? $"Mecánico asignado. Aviso: {mecanico.Nombre} ya está trabajando en otra orden activa."
                : "Mecánico asignado correctamente.";

        return await RecargarAsync(ordenId, mensaje, ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> QuitarMecanicoAsync(
        string ordenId, string mecanicoId, string usuarioId, CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenEditableAsync(ordenId, ct);
        if (validacion is not null) return validacion;

        var asignacion = await ordenes.GetMecanicoAsignadoAsync(ordenId, mecanicoId, ct);

        if (asignacion is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado(
                $"El mecánico {mecanicoId} no está asignado a la orden {ordenId}.");

        // Quitarlo dejaría sus servicios huérfanos y falsearía el cálculo de comisiones.
        var tieneServicios = await ordenes.ExistsAsync(
            o => o.OrdenId == ordenId && o.Servicios.Any(s => s.MecanicoId == mecanicoId), ct);

        if (tieneServicios)
            return Result<OrdenDetalleResponseDto>.Conflicto(
                "No se puede desasignar al mecánico: tiene servicios registrados en la orden. " +
                "Quite primero esos servicios.");

        var mecanico = await usuarios.GetByIdConRolAsync(mecanicoId, ct);

        ordenes.QuitarMecanico(asignacion);

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Editar, "Orden", ordenId,
            $"Quitó a {NombreDe(mecanico)} de la orden {ordenId}.", ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Mecánico desasignado correctamente.", ct);
    }

    // ================================================================== SERVICIOS

    public async Task<Result<OrdenDetalleResponseDto>> AgregarServicioAsync(
        string ordenId, OrdenServicioRequestDto dto, string usuarioId, bool esAdministrador,
        CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenParaTrabajoAsync(ordenId, ct)
            ?? await ValidarResponsableAsync(ordenId, usuarioId, esAdministrador, ct);
        if (validacion is not null) return validacion;

        // El servicio lo ejecuta el mecánico de la orden. Solo hay que elegir
        // cuando la orden tiene más de uno (excepción); si no, se toma el único.
        var asignados = await ordenes.GetMecanicosAsignadosAsync(ordenId, ct);
        string mecanicoId;

        if (!esAdministrador)
        {
            // El mecánico registra su propio trabajo, no el de otro.
            mecanicoId = usuarioId;
        }
        else if (!string.IsNullOrWhiteSpace(dto.MecanicoId))
        {
            if (asignados.All(a => a.MecanicoId != dto.MecanicoId))
                return Result<OrdenDetalleResponseDto>.Fail(
                    $"El mecánico {dto.MecanicoId} no está asignado a esta orden. " +
                    "Asígnelo antes de registrarle servicios.");

            mecanicoId = dto.MecanicoId;
        }
        else if (asignados.Count == 1)
        {
            mecanicoId = asignados[0].MecanicoId;
        }
        else
        {
            return Result<OrdenDetalleResponseDto>.Fail(asignados.Count == 0
                ? "Asigne primero el mecánico de la orden: el servicio debe tener un responsable."
                : "La orden tiene más de un mecánico: indique quién ejecuta el servicio.");
        }

        if (!string.IsNullOrWhiteSpace(dto.DiagnosticoId)
            && !await diagnosticos.ExistsAsync(d => d.DiagnosticoId == dto.DiagnosticoId, ct))
            return Result<OrdenDetalleResponseDto>.Fail(
                $"El diagnóstico {dto.DiagnosticoId} no existe.");

        var servicio = new OrdenServicio
        {
            OrdenServicioId = await generadorId.SiguienteAsync<OrdenServicio>("OSR", ct),
            OrdenId = ordenId,
            DiagnosticoId = string.IsNullOrWhiteSpace(dto.DiagnosticoId) ? null : dto.DiagnosticoId,
            MecanicoId = mecanicoId,
            Descripcion = string.IsNullOrWhiteSpace(dto.Descripcion) ? null : dto.Descripcion.Trim(),
            Estado = EstadoServicioOrden.Pendiente
        };

        string nombreServicio;

        if (!string.IsNullOrWhiteSpace(dto.ServicioId))
        {
            var tipoServicio = await tiposServicio.FirstOrDefaultAsync(
                s => s.ServicioId == dto.ServicioId, ct);

            if (tipoServicio is null)
                return Result<OrdenDetalleResponseDto>.Fail($"El servicio {dto.ServicioId} no existe.");

            if (tipoServicio.Estado == EstadoServicio.Inactivo)
                return Result<OrdenDetalleResponseDto>.Fail(
                    $"El servicio '{tipoServicio.Nombre}' está dado de baja del catálogo.");

            servicio.ServicioId = tipoServicio.ServicioId;
            // Congela el precio: si el catálogo cambia después, la orden no se altera.
            // Solo el Administrador lo ajusta; el mecánico cobra el del catálogo
            // (su comisión se calcula sobre este monto).
            servicio.Precio = esAdministrador
                ? dto.Precio ?? tipoServicio.PrecioBase
                : tipoServicio.PrecioBase;
            // Igual con la regla del repuesto: la decide el catálogo, no la orden.
            servicio.RequiereRepuesto = tipoServicio.RequiereRepuesto;
            nombreServicio = tipoServicio.Nombre;
        }
        else
        {
            // Servicio fuera de catálogo: nombre y precio se registran sueltos. El
            // precio lo pone solo el Administrador (de él sale la comisión del
            // mecánico): si lo carga el mecánico queda en Bs 0, "falta el precio".
            if (esAdministrador && (dto.Precio is null || dto.Precio <= 0))
                return Result<OrdenDetalleResponseDto>.Fail(
                    "Un servicio fuera de catálogo exige el precio cobrado.");

            servicio.NombreLibre = dto.NombreLibre!.Trim();
            servicio.Precio = esAdministrador ? dto.Precio!.Value : 0m;
            servicio.RequiereRepuesto = dto.RequiereRepuesto ?? false;
            nombreServicio = servicio.NombreLibre;
        }

        await ordenes.AgregarServicioAsync(servicio, ct);

        var responsable = asignados.FirstOrDefault(a => a.MecanicoId == mecanicoId)?.Mecanico;
        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Crear, "Orden", ordenId,
            $"Agregó el servicio “{nombreServicio}” " +
            (servicio.ServicioId is null && servicio.Precio == 0
                ? "(falta el precio, lo pone el Administrador) "
                : $"(Bs {servicio.Precio:N2}) ") +
            $"a la orden {ordenId}, a cargo de {NombreDe(responsable)}.", ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Servicio agregado a la orden.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> CambiarEstadoServicioAsync(
        string ordenId, string ordenServicioId, CambiarEstadoOrdenServicioDto dto,
        string usuarioId, bool esAdministrador, CancellationToken ct = default)
    {
        var validacion = await ValidarAvanceServiciosAsync(ordenId, ct)
            ?? await ValidarResponsableAsync(ordenId, usuarioId, esAdministrador, ct);
        if (validacion is not null) return validacion;

        var servicio = await ordenes.GetServicioAsync(ordenServicioId, ct);

        if (servicio is null || servicio.OrdenId != ordenId)
            return Result<OrdenDetalleResponseDto>.NoEncontrado(
                $"El servicio {ordenServicioId} no pertenece a la orden {ordenId}.");

        if (servicio.Estado == dto.Estado)
            return Result<OrdenDetalleResponseDto>.Fail($"El servicio ya está {dto.Estado}.");

        // Un servicio a la vez: el mecánico no empieza (ni da por hecho) otro
        // trabajo mientras tiene uno en proceso en esta misma orden.
        var arranca = dto.Estado == EstadoServicioOrden.EnProceso
            || (dto.Estado == EstadoServicioOrden.Completado && servicio.Estado == EstadoServicioOrden.Pendiente);

        if (arranca)
        {
            var enCurso = await ordenes.GetServicioEnCursoAsync(
                ordenId, servicio.MecanicoId, ordenServicioId, ct);

            if (enCurso is not null)
                return Result<OrdenDetalleResponseDto>.Conflicto(
                    $"Primero termine “{NombreDe(enCurso)}”, que está en proceso. " +
                    $"Recién después puede {(dto.Estado == EstadoServicioOrden.EnProceso ? "iniciar" : "completar")} " +
                    $"“{NombreDe(servicio)}”: un mecánico trabaja un servicio a la vez.");
        }

        // Sin el repuesto registrado, completar el servicio deja la orden
        // inconsistente (un cambio de aceite sin aceite). Solo el Administrador
        // puede hacerlo igual, escribiendo el motivo.
        if (dto.Estado == EstadoServicioOrden.Completado && servicio.RequiereRepuesto
            && !await ordenRepuestos.ExistsAsync(r => r.OrdenServicioId == ordenServicioId, ct))
        {
            var motivo = dto.MotivoSinRepuesto?.Trim();

            if (string.IsNullOrEmpty(motivo))
                return Result<OrdenDetalleResponseDto>.Conflicto(
                    $"“{NombreDe(servicio)}” usa repuestos: registre en la orden el repuesto que se usó " +
                    "(del inventario, traído por el cliente o comprado afuera) antes de completarlo.");

            if (!esAdministrador)
                return Result<OrdenDetalleResponseDto>.Fail(
                    "Solo el Administrador puede completar un servicio sin registrar su repuesto.");

            await auditor.RegistrarAsync(
                usuarioId, AccionAuditoria.Excepcion, "Orden", ordenId,
                $"Completó “{NombreDe(servicio)}” ({ordenServicioId}) sin registrar repuesto. " +
                $"Motivo: {motivo}", ct);
        }

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.CambiarEstado, "Orden", ordenId,
            $"Marcó “{NombreDe(servicio)}” como {Etiqueta(dto.Estado)} en la orden {ordenId}.", ct);

        servicio.Estado = dto.Estado;
        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, $"Servicio marcado como {Etiqueta(dto.Estado)}.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> EditarServicioAsync(
        string ordenId, string ordenServicioId, EditarOrdenServicioDto dto, string usuarioId,
        CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenParaTrabajoAsync(ordenId, ct);
        if (validacion is not null) return validacion;

        var servicio = await ordenes.GetServicioAsync(ordenServicioId, ct);

        if (servicio is null || servicio.OrdenId != ordenId)
            return Result<OrdenDetalleResponseDto>.NoEncontrado(
                $"El servicio {ordenServicioId} no pertenece a la orden {ordenId}.");

        var antes = servicio.Precio;
        servicio.Precio = dto.Precio;
        servicio.Descripcion = string.IsNullOrWhiteSpace(dto.Descripcion) ? null : dto.Descripcion.Trim();

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Editar, "Orden", ordenId,
            antes == dto.Precio
                ? $"Editó el detalle de “{NombreDe(servicio)}” en la orden {ordenId}."
                : $"Cambió el precio de “{NombreDe(servicio)}” de Bs {antes:N2} a Bs {dto.Precio:N2} en la orden {ordenId}.",
            ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Servicio actualizado.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> GuardarNotaServicioAsync(
        string ordenId, string ordenServicioId, string? nota, string usuarioId, bool esAdministrador,
        CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenParaTrabajoAsync(ordenId, ct)
            ?? await ValidarResponsableAsync(ordenId, usuarioId, esAdministrador, ct);
        if (validacion is not null) return validacion;

        var servicio = await ordenes.GetServicioAsync(ordenServicioId, ct);

        if (servicio is null || servicio.OrdenId != ordenId)
            return Result<OrdenDetalleResponseDto>.NoEncontrado(
                $"El servicio {ordenServicioId} no pertenece a la orden {ordenId}.");

        var limpia = string.IsNullOrWhiteSpace(nota) ? null : nota.Trim();
        if (limpia == servicio.Descripcion) return await RecargarAsync(ordenId, "Nota guardada.", ct);

        servicio.Descripcion = limpia;

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Editar, "Orden", ordenId,
            limpia is null
                ? $"Borró la nota de “{NombreDe(servicio)}” en la orden {ordenId}."
                : $"Anotó en “{NombreDe(servicio)}” de la orden {ordenId}: {limpia}",
            ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Nota guardada.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> QuitarServicioAsync(
        string ordenId, string ordenServicioId, string usuarioId, bool esAdministrador,
        CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenParaTrabajoAsync(ordenId, ct)
            ?? await ValidarResponsableAsync(ordenId, usuarioId, esAdministrador, ct);
        if (validacion is not null) return validacion;

        var servicio = await ordenes.GetServicioAsync(ordenServicioId, ct);

        if (servicio is null || servicio.OrdenId != ordenId)
            return Result<OrdenDetalleResponseDto>.NoEncontrado(
                $"El servicio {ordenServicioId} no pertenece a la orden {ordenId}.");

        // Sus repuestos se van con él: sueltos en la orden no se verían en
        // ninguna tarjeta y se descontarían del stock al cerrar. El stock no
        // se toca aquí porque recién se descuenta al cerrar la orden.
        var suyos = (await ordenRepuestos.FindAsync(r => r.OrdenServicioId == ordenServicioId, ct)).ToList();
        foreach (var linea in suyos) ordenes.QuitarRepuesto(linea);

        ordenes.QuitarServicio(servicio);

        var nombres = new List<string>();
        foreach (var r in suyos)
        {
            var nombre = r.Descripcion;
            if (r.RepuestoId is not null)
                nombre = (await repuestos.FirstOrDefaultAsync(x => x.RepuestoId == r.RepuestoId, ct))?.Nombre ?? r.RepuestoId;
            nombres.Add($"{nombre} × {r.Cantidad}");
        }
        var conRepuestos = suyos.Count == 0 ? "" : " con sus repuestos: " + string.Join(", ", nombres);
        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Eliminar, "Orden", ordenId,
            $"Quitó el servicio “{NombreDe(servicio)}” (Bs {servicio.Precio:N2}) de la orden {ordenId}{conRepuestos}.", ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Servicio quitado de la orden.", ct);
    }

    // ================================================================== REPUESTOS

    public async Task<Result<OrdenDetalleResponseDto>> AgregarRepuestoAsync(
        string ordenId, OrdenRepuestoRequestDto dto, string usuarioId, bool esAdministrador,
        CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenParaTrabajoAsync(ordenId, ct)
            ?? await ValidarResponsableAsync(ordenId, usuarioId, esAdministrador, ct);
        if (validacion is not null) return validacion;

        // Todo repuesto es de un trabajo: sin él no habría categoría que controlar ni
        // forma de saber para qué se usó. Si el trabajo no está, se agrega primero.
        if (string.IsNullOrWhiteSpace(dto.OrdenServicioId))
            return Result<OrdenDetalleResponseDto>.Fail(
                "Indique para qué trabajo es el repuesto. " +
                "Si el trabajo no está en la orden, agréguelo primero con «Agregar trabajo».");

        OrdenServicio? servicio = null;

        if (!string.IsNullOrWhiteSpace(dto.OrdenServicioId))
        {
            servicio = await ordenes.GetServicioAsync(dto.OrdenServicioId, ct);

            if (servicio is null || servicio.OrdenId != ordenId)
                return Result<OrdenDetalleResponseDto>.Fail(
                    $"El servicio {dto.OrdenServicioId} no pertenece a la orden {ordenId}.");
        }

        // Reemplazo: la línea que se quita debe ser de este mismo trabajo.
        OrdenRepuesto? reemplazada = null;
        if (servicio is not null && !string.IsNullOrWhiteSpace(dto.ReemplazaOrdenRepuestoId))
        {
            reemplazada = await ordenes.GetRepuestoAsync(dto.ReemplazaOrdenRepuestoId, ct);
            if (reemplazada is null || reemplazada.OrdenId != ordenId
                || reemplazada.OrdenServicioId != servicio.OrdenServicioId)
                return Result<OrdenDetalleResponseDto>.Fail(
                    "La línea que se quiere reemplazar no es de este trabajo.");
        }

        string nombreRepuesto;

        var linea = new OrdenRepuesto
        {
            OrdenRepuestoId = await generadorId.SiguienteAsync<OrdenRepuesto>("ORE", ct),
            OrdenId = ordenId,
            OrdenServicioId = string.IsNullOrWhiteSpace(dto.OrdenServicioId) ? null : dto.OrdenServicioId,
            Origen = dto.Origen,
            Cantidad = dto.Cantidad
        };

        if (dto.Origen == OrigenRepuesto.Inventario)
        {
            var repuesto = await repuestos.FirstOrDefaultAsync(r => r.RepuestoId == dto.RepuestoId, ct);

            if (repuesto is null)
                return Result<OrdenDetalleResponseDto>.Fail($"El repuesto {dto.RepuestoId} no existe.");

            // Regla de negocio 3: verificar disponibilidad antes de permitir el registro.
            if (repuesto.StockActual < dto.Cantidad)
                return Result<OrdenDetalleResponseDto>.Conflicto(
                    $"Stock insuficiente de '{repuesto.Nombre}': " +
                    $"disponibles {repuesto.StockActual}, solicitados {dto.Cantidad}.");

            var errorCategoria = await ValidarCategoriaRepuestoAsync(
                ordenId, servicio, repuesto, dto.MotivoCategoria, usuarioId, esAdministrador, ct);
            if (errorCategoria is not null) return errorCategoria;

            var errorRepetido = await ValidarRepuestoRepetidoAsync(
                ordenId, servicio, repuesto, reemplazada?.OrdenRepuestoId, ct);
            if (errorRepetido is not null) return errorRepetido;

            if (servicio is not null)
            {
                var errorParecido = await ValidarPiezaParecidaAsync(
                    servicio, repuesto.Nombre, soloEscritasAMano: true, reemplazada?.OrdenRepuestoId, ct);
                if (errorParecido is not null) return errorParecido;
            }

            linea.RepuestoId = repuesto.RepuestoId;
            // Congela el precio de venta vigente al momento del consumo. Solo el
            // Administrador puede cobrar otro precio que el del inventario.
            linea.PrecioUnitario = esAdministrador
                ? dto.PrecioUnitario ?? repuesto.PrecioVenta
                : repuesto.PrecioVenta;
            nombreRepuesto = repuesto.Nombre;
        }
        else
        {
            // Cliente trae / compra externa: no toca inventario y lleva descripción libre.
            if (servicio is not null)
            {
                var errorParecido = await ValidarPiezaParecidaAsync(
                    servicio, dto.Descripcion!.Trim(), soloEscritasAMano: false, reemplazada?.OrdenRepuestoId, ct);
                if (errorParecido is not null) return errorParecido;

                var errorProcedencia = await ValidarOtraProcedenciaAsync(
                    servicio, dto.Descripcion!.Trim(), reemplazada?.OrdenRepuestoId, ct);
                if (errorProcedencia is not null) return errorProcedencia;
            }

            linea.Descripcion = dto.Descripcion!.Trim();
            // El que trae el cliente no se cobra; la compra externa va a su costo.
            linea.PrecioUnitario = dto.Origen == OrigenRepuesto.ClienteTrae
                ? 0m
                : dto.PrecioUnitario ?? 0m;
            nombreRepuesto = linea.Descripcion;
        }

        // Reemplazo: el stock del almacén se descuenta recién al cerrar la orden, así que
        // quitar la línea anterior no toca el inventario.
        if (reemplazada is not null)
        {
            var nombreAnterior = reemplazada.Origen == OrigenRepuesto.Inventario && reemplazada.RepuestoId is not null
                ? (await repuestos.GetByIdAsync(reemplazada.RepuestoId, ct))?.Nombre ?? reemplazada.RepuestoId
                : reemplazada.Descripcion;

            ordenes.QuitarRepuesto(reemplazada);

            await auditor.RegistrarAsync(
                usuarioId, AccionAuditoria.Editar, "Orden", ordenId,
                $"Reemplazó {reemplazada.Cantidad} × “{nombreAnterior}” ({Etiqueta(reemplazada.Origen)}) " +
                $"por {linea.Cantidad} × “{nombreRepuesto}” ({Etiqueta(linea.Origen)})" +
                (servicio is null ? "" : $" en “{NombreDe(servicio)}”") + $" de la orden {ordenId}.", ct);
        }

        await ordenes.AgregarRepuestoAsync(linea, ct);

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Crear, "Orden", ordenId,
            $"Agregó {linea.Cantidad} × “{nombreRepuesto}” ({Etiqueta(linea.Origen)}) a la orden {ordenId}" +
            (servicio is null ? "." : $" para “{NombreDe(servicio)}”."), ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Repuesto agregado a la orden.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> EditarRepuestoAsync(
        string ordenId, string ordenRepuestoId, EditarOrdenRepuestoDto dto, string usuarioId,
        bool esAdministrador, CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenParaTrabajoAsync(ordenId, ct)
            ?? await ValidarResponsableAsync(ordenId, usuarioId, esAdministrador, ct);
        if (validacion is not null) return validacion;

        var consumo = await ordenes.GetRepuestoAsync(ordenRepuestoId, ct);

        if (consumo is null || consumo.OrdenId != ordenId)
            return Result<OrdenDetalleResponseDto>.NoEncontrado(
                $"El repuesto {ordenRepuestoId} no pertenece a la orden {ordenId}.");

        var nombre = consumo.Descripcion;

        if (consumo.Origen == OrigenRepuesto.Inventario && consumo.RepuestoId is not null)
        {
            var repuesto = await repuestos.GetByIdAsync(consumo.RepuestoId, ct);
            nombre = repuesto?.Nombre ?? consumo.RepuestoId;

            // Regla de negocio 3: el stock debe alcanzar para la cantidad nueva.
            if (repuesto is not null && repuesto.StockActual < dto.Cantidad)
                return Result<OrdenDetalleResponseDto>.Conflicto(
                    $"Stock insuficiente de '{repuesto.Nombre}': " +
                    $"disponibles {repuesto.StockActual}, solicitados {dto.Cantidad}.");
        }

        var cantidadAntes = consumo.Cantidad;
        var precioAntes = consumo.PrecioUnitario;
        consumo.Cantidad = dto.Cantidad;

        // El precio lo corrige solo el Administrador; el que trae el cliente sigue sin cargo.
        if (esAdministrador && dto.PrecioUnitario is not null && consumo.Origen != OrigenRepuesto.ClienteTrae)
            consumo.PrecioUnitario = dto.PrecioUnitario.Value;

        var cambios = new List<string>();
        if (cantidadAntes != consumo.Cantidad) cambios.Add($"cantidad {cantidadAntes} → {consumo.Cantidad}");
        if (precioAntes != consumo.PrecioUnitario) cambios.Add($"precio Bs {precioAntes:N2} → Bs {consumo.PrecioUnitario:N2}");

        if (cambios.Count == 0)
            return await RecargarAsync(ordenId, "Sin cambios.", ct);

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Editar, "Orden", ordenId,
            $"Corrigió “{nombre}” en la orden {ordenId}: {string.Join(", ", cambios)}.", ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Repuesto actualizado.", ct);
    }

    public async Task<Result<OrdenDetalleResponseDto>> QuitarRepuestoAsync(
        string ordenId, string ordenRepuestoId, string usuarioId, bool esAdministrador,
        CancellationToken ct = default)
    {
        var validacion = await ValidarOrdenParaTrabajoAsync(ordenId, ct)
            ?? await ValidarResponsableAsync(ordenId, usuarioId, esAdministrador, ct);
        if (validacion is not null) return validacion;

        var consumo = await ordenes.GetRepuestoAsync(ordenRepuestoId, ct);

        if (consumo is null || consumo.OrdenId != ordenId)
            return Result<OrdenDetalleResponseDto>.NoEncontrado(
                $"El repuesto {ordenRepuestoId} no pertenece a la orden {ordenId}.");

        // Quitar el único repuesto de un servicio ya completado que lo requiere
        // dejaría justo la inconsistencia que la regla evita.
        if (consumo.OrdenServicioId is not null)
        {
            var servicio = await ordenes.GetServicioAsync(consumo.OrdenServicioId, ct);
            var esElUnico = !await ordenRepuestos.ExistsAsync(
                r => r.OrdenServicioId == consumo.OrdenServicioId
                     && r.OrdenRepuestoId != consumo.OrdenRepuestoId, ct);

            if (servicio is { RequiereRepuesto: true, Estado: EstadoServicioOrden.Completado } && esElUnico)
                return Result<OrdenDetalleResponseDto>.Conflicto(
                    $"Es el único repuesto registrado de “{NombreDe(servicio)}”, que ya está completado. " +
                    "Agregue primero el repuesto correcto y después quite este.");
        }

        var nombre = consumo.Descripcion
            ?? (consumo.RepuestoId is null ? null : (await repuestos.GetByIdAsync(consumo.RepuestoId, ct))?.Nombre)
            ?? ordenRepuestoId;

        // El stock aún no se descontó (eso ocurre al cerrar), así que no hay que devolverlo.
        ordenes.QuitarRepuesto(consumo);

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Eliminar, "Orden", ordenId,
            $"Quitó {consumo.Cantidad} × “{nombre}” de la orden {ordenId}.", ct);

        await ordenes.SaveChangesAsync(ct);

        return await RecargarAsync(ordenId, "Repuesto quitado de la orden.", ct);
    }

    // ==================================================================== APOYO

    /// <summary>
    /// Un trabajo se hace una vez: no admite una segunda línea de la misma
    /// categoría de repuesto (tres aceites en un solo "Cambio de aceite"), ni el
    /// mismo repuesto repetido. Si hace falta más cantidad se edita la línea que
    /// ya está; si era otro repuesto, se quita el anterior. No aplica a un
    /// repuesto sin categoría. Sin trabajo elegido se compara con toda la orden.
    /// Devuelve null si se puede.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarRepuestoRepetidoAsync(
        string ordenId, OrdenServicio? servicio, Repuesto repuesto, string? ignorarLineaId,
        CancellationToken ct)
    {
        // Con trabajo: sus líneas y las que quedaron sin trabajo. Sin trabajo
        // ("Para el trabajo" vacío): toda la orden, para que no sea una salida
        // por donde repetir lo que otro trabajo ya lleva. La línea que se está
        // reemplazando (ignorarLineaId) no cuenta: se quita en la misma operación.
        var servicioId = servicio?.OrdenServicioId;
        var lineas = (await ordenRepuestos.FindAsync(
                r => r.OrdenId == ordenId
                     && r.Origen == OrigenRepuesto.Inventario
                     && r.RepuestoId != null
                     && r.OrdenRepuestoId != ignorarLineaId
                     && (servicioId == null
                         || r.OrdenServicioId == servicioId
                         || r.OrdenServicioId == null), ct))
            .ToList();

        foreach (var linea in lineas)
        {
            var igual = linea.RepuestoId == repuesto.RepuestoId;
            Repuesto? previo = null;
            if (!igual && repuesto.CategoriaId is not null)
            {
                previo = await repuestos.FirstOrDefaultAsync(r => r.RepuestoId == linea.RepuestoId, ct);
                if (previo?.CategoriaId != repuesto.CategoriaId) continue;
            }
            else if (!igual) continue;

            var nombrePrevio = previo?.Nombre ?? repuesto.Nombre;
            var donde = servicio is null ? "La orden" : $"“{NombreDe(servicio)}”";
            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"{donde} ya lleva “{nombrePrevio}” ({linea.Cantidad}). " +
                (igual
                    ? "Si hace falta más cantidad, edite esa línea."
                    : "Si va a usar “" + repuesto.Nombre + "” en su lugar, reemplace esa línea."));
        }

        // Un trabajo que lleva UNA sola categoría (pastillas de freno) y ya trae la pieza del
        // cliente o comprada afuera: la del almacén sería la misma pieza dos veces.
        var categorias = servicio?.Servicio?.Categorias;
        if (servicio is not null && categorias is { Count: 1 }
            && repuesto.CategoriaId == categorias.First().CategoriaId)
        {
            var otra = (await ordenRepuestos.FindAsync(
                    r => r.OrdenServicioId == servicio.OrdenServicioId
                         && r.Origen != OrigenRepuesto.Inventario
                         && r.OrdenRepuestoId != ignorarLineaId, ct))
                .FirstOrDefault();

            if (otra is not null)
                return Result<OrdenDetalleResponseDto>.Conflicto(
                    $"“{NombreDe(servicio)}” ya lleva “{otra.Descripcion}” ({otra.Cantidad}), " +
                    $"{(otra.Origen == OrigenRepuesto.ClienteTrae ? "que trajo el cliente" : "comprado afuera")}. " +
                    $"Si va a usar “{repuesto.Nombre}” en su lugar, reemplace esa línea.");
        }

        return null;
    }

    private static readonly HashSet<string> PalabrasVacias =
        ["de", "del", "la", "el", "los", "las", "para", "y", "con", "un", "una", "en", "por"];

    /// <summary>Palabras del nombre de una pieza, sin tildes, mayúsculas ni palabras de relleno.</summary>
    private static HashSet<string> PalabrasDe(string nombre)
    {
        var sinTildes = new string(nombre.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                        != System.Globalization.UnicodeCategory.NonSpacingMark)
            .ToArray());

        return sinTildes.ToLowerInvariant()
            .Split([' ', '-', '/', ',', '.', '(', ')', '_'], StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Length > 1 && !PalabrasVacias.Contains(p))
            .ToHashSet();
    }

    /// <summary>
    /// Una pieza escrita a mano no puede repetir otra del mismo trabajo con solo cambiarle el
    /// nombre ("Caja manual para Changan" y "Caja manual para Changan Americana" son la misma
    /// caja): si las palabras de un nombre están todas en el otro, se pide editar o reemplazar
    /// la línea que ya está. Con soloEscritasAMano se compara solo con lo escrito a mano (al
    /// agregar algo del almacén); si no, con todo lo que lleva el trabajo.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarPiezaParecidaAsync(
        OrdenServicio servicio, string nombreNuevo, bool soloEscritasAMano, string? ignorarLineaId,
        CancellationToken ct)
    {
        var nuevas = PalabrasDe(nombreNuevo);
        if (nuevas.Count == 0) return null;

        var lineas = (await ordenRepuestos.FindAsync(
                r => r.OrdenServicioId == servicio.OrdenServicioId
                     && r.OrdenRepuestoId != ignorarLineaId, ct))
            .ToList();

        foreach (var linea in lineas)
        {
            string? nombrePrevio;
            if (linea.Origen == OrigenRepuesto.Inventario)
            {
                if (soloEscritasAMano) continue;
                nombrePrevio = (await repuestos.FirstOrDefaultAsync(r => r.RepuestoId == linea.RepuestoId, ct))?.Nombre;
            }
            else
            {
                nombrePrevio = linea.Descripcion;
            }

            if (string.IsNullOrWhiteSpace(nombrePrevio)) continue;
            var previas = PalabrasDe(nombrePrevio);
            if (previas.Count == 0 || !(previas.IsSubsetOf(nuevas) || nuevas.IsSubsetOf(previas))) continue;

            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"“{NombreDe(servicio)}” ya lleva “{nombrePrevio}” ({linea.Cantidad}), que se parece a “{nombreNuevo}”. " +
                "Si hace falta más cantidad, edite esa línea; si va a usar la otra pieza en su lugar, reemplace esa línea.");
        }

        return null;
    }

    /// <summary>
    /// Lo que trae el cliente o se compra afuera tampoco se suma a lo del almacén en un
    /// trabajo que lleva UNA sola categoría: sería la misma pieza dos veces. (Con varias
    /// categorías no se puede saber de cuál es la pieza escrita a mano, y no se controla.)
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarOtraProcedenciaAsync(
        OrdenServicio servicio, string descripcion, string? ignorarLineaId, CancellationToken ct)
    {
        var categorias = servicio.Servicio?.Categorias;
        if (categorias is not { Count: 1 }) return null;

        var categoriaId = categorias.First().CategoriaId;
        var lineas = (await ordenRepuestos.FindAsync(
                r => r.OrdenServicioId == servicio.OrdenServicioId
                     && r.Origen == OrigenRepuesto.Inventario
                     && r.RepuestoId != null
                     && r.OrdenRepuestoId != ignorarLineaId, ct))
            .ToList();

        foreach (var linea in lineas)
        {
            var previo = await repuestos.FirstOrDefaultAsync(r => r.RepuestoId == linea.RepuestoId, ct);
            if (previo?.CategoriaId != categoriaId) continue;

            return Result<OrdenDetalleResponseDto>.Conflicto(
                $"“{NombreDe(servicio)}” ya lleva “{previo.Nombre}” ({linea.Cantidad}), del almacén. " +
                $"Si va a usar “{descripcion}” en su lugar, reemplace esa línea.");
        }

        return null;
    }

    /// <summary>
    /// Un servicio con categorías (Cambio de bujías → Bujías) no admite un
    /// repuesto del inventario de otra categoría: el mecánico no puede, y el
    /// Administrador solo con motivo, que queda en auditoría. No se controla si
    /// el servicio no tiene categorías o el repuesto todavía no tiene una.
    /// Un trabajo de SOLO MANO DE OBRA no lleva repuestos: ninguno entra sin la
    /// excepción del Administrador (si el repuesto es de la categoría de otro
    /// trabajo de la orden, el aviso dice de cuál). Un trabajo fuera de catálogo
    /// que sí lleva repuestos no tiene categorías definidas y queda libre.
    /// Devuelve null si se puede registrar.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarCategoriaRepuestoAsync(
        string ordenId, OrdenServicio? servicio, Repuesto repuesto, string? motivoCategoria,
        string usuarioId, bool esAdministrador, CancellationToken ct)
    {
        if (servicio is null) return null;

        var categorias = servicio.Servicio?.Categorias.Select(c => c.Categoria).ToList() ?? [];

        string porQue;     // frase que explica por qué no corresponde
        string tipoRegistro;

        if (!servicio.RequiereRepuesto)
        {
            // Solo mano de obra (del catálogo o fuera de él): no lleva repuestos. Si el
            // repuesto es de la categoría de OTRO trabajo de la orden, se dice de cuál.
            var dueno = repuesto.CategoriaId is null
                ? null
                : (await ordenes.GetServiciosDeOrdenAsync(ordenId, ct)).FirstOrDefault(o =>
                    o.OrdenServicioId != servicio.OrdenServicioId
                    && o.Servicio is not null
                    && o.Servicio.Categorias.Any(c => c.CategoriaId == repuesto.CategoriaId));

            if (dueno is not null)
            {
                var lleva = dueno.Servicio!.Categorias.First(c => c.CategoriaId == repuesto.CategoriaId).Categoria.Nombre;
                porQue = $"“{repuesto.Nombre}” es de “{NombreDe(dueno)}”, que está en esta orden, " +
                         $"y “{NombreDe(servicio)}” es solo mano de obra";
                tipoRegistro = $"(solo mano de obra; la categoría {lleva} es de “{NombreDe(dueno)}”)";
            }
            else
            {
                porQue = $"“{NombreDe(servicio)}” es solo mano de obra y no lleva repuestos, " +
                         $"y “{repuesto.Nombre}” es un repuesto";
                tipoRegistro = "(solo mano de obra: no lleva repuestos)";
            }
        }
        else if (categorias.Count > 0 && repuesto.CategoriaId is not null)
        {
            if (categorias.Any(c => c.CategoriaId == repuesto.CategoriaId)) return null;

            var lleva = string.Join(", ", categorias.Select(c => c.Nombre).Order());
            porQue = $"“{repuesto.Nombre}” no es de la categoría que lleva “{NombreDe(servicio)}” ({lleva})";
            tipoRegistro = $"(lleva: {lleva})";
        }
        else
        {
            // Lleva repuestos pero sin categorías definidas (fuera de catálogo) o repuesto
            // sin categoría: no hay contra qué comparar.
            return null;
        }

        if (!esAdministrador)
            return Result<OrdenDetalleResponseDto>.Conflicto(
                porQue + ". Elija el repuesto correcto o regístrelo en el trabajo que corresponde. " +
                "Si de verdad hace falta, solo el Administrador puede registrarlo, con el motivo.");

        var motivo = motivoCategoria?.Trim();
        if (string.IsNullOrEmpty(motivo))
            return Result<OrdenDetalleResponseDto>.Conflicto(porQue + ". Para registrarlo igual, escriba el motivo.");

        await auditor.RegistrarAsync(
            usuarioId, AccionAuditoria.Excepcion, "Orden", ordenId,
            $"Registró “{repuesto.Nombre}” para “{NombreDe(servicio)}” {tipoRegistro} en la orden {ordenId}. " +
            $"Motivo: {motivo}", ct);

        return null;
    }

    /// <summary>
    /// El Administrador trabaja cualquier orden; el mecánico, solo las que tiene
    /// asignadas. Devuelve null si puede, o el error a retornar.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarResponsableAsync(
        string ordenId, string usuarioId, bool esAdministrador, CancellationToken ct)
    {
        if (esAdministrador) return null;

        var asignado = await ordenes.GetMecanicoAsignadoAsync(ordenId, usuarioId, ct);

        return asignado is null
            ? Result<OrdenDetalleResponseDto>.Fail(
                "Solo el mecánico asignado a esta orden o el Administrador pueden registrar cambios en ella.")
            : null;
    }

    private static string Etiqueta(EstadoOrden estado) => estado switch
    {
        EstadoOrden.EnProceso => "En proceso",
        _ => estado.ToString()
    };

    private static string Etiqueta(EstadoServicioOrden estado) => estado switch
    {
        EstadoServicioOrden.EnProceso => "En proceso",
        EstadoServicioOrden.Completado => "Completado",
        _ => "Pendiente"
    };

    private static string Etiqueta(OrigenRepuesto origen) => origen switch
    {
        OrigenRepuesto.ClienteTrae => "lo trajo el cliente",
        OrigenRepuesto.CompraExterna => "compra externa",
        _ => "del inventario"
    };

    /// <summary>
    /// Devuelve null si la orden existe y admite cambios; si no, el error a retornar.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarOrdenEditableAsync(
        string ordenId, CancellationToken ct)
    {
        var orden = await ordenes.FirstOrDefaultAsync(o => o.OrdenId == ordenId, ct);

        if (orden is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {ordenId}.");

        return EsEditable(orden.Estado)
            ? null
            : Result<OrdenDetalleResponseDto>.Fail(
                $"No se puede modificar el detalle de una orden en estado {orden.Estado}.");
    }

    /// <summary>
    /// Devuelve null si la orden existe y está En Proceso (única etapa en que se
    /// admite cargar o quitar servicios y repuestos); si no, el error a retornar.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarOrdenParaTrabajoAsync(
        string ordenId, CancellationToken ct)
    {
        var orden = await ordenes.FirstOrDefaultAsync(o => o.OrdenId == ordenId, ct);

        if (orden is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {ordenId}.");

        return EsEditableParaTrabajo(orden.Estado)
            ? null
            : Result<OrdenDetalleResponseDto>.Fail(
                orden.Estado == EstadoOrden.Abierta
                    ? "Primero debe iniciar el trabajo (pasar la orden a En Proceso) " +
                      "para poder cargar servicios y repuestos."
                    : $"No se puede modificar el detalle de una orden en estado {orden.Estado}.");
    }

    /// <summary>
    /// Igual que <see cref="ValidarOrdenEditableAsync"/> pero admitiendo también
    /// Finalizada, para poder registrar el avance de servicios ya cargados.
    /// </summary>
    private async Task<Result<OrdenDetalleResponseDto>?> ValidarAvanceServiciosAsync(
        string ordenId, CancellationToken ct)
    {
        var orden = await ordenes.FirstOrDefaultAsync(o => o.OrdenId == ordenId, ct);

        if (orden is null)
            return Result<OrdenDetalleResponseDto>.NoEncontrado($"No existe la orden {ordenId}.");

        return AdmiteAvanceDeServicios(orden.Estado)
            ? null
            : Result<OrdenDetalleResponseDto>.Fail(
                $"La orden está {orden.Estado}: ya no admite cambios en sus servicios.");
    }

    private async Task<Result<OrdenDetalleResponseDto>> RecargarAsync(
        string ordenId, string mensaje, CancellationToken ct)
    {
        var orden = await ordenes.GetDetalleAsync(ordenId, ct);
        return Result<OrdenDetalleResponseDto>.Ok(MapearDetalle(orden!), mensaje);
    }

    private static OrdenResponseDto MapearResumen(OrdenTrabajo o) => Rellenar(new OrdenResponseDto(), o);

    /// <summary>Del catálogo, su nombre de catálogo; suelto, su nombre libre.</summary>
    private static string NombreDe(OrdenServicio s) => s.Servicio?.Nombre ?? s.NombreLibre ?? s.OrdenServicioId;

    private static string NombreDe(Usuario? u) => u is null ? "otro mecánico" : $"{u.Nombre} {u.Apellido}".Trim();

    private static OrdenDetalleResponseDto MapearDetalle(OrdenTrabajo o)
    {
        var dto = Rellenar(new OrdenDetalleResponseDto(), o);

        dto.Servicios = [.. o.Servicios.Select(s => new OrdenServicioResponseDto
        {
            OrdenServicioId = s.OrdenServicioId,
            ServicioId = s.ServicioId,
            NombreServicio = NombreDe(s),
            MecanicoId = s.MecanicoId,
            NombreMecanico = s.Mecanico is null
                ? string.Empty
                : $"{s.Mecanico.Nombre} {s.Mecanico.Apellido}".Trim(),
            DiagnosticoId = s.DiagnosticoId,
            Descripcion = s.Descripcion,
            Precio = s.Precio,
            RequiereRepuesto = s.RequiereRepuesto,
            Categorias = s.Servicio is null
                ? []
                : [.. s.Servicio.Categorias
                    .OrderBy(c => c.Categoria.Nombre)
                    .Select(c => new CategoriaResumenDto { CategoriaId = c.CategoriaId, Nombre = c.Categoria.Nombre })],
            Estado = s.Estado
        })];

        dto.Repuestos = [.. o.Repuestos.Select(r => new OrdenRepuestoResponseDto
        {
            OrdenRepuestoId = r.OrdenRepuestoId,
            RepuestoId = r.RepuestoId,
            Origen = r.Origen,
            // Inventario muestra el nombre del catálogo; los demás, su descripción libre.
            NombreRepuesto = r.Repuesto?.Nombre ?? r.Descripcion ?? string.Empty,
            OrdenServicioId = r.OrdenServicioId,
            NombreServicio = r.OrdenServicioId is null
                ? null
                : o.Servicios.FirstOrDefault(s => s.OrdenServicioId == r.OrdenServicioId) is { } servicio
                    ? NombreDe(servicio)
                    : null,
            Cantidad = r.Cantidad,
            PrecioUnitario = r.PrecioUnitario,
            Subtotal = r.Cantidad * r.PrecioUnitario
        })];

        return dto;
    }

    private static T Rellenar<T>(T dto, OrdenTrabajo o) where T : OrdenResponseDto
    {
        dto.OrdenId = o.OrdenId;
        dto.VehiculoId = o.VehiculoId;
        dto.PlacaVehiculo = o.Vehiculo?.Placa ?? string.Empty;
        dto.DescripcionVehiculo = o.Vehiculo is null
            ? string.Empty
            : $"{o.Vehiculo.Marca} {o.Vehiculo.Modelo}".Trim();
        dto.ClienteId = o.ClienteId;
        dto.NombreCliente = o.Cliente is null
            ? string.Empty
            : $"{o.Cliente.Nombre} {o.Cliente.Apellido}".Trim();
        dto.AdministradorId = o.AdministradorId;
        dto.NombreAdministrador = o.Administrador is null
            ? string.Empty
            : $"{o.Administrador.Nombre} {o.Administrador.Apellido}".Trim();
        dto.DiagnosticoId = o.DiagnosticoId;
        dto.DescripcionFalla = o.Diagnostico?.DescripcionFalla;
        dto.ObservacionesTecnicasDiagnostico = o.Diagnostico?.ObservacionesTecnicas;
        dto.FechaCreacion = o.FechaCreacion;
        dto.FechaEstimada = o.FechaEstimada;
        dto.FechaCierre = o.FechaCierre;
        dto.Estado = o.Estado;
        dto.Observaciones = o.Observaciones;
        dto.TotalServicios = o.Servicios.Sum(s => s.Precio);
        dto.TotalRepuestos = o.Repuestos.Sum(r => r.Cantidad * r.PrecioUnitario);
        dto.CantidadMecanicos = o.Mecanicos.Count;
        dto.Mecanicos = [.. o.Mecanicos.Select(m => new OrdenMecanicoResponseDto
        {
            MecanicoId = m.MecanicoId,
            NombreMecanico = m.Mecanico is null
                ? string.Empty
                : $"{m.Mecanico.Nombre} {m.Mecanico.Apellido}".Trim(),
            FechaAsignacion = m.FechaAsignacion
        })];
        return dto;
    }

    // ------------------------------------------------- Escribir menos: sugerencias

    /// <summary>
    /// Nombres de servicios "fuera de catálogo" ya usados en cualquier orden:
    /// para no volver a escribir uno que ya se tipeó antes.
    /// </summary>
    public async Task<Result<IEnumerable<string>>> GetNombresServicioLibreAsync(
        CancellationToken ct = default)
    {
        var lista = await ordenServicios.FindAsync(s => s.NombreLibre != null, ct);
        return Result<IEnumerable<string>>.Ok(
            lista.Select(s => s.NombreLibre!).Distinct(StringComparer.OrdinalIgnoreCase)
                 .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Descripciones de repuestos "fuera de inventario" (cliente trae / compra
    /// externa) ya usadas en cualquier orden.
    /// </summary>
    public async Task<Result<IEnumerable<string>>> GetDescripcionesRepuestoLibreAsync(
        CancellationToken ct = default)
    {
        var lista = await ordenRepuestos.FindAsync(r => r.Descripcion != null, ct);
        return Result<IEnumerable<string>>.Ok(
            lista.Select(r => r.Descripcion!).Distinct(StringComparer.OrdinalIgnoreCase)
                 .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
    }
}
