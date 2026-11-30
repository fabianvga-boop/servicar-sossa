namespace ServicarSossa.Domain.Atributos;

/// <summary>
/// Marca un campo de texto que se guarda siempre en MAYÚSCULAS: nombres,
/// descripciones, observaciones y demás datos que escribe una persona.
/// La conversión la hace el contexto de datos al guardar
/// (<c>AppDbContext.SaveChanges</c>), así vale para cualquier pantalla o
/// servicio que modifique la entidad, sin repetirla en cada uno.
///
/// No se marcan el correo, el usuario y la contraseña (cambiarlos impediría
/// ingresar), los números de teléfono o documento, los estados y tipos que el
/// sistema usa como valores fijos, los nombres de archivo ni los textos que arma
/// el propio sistema, como los de la auditoría.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class EnMayusculasAttribute : Attribute;
