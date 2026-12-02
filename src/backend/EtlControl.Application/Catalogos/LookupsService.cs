using EtlControl.Application.Comun;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Catalogos;

/// <summary>Opción para selectores con búsqueda (nunca IDs a mano): clave, nombre, tipo y estado.</summary>
public record OpcionLookup(long Id, string Clave, string Nombre, string? Tipo, bool Activo, long? IdPadre = null);

public class LookupsService(IControlDb db)
{
    public async Task<IReadOnlyList<OpcionLookup>> BuscarAsync(string recurso, string? buscar, long? idPadre, int max, CancellationToken ct)
    {
        var b = string.IsNullOrWhiteSpace(buscar) ? null : $"%{buscar.Trim()}%";
        max = Math.Clamp(max, 1, 1000);
        return recurso.ToLowerInvariant() switch
        {
            "conexiones" => await db.Conexiones.AsNoTracking()
                .Where(x => b == null || EF.Functions.ILike(x.ClaveConexion, b) || EF.Functions.ILike(x.Nombre, b))
                .OrderBy(x => x.ClaveConexion).Take(max)
                .Select(x => new OpcionLookup(x.IdConexion, x.ClaveConexion, x.Nombre, x.TipoConexion, x.Activo, null)).ToListAsync(ct),
            "procesos" => await db.Procesos.AsNoTracking()
                .Where(x => b == null || EF.Functions.ILike(x.ClaveProceso, b) || EF.Functions.ILike(x.Nombre, b))
                .OrderBy(x => x.ClaveProceso).Take(max)
                .Select(x => new OpcionLookup(x.IdProceso, x.ClaveProceso, x.Nombre, null, x.Activo, null)).ToListAsync(ct),
            "configuraciones" => await db.Configuraciones.AsNoTracking()
                .Where(x => idPadre == null || x.IdProceso == idPadre)
                .Where(x => b == null || EF.Functions.ILike(x.ClaveEntidad, b) || EF.Functions.ILike(x.ObjetoDestino, b))
                .OrderBy(x => x.ClaveEntidad).Take(max)
                .Select(x => new OpcionLookup(x.IdConfiguracion, x.ClaveEntidad, x.ObjetoDestino, x.TipoCarga, x.Activo, x.IdProceso)).ToListAsync(ct),
            _ => throw new Domain.Errores.ReglaException("RECURSO_DESCONOCIDO", $"No hay lookup para '{recurso}'.", estado: 404),
        };
    }
}
