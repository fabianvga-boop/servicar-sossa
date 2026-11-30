using ServicarSossa.Domain.Atributos;
namespace ServicarSossa.Domain.Entities;

/// <summary>Tabla <c>proveedores</c>. PK formato PRO-000.</summary>
public class Proveedor
{
    public string ProveedorId { get; set; } = string.Empty;  // PRO-001
    [EnMayusculas]
    public string Nombre { get; set; } = string.Empty;
    [EnMayusculas]
    public string? Contacto { get; set; }
    public string? Telefono { get; set; }
    public string? Email { get; set; }
    [EnMayusculas]
    public string? Direccion { get; set; }

    // Navegación
    public ICollection<Repuesto> Repuestos { get; set; } = [];
    public ICollection<Compra> Compras { get; set; } = [];
}
