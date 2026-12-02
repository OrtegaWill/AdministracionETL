namespace EtlControl.Domain.Diagnostico;

/// <summary>Los 5 estados del diagnóstico (documentacion/04 §4.1). Se serializan tal cual.</summary>
public static class Severidad
{
    public const string Correcto = "CORRECTO";
    public const string Advertencia = "ADVERTENCIA";
    public const string Pendiente = "PENDIENTE";
    public const string Error = "ERROR";
    public const string NoAplica = "NO_APLICA";

    /// <summary>Orden de gravedad para calcular el peor estado.</summary>
    public static int Peso(string s) => s switch { Error => 4, Advertencia => 3, Pendiente => 2, Correcto => 1, _ => 0 };

    public static string Peor(IEnumerable<Hallazgo> h) =>
        h.Select(x => x.Severidad).DefaultIfEmpty(Correcto).MaxBy(Peso) is { } p && Peso(p) > 0 ? p : Correcto;
}

/// <summary>Acción correctiva ("Solucionar"): a dónde llevar al usuario.</summary>
public record AccionCorrectiva(string Etiqueta, string Ruta);

/// <summary>Resultado de evaluar una regla: qué falta, en qué tabla, por qué y cómo resolverlo.</summary>
public record Hallazgo(string Regla, string Severidad, string Titulo, string Tabla, string PorQue,
    IReadOnlyList<string>? Alternativas = null, AccionCorrectiva? Accion = null);
