using EtlControl.Application.Comun;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Ajustes;

public record PropuestaTipo(string Tipo, int Conexiones, IReadOnlyList<PropiedadObservada> Propiedades);
public record PropiedadObservada(string Nombre, int Conexiones, bool EnTodas);

/// <summary>"Proponer reglas desde los datos" (P-1): qué propiedades usan hoy las conexiones de cada tipo. No guarda nada.</summary>
public class InferenciaReglas(IControlDb db)
{
    public async Task<IReadOnlyList<PropuestaTipo>> ProponerAsync(CancellationToken ct)
    {
        var filas = await db.Conexiones.AsNoTracking()
            .Select(c => new { c.TipoConexion, c.IdConexion, Props = c.Propiedades.Select(p => p.NombrePropiedad).ToList() })
            .ToListAsync(ct);
        return filas.GroupBy(f => f.TipoConexion.ToUpperInvariant()).OrderBy(g => g.Key).Select(g =>
        {
            var n = g.Count();
            var props = g.SelectMany(f => f.Props.Select(p => p.Trim().ToLowerInvariant()).Distinct())
                .GroupBy(p => p).Select(p => new PropiedadObservada(p.Key, p.Count(), p.Count() == n))
                .OrderByDescending(p => p.Conexiones).ThenBy(p => p.Nombre).ToList();
            return new PropuestaTipo(g.Key, n, props);
        }).ToList();
    }
}
