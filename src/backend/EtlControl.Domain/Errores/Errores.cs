namespace EtlControl.Domain.Errores;

/// <summary>Error de negocio o validación: se responde 400/422 con código y detalle.</summary>
public class ReglaException(string codigo, string mensaje, IReadOnlyList<string>? detalles = null, int estado = 422) : Exception(mensaje)
{
    public string Codigo { get; } = codigo;
    public IReadOnlyList<string> Detalles { get; } = detalles ?? [];
    public int Estado { get; } = estado;
}

/// <summary>Conflicto: clave duplicada o registro modificado por otro administrador (409).</summary>
public class ConflictoException(string codigo, string mensaje, string? campo = null) : Exception(mensaje)
{
    public string Codigo { get; } = codigo;
    public string? Campo { get; } = campo;
}

public class NoEncontradoException(string tabla, long id) : Exception($"No existe el registro {id} en {tabla}.")
{
    public string Tabla { get; } = tabla;
}
