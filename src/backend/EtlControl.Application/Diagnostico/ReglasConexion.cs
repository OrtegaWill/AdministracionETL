using System.Text.RegularExpressions;
using EtlControl.Domain.Diagnostico;
using static EtlControl.Domain.Diagnostico.Severidad;

namespace EtlControl.Application.Diagnostico;

// Reglas de conexiones y propiedades (documentacion/04 §4.2 y §4.3).

internal static class Acc
{
    public static AccionCorrectiva? A(string etiqueta, string? ruta) => ruta is null ? null : new AccionCorrectiva(etiqueta, ruta);
}

/// <summary>
/// CNX-002: la conexión debe estar activa para que la use una configuración. Vista sola (rol "la conexión"),
/// una conexión inactiva es solo advertencia: no rompe nada hasta que una configuración activa la use.
/// </summary>
public class ReglaConexionActiva : IRegla<ContextoConexion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConexion c)
    {
        var cx = c.Conexion;
        var sola = c.Rol.StartsWith("la conexión", StringComparison.Ordinal);
        yield return cx.Activo
            ? new("CNX-002", Correcto, $"Conexión de {c.Rol} {cx.ClaveConexion} activa", "etl_conexion", "El motor solo puede usar conexiones activas.")
            : sola
                ? new("CNX-002", Advertencia, $"La conexión {cx.ClaveConexion} está inactiva", "etl_conexion",
                    "Ninguna configuración activa podrá usarla hasta activarla.", ["Activar la conexión"], Acc.A("Abrir conexión", c.Ruta))
                : new("CNX-002", Error, $"La conexión de {c.Rol} {cx.ClaveConexion} está inactiva", "etl_conexion",
                    "Una configuración activa no puede usar una conexión inactiva.",
                    ["Activar la conexión", "Seleccionar otra conexión del mismo tipo", "Replicar la conexión"], Acc.A("Abrir conexión", c.Ruta));
    }
}

/// <summary>CNX-005: el tipo está en el JSON de reglas.</summary>
public class ReglaTipoConocido : IRegla<ContextoConexion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConexion c)
    {
        if (c.Regla is null)
            yield return new("CNX-005", Advertencia, $"Tipo {c.Conexion.TipoConexion} sin reglas en el JSON", "config",
                "No se pueden verificar sus propiedades requeridas.", Accion: new("Editar reglas", "/ajustes"));
    }
}

/// <summary>PROP-001..007: propiedades requeridas por tipo (con alias), vacías, duplicadas, desconocidas y con formato.</summary>
public class ReglaPropiedades : IRegla<ContextoConexion>
{
    private static readonly Regex Entero = new(@"^\d+$", RegexOptions.Compiled);

    public IEnumerable<Hallazgo> Evaluar(ContextoConexion c)
    {
        var cx = c.Conexion;
        var props = c.Propiedades;
        var r = c.Regla;
        const string T = "etl_conexion_propiedad";
        var h = new List<Hallazgo>();

        if (props.Count == 0)
        {
            h.Add(new("PROP-001", r is { Requeridas.Length: > 0 } ? Error : Advertencia, $"{cx.ClaveConexion} no tiene propiedades", T,
                $"El tipo {cx.TipoConexion} necesita parámetros de conexión.",
                ["Capturar las propiedades requeridas", "Copiarlas de otra conexión del mismo tipo"], Acc.A("Agregar propiedades", c.Ruta)));
            return h;
        }

        var conocidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (r is not null)
        {
            foreach (var req in r.Requeridas)
            {
                var nombres = new[] { req.Nombre }.Concat(req.Alias ?? []).ToArray();
                foreach (var n in nombres) conocidas.Add(n);
                var p = props.FirstOrDefault(x => nombres.Contains(x.NombrePropiedad.Trim(), StringComparer.OrdinalIgnoreCase));
                var origen = r.Origen == "DOC" ? "documentada" : "propuesta, pendiente de confirmar";
                if (p is null)
                    h.Add(new("PROP-002", r.Origen == "DOC" ? Error : Advertencia, $"Falta la propiedad \"{req.Nombre}\" en {cx.ClaveConexion}", T,
                        $"Es requerida para {cx.TipoConexion} (regla {origen}).", Accion: Acc.A("Agregar propiedad", c.Ruta)));
                else if (string.IsNullOrWhiteSpace(p.ValorPropiedad))
                    h.Add(new("PROP-003", Error, $"\"{p.NombrePropiedad}\" está vacía en {cx.ClaveConexion}", T,
                        "Una propiedad requerida sin valor deja la conexión inutilizable.", Accion: Acc.A("Editar propiedad", c.Ruta)));
                else if (req.Formato == "entero" && !Entero.IsMatch(p.ValorPropiedad.Trim()))
                    h.Add(new("PROP-007", Advertencia, $"\"{p.NombrePropiedad}\" no es numérico en {cx.ClaveConexion}", T, "Se esperaba un número entero."));
                if (p is not null && !string.Equals(p.NombrePropiedad.Trim(), req.Nombre, StringComparison.OrdinalIgnoreCase))
                    h.Add(new("PROP-002", Correcto, $"\"{p.NombrePropiedad}\" se acepta como alias de \"{req.Nombre}\"", T,
                        "La documentación usa ambos nombres (inconsistencia I-8)."));
            }
            foreach (var o in r.Opcionales) conocidas.Add(o);
            foreach (var p in props.Where(x => !conocidas.Contains(x.NombrePropiedad.Trim())))
                h.Add(new("PROP-006", Advertencia, $"Propiedad \"{p.NombrePropiedad}\" no reconocida para {cx.TipoConexion}", T,
                    "Puede ser un error de escritura o una propiedad que falta en el JSON de reglas."));
        }

        foreach (var p in props.Where(x => string.IsNullOrWhiteSpace(x.ValorPropiedad) && !EsRequerida(r, x.NombrePropiedad)))
            h.Add(new("PROP-005", Advertencia, $"\"{p.NombrePropiedad}\" está vacía en {cx.ClaveConexion}", T, "Una propiedad sin valor no aporta nada al motor."));

        foreach (var g in props.GroupBy(x => x.NombrePropiedad.Trim().ToLowerInvariant()).Where(g => g.Count() > 1))
            h.Add(new("PROP-004", Advertencia, $"Propiedad \"{g.Key}\" duplicada en {cx.ClaveConexion}", T,
                "La BD lo permite, pero el motor podría tomar cualquiera de los dos valores.", Accion: Acc.A("Revisar propiedades", c.Ruta)));

        if (r is not null && !h.Any(x => x.Regla.StartsWith("PROP") && x.Severidad is Error or Advertencia))
            h.Add(new("PROP-002", Correcto, $"Propiedades de {cx.ClaveConexion} completas", T, $"Cumple las requeridas para {cx.TipoConexion}."));
        return h;
    }

    private static bool EsRequerida(Ajustes.ReglasTipo? r, string nombre) =>
        r?.Requeridas.Any(q => new[] { q.Nombre }.Concat(q.Alias ?? []).Contains(nombre.Trim(), StringComparer.OrdinalIgnoreCase)) ?? false;
}
