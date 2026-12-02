using EtlControl.Application.Asistente;
using EtlControl.Application.Comparador;
using EtlControl.Application.Dependencias;
using EtlControl.Application.Diagnostico;
using EtlControl.Application.Replicacion;

namespace EtlControl.Api.Endpoints;

/// <summary>Fase 4: diagnóstico, dependencias, replicación y comparador.</summary>
public static class InteligenciaEndpoints
{
    public static void MapInteligencia(this IEndpointRouteBuilder app)
    {
        var d = app.MapGroup("/api/diagnostico").WithTags("Diagnóstico");
        d.MapGet("global", (DiagnosticoService s, CancellationToken ct) => s.GlobalAsync(ct));
        d.MapGet("configuraciones/{id:long}", (DiagnosticoService s, long id, CancellationToken ct) => s.ConfiguracionAsync(id, ct));
        d.MapGet("procesos/{id:long}", (DiagnosticoService s, long id, CancellationToken ct) => s.ProcesoAsync(id, ct));
        d.MapGet("conexiones/{id:long}", (DiagnosticoService s, long id, CancellationToken ct) => s.ConexionAsync(id, ct));

        var g = app.MapGroup("/api/dependencias").WithTags("Dependencias");
        g.MapGet("esquema", () => GrafoService.Esquema());
        g.MapGet("grafo", (GrafoService s, string tipo, long id, CancellationToken ct) => s.GrafoAsync(tipo, id, ct));

        var r = app.MapGroup("/api/replicacion").WithTags("Replicación");
        r.MapGet("alcances", () => MotorReplicacion.Alcances);
        r.MapPost("plan", (MotorReplicacion m, SolicitudPlan sp, CancellationToken ct) => m.GenerarPlanAsync(sp, ct));
        r.MapPost("validar", (MotorReplicacion m, PlanReplicacion p, CancellationToken ct) => m.ValidarAsync(p, ct));
        r.MapPost("ejecutar", (MotorReplicacion m, PlanReplicacion p, CancellationToken ct) => m.EjecutarAsync(p, ct));

        var w = app.MapGroup("/api/asistente").WithTags("Asistente");
        w.MapPost("validar", (AsistenteService s, SolicitudAsistente sa, CancellationToken ct) => s.ValidarAsync(sa, ct));
        w.MapPost("ejecutar", (AsistenteService s, SolicitudAsistente sa, CancellationToken ct) => s.EjecutarAsync(sa, ct));

        app.MapGet("/api/comparador", (ComparadorService s, string tabla, long idA, long idB, CancellationToken ct) => s.CompararAsync(tabla, idA, idB, ct))
            .WithTags("Comparador");
    }
}
