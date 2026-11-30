using ServicarSossa.Domain.Atributos;
using ServicarSossa.Domain.Enums;

namespace ServicarSossa.Domain.Entities;

/// <summary>Tabla <c>usuarios</c>. PK formato USU-000.</summary>
public class Usuario
{
    public string UsuarioId { get; set; } = string.Empty;    // USU-001
    [EnMayusculas]
    public string Nombre { get; set; } = string.Empty;
    [EnMayusculas]
    public string Apellido { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;        // UNIQUE
    public string Username { get; set; } = string.Empty;     // UNIQUE
    public string PasswordHash { get; set; } = string.Empty; // BCrypt
    public string RolId { get; set; } = string.Empty;
    public string? Telefono { get; set; }
    public EstadoUsuario Estado { get; set; } = EstadoUsuario.Activo;
    public DateTime FechaRegistro { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Nombre físico de la foto de perfil en disco (opcional). Una sola por
    /// usuario: al subir una nueva se reemplaza la anterior.
    /// </summary>
    public string? NombreArchivoFoto { get; set; }

    // Navegación
    public Rol Rol { get; set; } = null!;
    public ICollection<Diagnostico> Diagnosticos { get; set; } = [];
    public ICollection<OrdenTrabajo> OrdenesAdministradas { get; set; } = [];
    public ICollection<OrdenMecanico> OrdenesAsignadas { get; set; } = [];
    public ICollection<OrdenServicio> ServiciosEjecutados { get; set; } = [];
    public ICollection<Compra> Compras { get; set; } = [];
    public ICollection<Comision> Comisiones { get; set; } = [];
    public ComisionConfig? ComisionConfig { get; set; }
    public ICollection<ReporteGenerado> ReportesGenerados { get; set; } = [];
}
