using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Diagnostico;

/// <summary>
/// Copia en memoria de las 6 tablas de configuración (son pequeñas) más las reglas JSON.
/// El diagnóstico se evalúa sobre ella; el motor de replicación le agrega filas propuestas (ids negativos)
/// para diagnosticar un plan antes de guardarlo.
/// </summary>
public class Instantanea
{
    public List<Conexion> Conexiones { get; init; } = [];
    public List<ConexionPropiedad> Propiedades { get; init; } = [];
    public List<Proceso> Procesos { get; init; } = [];
    public List<ProcesoCorreo> Correos { get; init; } = [];
    public List<Configuracion> Configuraciones { get; init; } = [];
    public List<ConfiguracionProcedure> Procedimientos { get; init; } = [];
    public required ReglasTipoConexion Reglas { get; init; }

    public Conexion? Conexion(long id) => Conexiones.FirstOrDefault(x => x.IdConexion == id);
    public Proceso? Proceso(long id) => Procesos.FirstOrDefault(x => x.IdProceso == id);
    public Configuracion? Configuracion(long id) => Configuraciones.FirstOrDefault(x => x.IdConfiguracion == id);
    public IEnumerable<ConexionPropiedad> PropiedadesDe(long idConexion) => Propiedades.Where(x => x.IdConexion == idConexion);
    public IEnumerable<ProcesoCorreo> CorreosDe(long idProceso) => Correos.Where(x => x.IdProceso == idProceso);
    public IEnumerable<Configuracion> ConfiguracionesDe(long idProceso) => Configuraciones.Where(x => x.IdProceso == idProceso).OrderBy(x => x.OrdenEjecucion);
    public IEnumerable<ConfiguracionProcedure> ProcedimientosDe(long idConfiguracion) => Procedimientos.Where(x => x.IdConfiguracion == idConfiguracion).OrderBy(x => x.OrdenEjecucion);

    public ReglasTipo? ReglaTipo(string tipo) =>
        Reglas.Tipos.FirstOrDefault(t => string.Equals(t.Key, tipo, StringComparison.OrdinalIgnoreCase)).Value;

    public bool EsSensible(string nombrePropiedad) =>
        Reglas.Sensibles.Any(s => string.Equals(s, nombrePropiedad.Trim(), StringComparison.OrdinalIgnoreCase));

    public static async Task<Instantanea> CargarAsync(IControlDb db, IReglasStore reglas, CancellationToken ct) => new()
    {
        Conexiones = await db.Conexiones.AsNoTracking().ToListAsync(ct),
        Propiedades = await db.Propiedades.AsNoTracking().ToListAsync(ct),
        Procesos = await db.Procesos.AsNoTracking().ToListAsync(ct),
        Correos = await db.Correos.AsNoTracking().ToListAsync(ct),
        Configuraciones = await db.Configuraciones.AsNoTracking().ToListAsync(ct),
        Procedimientos = await db.Procedimientos.AsNoTracking().ToListAsync(ct),
        Reglas = reglas.Obtener(),
    };
}

/// <summary>Contexto de una regla de conexión. Rol: "origen", "destino", "procedimiento" o "la conexión".</summary>
public record ContextoConexion(Instantanea I, Conexion Conexion, string Rol)
{
    public IReadOnlyList<ConexionPropiedad> Propiedades { get; } = I.PropiedadesDe(Conexion.IdConexion).ToList();
    public ReglasTipo? Regla { get; } = I.ReglaTipo(Conexion.TipoConexion);
    public string? Ruta => Conexion.IdConexion > 0 ? $"/catalogos/conexiones/{Conexion.IdConexion}" : null;
}

public record ContextoProceso(Instantanea I, Proceso Proceso)
{
    public IReadOnlyList<ProcesoCorreo> Correos { get; } = I.CorreosDe(Proceso.IdProceso).ToList();
    public string? Ruta => Proceso.IdProceso > 0 ? $"/catalogos/procesos/{Proceso.IdProceso}" : null;
}

public record ContextoConfiguracion(Instantanea I, Configuracion Cfg)
{
    public IReadOnlyList<ConfiguracionProcedure> Procedimientos { get; } = I.ProcedimientosDe(Cfg.IdConfiguracion).ToList();
    public string? Ruta => Cfg.IdConfiguracion > 0 ? $"/configuracion/configuraciones/{Cfg.IdConfiguracion}" : null;
    public bool EsIncremental => Cfg.TipoCarga is "DELTA" or "INCREMENTAL";
}

/// <summary>Una regla del catálogo (documentacion/04). Agregar una regla = agregar una clase; se registran por DI.</summary>
public interface IRegla<in TContexto>
{
    IEnumerable<Domain.Diagnostico.Hallazgo> Evaluar(TContexto ctx);
}
