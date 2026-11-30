using ServicarSossa.Domain.Atributos;
using ServicarSossa.Domain.Enums;

namespace ServicarSossa.Domain.Entities;

/// <summary>Tabla <c>vehiculos</c>. PK formato VEH-000.</summary>
public class Vehiculo
{
    public string VehiculoId { get; set; } = string.Empty;   // VEH-001
    public string ClienteId { get; set; } = string.Empty;
    public PaisPlaca PaisPlaca { get; set; } = PaisPlaca.Bolivia;
    public string Placa { get; set; } = string.Empty;        // UNIQUE
    [EnMayusculas]
    public string Marca { get; set; } = string.Empty;
    [EnMayusculas]
    public string Modelo { get; set; } = string.Empty;
    public short? Anio { get; set; }
    [EnMayusculas]
    public string? Color { get; set; }
    [EnMayusculas]
    public string? NumMotor { get; set; }
    [EnMayusculas]
    public string? NumChasis { get; set; }
    public int? Kilometraje { get; set; } = 0;
    public DateTime FechaRegistro { get; set; } = DateTime.UtcNow;

    // Navegación
    public Cliente Cliente { get; set; } = null!;
    public ICollection<Diagnostico> Diagnosticos { get; set; } = [];
    public ICollection<OrdenTrabajo> OrdenesTrabajo { get; set; } = [];
    public ICollection<VehiculoFoto> Fotos { get; set; } = [];
}
