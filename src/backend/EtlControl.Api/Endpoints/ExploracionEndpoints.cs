using EtlControl.Application.Exploracion;

namespace EtlControl.Api.Endpoints;

/// <summary>
/// Módulo de Exploración ETL. Los fallos de la BD secundaria no son errores HTTP: se responden con 200 y
/// { ok: false, error: { codigo, etapa, revisarParametros… } } para que la pantalla guíe la corrección.
/// </summary>
public static class ExploracionEndpoints
{
    public static void MapExploracion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/exploracion").WithTags("Exploración ETL");
        g.MapGet("configuraciones/{id:long}", (ExploracionService s, long id, CancellationToken ct) => s.ContextoAsync(id, ct));
        g.MapPut("configuraciones/{id:long}/query", (ExploracionService s, long id, GuardarQuery d, CancellationToken ct) => s.GuardarQueryAsync(id, d, ct));
        g.MapPost("conexiones/{id:long}/probar", (ExploracionService s, long id, CancellationToken ct) => s.ProbarAsync(id, ct));
        g.MapPost("conexiones/{id:long}/consulta", (ExploracionService s, long id, SolicitudConsulta d, CancellationToken ct) => s.EjecutarAsync(id, d, ct));
        g.MapGet("conexiones/{id:long}/esquemas", (ExploracionService s, long id, CancellationToken ct) => s.EsquemasAsync(id, ct));
        g.MapGet("conexiones/{id:long}/tablas", (ExploracionService s, long id, string? esquema, CancellationToken ct) => s.TablasAsync(id, esquema, ct));
        g.MapGet("conexiones/{id:long}/ddl", (ExploracionService s, long id, string esquema, string tabla, CancellationToken ct) => s.DdlAsync(id, esquema, tabla, ct));
    }
}
