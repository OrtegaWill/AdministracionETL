using EtlControl.Domain.Entidades;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace EtlControl.Application.Comun;

/// <summary>Acceso al esquema control. Lo implementa Infrastructure (EF Core + Npgsql).</summary>
public interface IControlDb
{
    DbSet<Conexion> Conexiones { get; }
    DbSet<ConexionPropiedad> Propiedades { get; }
    DbSet<Proceso> Procesos { get; }
    DbSet<ProcesoCorreo> Correos { get; }
    DbSet<Configuracion> Configuraciones { get; }
    DbSet<ConfiguracionProcedure> Procedimientos { get; }
    DbSet<Ejecucion> Ejecuciones { get; }
    DbSet<EjecucionDetalle> Detalles { get; }
    DbSet<EtlError> Errores { get; }
    DbSet<Checkpoint> Checkpoints { get; }
    DbSet<Notificacion> Notificaciones { get; }
    DbSet<BloqueoLog> Bloqueos { get; }
    DatabaseFacade Database { get; }
    /// <summary>Guarda y traduce errores de PostgreSQL (23505, 23503, 23514, concurrencia) a excepciones de dominio.</summary>
    Task<int> GuardarAsync(CancellationToken ct = default);
    /// <summary>Fija el token de concurrencia (xmin) esperado por el cliente.</summary>
    void EsperarVersion<T>(T entidad, uint version) where T : class;
    /// <summary>Marca una entidad nueva para INSERT (motor de replicación genérico).</summary>
    void Agregar(object entidad);
}

/// <summary>Quién opera (D1): nombre declarado en la UI + IP. No hay autenticación.</summary>
public interface IOperadorActual
{
    string Nombre { get; }
    string Ip { get; }
}

/// <summary>Bitácora de auditoría en archivo (W7).</summary>
public interface IAuditoria
{
    void Registrar(string accion, string tabla, string detalle, string resultado = "OK", object? datos = null);
    IReadOnlyList<RegistroBitacora> Leer(DateOnly? desde, DateOnly? hasta, string? operador, string? accion, int max = 500);
}

public record RegistroBitacora(DateTimeOffset Fecha, string Operador, string Ip, string Accion, string Tabla, string Detalle, string Resultado, string? Datos);

public record Pagina<T>(IReadOnlyList<T> Items, int Total, int NumeroPagina, int Tamano);

public record ConsultaLista(int Pagina = 1, int Tamano = 25, string? Buscar = null, string? Orden = null, bool Desc = false)
{
    public int Saltar => Math.Max(0, (Math.Max(1, Pagina) - 1) * TamanoSeguro);
    public int TamanoSeguro => Math.Clamp(Tamano, 1, 1000);
}

public static class Paginacion
{
    public static async Task<Pagina<T>> PaginarAsync<T>(this IQueryable<T> q, ConsultaLista c, CancellationToken ct)
    {
        var total = await q.CountAsync(ct);
        var items = await q.Skip(c.Saltar).Take(c.TamanoSeguro).ToListAsync(ct);
        return new Pagina<T>(items, total, Math.Max(1, c.Pagina), c.TamanoSeguro);
    }
}
