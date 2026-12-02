using EtlControl.Application.Catalogos;
using EtlControl.Application.Comun;

namespace EtlControl.Api.Endpoints;

public static class CatalogosEndpoints
{
    public static void MapCatalogos(this IEndpointRouteBuilder app)
    {
        // ---------- Conexiones y propiedades ----------
        var cx = app.MapGroup("/api/conexiones").WithTags("Conexiones");
        cx.MapGet("", (ConexionesService s, [AsParameters] ConsultaLista c, string? tipo, bool? activo, CancellationToken ct) => s.ListarAsync(c, tipo, activo, ct));
        cx.MapGet("{id:long}", (ConexionesService s, long id, CancellationToken ct) => s.ObtenerAsync(id, ct));
        cx.MapPost("", async (ConexionesService s, ConexionGuardar d, CancellationToken ct) => Results.Created($"/api/conexiones", await s.CrearAsync(d, ct)));
        cx.MapPut("{id:long}", (ConexionesService s, long id, ConexionGuardar d, CancellationToken ct) => s.ActualizarAsync(id, d, ct));
        cx.MapPatch("{id:long}/activo", (ConexionesService s, long id, CambioActivo d, CancellationToken ct) => s.CambiarActivoAsync(id, d, ct));
        cx.MapGet("{id:long}/impacto", (ConexionesService s, long id, CancellationToken ct) => s.ImpactoAsync(id, ct));
        cx.MapDelete("{id:long}", async (ConexionesService s, long id, bool? incluirPropiedades, CancellationToken ct) =>
        { await s.EliminarAsync(id, incluirPropiedades ?? false, ct); return Results.NoContent(); });
        cx.MapGet("{id:long}/propiedades", (ConexionesService s, long id, CancellationToken ct) => s.ListarPropiedadesAsync(new ConsultaLista(1, 1000), id, ct));
        cx.MapPost("{id:long}/propiedades", (ConexionesService s, long id, PropiedadGuardar d, CancellationToken ct) => s.CrearPropiedadAsync(id, d, ct));

        var pr = app.MapGroup("/api/propiedades").WithTags("Conexiones");
        pr.MapGet("", (ConexionesService s, [AsParameters] ConsultaLista c, long? idConexion, CancellationToken ct) => s.ListarPropiedadesAsync(c, idConexion, ct));
        pr.MapPut("{id:long}", (ConexionesService s, long id, PropiedadGuardar d, CancellationToken ct) => s.ActualizarPropiedadAsync(id, d, ct));
        pr.MapDelete("{id:long}", async (ConexionesService s, long id, CancellationToken ct) => { await s.EliminarPropiedadAsync(id, ct); return Results.NoContent(); });

        // ---------- Procesos y correos ----------
        var pc = app.MapGroup("/api/procesos").WithTags("Procesos");
        pc.MapGet("", (ProcesosService s, [AsParameters] ConsultaLista c, bool? activo, CancellationToken ct) => s.ListarAsync(c, activo, ct));
        pc.MapGet("{id:long}", (ProcesosService s, long id, CancellationToken ct) => s.ObtenerAsync(id, ct));
        pc.MapPost("", async (ProcesosService s, ProcesoGuardar d, CancellationToken ct) => Results.Created("/api/procesos", await s.CrearAsync(d, ct)));
        pc.MapPut("{id:long}", (ProcesosService s, long id, ProcesoGuardar d, CancellationToken ct) => s.ActualizarAsync(id, d, ct));
        pc.MapPatch("{id:long}/activo", (ProcesosService s, long id, CambioActivo d, CancellationToken ct) => s.CambiarActivoAsync(id, d, ct));
        pc.MapGet("{id:long}/impacto", (ProcesosService s, long id, CancellationToken ct) => s.ImpactoAsync(id, ct));
        pc.MapDelete("{id:long}", async (ProcesosService s, long id, CancellationToken ct) => { await s.EliminarAsync(id, ct); return Results.NoContent(); });
        pc.MapGet("{id:long}/correos", (ProcesosService s, long id, CancellationToken ct) => s.ListarCorreosAsync(new ConsultaLista(1, 1000), id, ct));
        pc.MapPost("{id:long}/correos", (ProcesosService s, long id, CorreoGuardar d, CancellationToken ct) => s.CrearCorreoAsync(id, d, ct));

        var co = app.MapGroup("/api/correos").WithTags("Procesos");
        co.MapGet("", (ProcesosService s, [AsParameters] ConsultaLista c, long? idProceso, CancellationToken ct) => s.ListarCorreosAsync(c, idProceso, ct));
        co.MapPut("{id:long}", (ProcesosService s, long id, CorreoGuardar d, CancellationToken ct) => s.ActualizarCorreoAsync(id, d, ct));
        co.MapDelete("{id:long}", async (ProcesosService s, long id, CancellationToken ct) => { await s.EliminarCorreoAsync(id, ct); return Results.NoContent(); });

        // ---------- Configuraciones y procedimientos ----------
        var cf = app.MapGroup("/api/configuraciones").WithTags("Configuraciones");
        cf.MapGet("", (ConfiguracionesService s, [AsParameters] ConsultaLista c, long? idProceso, long? idConexion, string? tipoCarga, bool? activo, CancellationToken ct) =>
            s.ListarAsync(c, idProceso, idConexion, tipoCarga, activo, ct));
        cf.MapGet("{id:long}", (ConfiguracionesService s, long id, CancellationToken ct) => s.ObtenerAsync(id, ct));
        cf.MapPost("", async (ConfiguracionesService s, ConfiguracionGuardar d, CancellationToken ct) => Results.Created("/api/configuraciones", await s.CrearAsync(d, ct)));
        cf.MapPut("{id:long}", (ConfiguracionesService s, long id, ConfiguracionGuardar d, CancellationToken ct) => s.ActualizarAsync(id, d, ct));
        cf.MapPatch("{id:long}/activo", (ConfiguracionesService s, long id, CambioActivo d, CancellationToken ct) => s.CambiarActivoAsync(id, d, ct));
        cf.MapGet("{id:long}/impacto", (ConfiguracionesService s, long id, CancellationToken ct) => s.ImpactoAsync(id, ct));
        cf.MapDelete("{id:long}", async (ConfiguracionesService s, long id, bool? confirmarProcedimientos, CancellationToken ct) =>
        { await s.EliminarAsync(id, confirmarProcedimientos ?? false, ct); return Results.NoContent(); });
        cf.MapGet("{id:long}/procedimientos", (ConfiguracionesService s, long id, CancellationToken ct) => s.ListarProcedimientosAsync(new ConsultaLista(1, 1000), id, ct));
        cf.MapPost("{id:long}/procedimientos", (ConfiguracionesService s, long id, ProcedimientoGuardar d, CancellationToken ct) => s.CrearProcedimientoAsync(id, d, ct));

        var sp = app.MapGroup("/api/procedimientos").WithTags("Configuraciones");
        sp.MapGet("", (ConfiguracionesService s, [AsParameters] ConsultaLista c, long? idConfiguracion, CancellationToken ct) => s.ListarProcedimientosAsync(c, idConfiguracion, ct));
        sp.MapGet("{id:long}", (ConfiguracionesService s, long id, CancellationToken ct) => s.ObtenerProcedimientoAsync(id, ct));
        sp.MapPut("{id:long}", (ConfiguracionesService s, long id, ProcedimientoGuardar d, CancellationToken ct) => s.ActualizarProcedimientoAsync(id, d, ct));
        sp.MapPatch("{id:long}/activo", (ConfiguracionesService s, long id, CambioActivo d, CancellationToken ct) => s.CambiarActivoProcedimientoAsync(id, d, ct));
        sp.MapDelete("{id:long}", async (ConfiguracionesService s, long id, CancellationToken ct) => { await s.EliminarProcedimientoAsync(id, ct); return Results.NoContent(); });

        app.MapGet("/api/lookups/{recurso}", (LookupsService s, string recurso, string? buscar, long? idPadre, int? max, CancellationToken ct) =>
            s.BuscarAsync(recurso, buscar, idPadre, max ?? 50, ct)).WithTags("Lookups");
    }
}
