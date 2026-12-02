using System.Globalization;
using System.Reflection;
using System.Text.Json;
using EtlControl.Domain.Dependencias;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Replicacion;

namespace EtlControl.Application.Replicacion;

/// <summary>
/// Lee y escribe columnas de las entidades por su nombre en la BD (snake_case → PascalCase).
/// Así el motor de replicación y el comparador son genéricos: no hay código distinto por tabla.
/// </summary>
public static class Columnas
{
    public static readonly IReadOnlyDictionary<string, Type> Entidades = new Dictionary<string, Type>
    {
        [EsquemaControl.Conexion] = typeof(Conexion),
        [EsquemaControl.Propiedad] = typeof(ConexionPropiedad),
        [EsquemaControl.Proceso] = typeof(Proceso),
        [EsquemaControl.Correo] = typeof(ProcesoCorreo),
        [EsquemaControl.Configuracion] = typeof(Configuracion),
        [EsquemaControl.Procedimiento] = typeof(ConfiguracionProcedure),
    };

    public static string Propiedad(string columna) =>
        string.Concat(columna.Split('_').Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));

    private static PropertyInfo? Info(Type t, string columna) => t.GetProperty(Propiedad(columna));

    public static object? Leer(object entidad, string columna) => Info(entidad.GetType(), columna)?.GetValue(entidad);

    /// <summary>Valor como texto, tal como se muestra y se edita en el plan.</summary>
    public static string? Texto(object? v) => v switch
    {
        null => null,
        bool b => b ? "true" : "false",
        DateTimeOffset d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    /// <summary>Convierte el texto del plan al tipo de la columna. Devuelve el error si no se puede.</summary>
    public static (object? Valor, string? Error) Convertir(ColumnaReplicable c, string? texto)
    {
        var t = texto?.Trim();
        if (string.IsNullOrEmpty(t)) return (c.Tipo == TipoDato.Texto && c.Obligatoria ? "" : null, null);
        switch (c.Tipo)
        {
            case TipoDato.Entero:
                return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? (i, null) : (null, "Debe ser un número entero");
            case TipoDato.Id:
                return long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? (l, null) : (null, "Identificador inválido");
            case TipoDato.Booleano:
                return t.ToLowerInvariant() switch { "true" or "1" or "si" or "sí" => (true, null), "false" or "0" or "no" => (false, null), _ => (null, "Debe ser true o false") };
            case TipoDato.Json:
                try
                {
                    using var d = JsonDocument.Parse(t);
                    return d.RootElement.ValueKind == JsonValueKind.Object ? (t, null) : (null, "Debe ser un objeto JSON (SP-005)");
                }
                catch (JsonException ex) { return (null, "JSON inválido: " + ex.Message); }
            default:
                return (texto, null);
        }
    }

    public static void Escribir(object entidad, string columna, object? valor)
    {
        var p = Info(entidad.GetType(), columna) ?? throw new InvalidOperationException($"{entidad.GetType().Name} no tiene {columna}");
        var destino = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        p.SetValue(entidad, valor is null ? null : Convert.ChangeType(valor, destino, CultureInfo.InvariantCulture));
    }
}
