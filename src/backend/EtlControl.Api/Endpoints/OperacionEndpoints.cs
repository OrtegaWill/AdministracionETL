using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Application.Monitoreo;

namespace EtlControl.Api.Endpoints;

public static class OperacionEndpoints
{
    public static void MapOperacion(this IEndpointRouteBuilder app)
    {
        var m = app.MapGroup("/api/monitoreo").WithTags("Monitoreo");
        m.MapGet("ejecuciones", (MonitoreoService s, [AsParameters] ConsultaLista c, [AsParameters] FiltroMonitoreo f, CancellationToken ct) => s.EjecucionesAsync(c, f, ct));
        m.MapGet("detalles", (MonitoreoService s, [AsParameters] ConsultaLista c, [AsParameters] FiltroMonitoreo f, CancellationToken ct) => s.DetallesAsync(c, f, ct));
        m.MapGet("errores", (MonitoreoService s, [AsParameters] ConsultaLista c, [AsParameters] FiltroMonitoreo f, CancellationToken ct) => s.ErroresAsync(c, f, ct));
        m.MapGet("checkpoints", (MonitoreoService s, [AsParameters] ConsultaLista c, [AsParameters] FiltroMonitoreo f, bool? soloUltimos, CancellationToken ct) =>
            s.CheckpointsAsync(c, f, soloUltimos ?? false, ct));
        m.MapPut("checkpoints/{id:long}", (MonitoreoService s, long id, CheckpointEditar d, CancellationToken ct) => s.EditarCheckpointAsync(id, d, ct));
        m.MapGet("notificaciones", (MonitoreoService s, [AsParameters] ConsultaLista c, [AsParameters] FiltroMonitoreo f, CancellationToken ct) => s.NotificacionesAsync(c, f, ct));
        m.MapGet("ejecuciones/{id:long}/traza", (MonitoreoService s, long id, CancellationToken ct) => s.TrazaAsync(id, ct));
        m.MapGet("configuraciones/{id:long}/historial", (MonitoreoService s, long id, int? ultimas, CancellationToken ct) => s.HistorialAsync(id, ultimas ?? 20, ct));
        m.MapGet("bloqueos", (MonitoreoService s, [AsParameters] ConsultaLista c, [AsParameters] FiltroMonitoreo f, CancellationToken ct) => s.BloqueosAsync(c, f, ct));

        app.MapGet("/api/dashboard", (DashboardService s, CancellationToken ct) => s.ResumenAsync(ct)).WithTags("Dashboard");

        var a = app.MapGroup("/api/ajustes").WithTags("Ajustes");
        // Texto plano, sin enmascarar (decisión de Will).
        a.MapGet("conexion-bd", (IConexionBdStore s) => s.Actual);
        a.MapPost("conexion-bd/probar", (IVerificadorEsquema v, ConexionBd d, CancellationToken ct) => v.VerificarAsync(d, ct));
        a.MapPut("conexion-bd", async (IConexionBdStore s, IVerificadorEsquema v, IAuditoria aud, ConexionBd d, bool? forzar, CancellationToken ct) =>
        {
            var r = await v.VerificarAsync(d, ct);
            if (!r.Ok && forzar != true)
                return Results.UnprocessableEntity(r);
            s.Guardar(d);
            aud.Registrar("CAMBIAR_CONEXION_BD", "ajustes", $"{d.Usuario}@{d.Host}:{d.Puerto}/{d.Base}", r.Ok ? "OK" : "OK (health check con fallas)", d);
            return Results.Ok(r);
        });
        a.MapGet("reglas-tipo-conexion", (IReglasStore s) => Results.Text(s.ObtenerTexto(), "application/json"));
        a.MapPut("reglas-tipo-conexion", async (IReglasStore s, IAuditoria aud, HttpRequest req) =>
        {
            using var sr = new StreamReader(req.Body);
            var json = await sr.ReadToEndAsync();
            s.Guardar(json);
            aud.Registrar("EDITAR_REGLAS", "ajustes", "reglas-tipo-conexion.json", datos: System.Text.Json.JsonDocument.Parse(json).RootElement);
            return Results.Text(s.ObtenerTexto(), "application/json");
        });
        a.MapGet("reglas-tipo-conexion/inferir", (InferenciaReglas s, CancellationToken ct) => s.ProponerAsync(ct));

        app.MapGet("/api/bitacora", (IAuditoria aud, DateOnly? desde, DateOnly? hasta, string? operador, string? accion, int? max) =>
            aud.Leer(desde, hasta, operador, accion, Math.Clamp(max ?? 500, 1, 5000))).WithTags("Ajustes");

        app.MapGet("/api/salud", async (IConexionBdStore s, IVerificadorEsquema v, CancellationToken ct) =>
        {
            var r = await v.VerificarAsync(s.Actual, ct);
            return Results.Json(new { r.Ok, r.Puntos, r.Version, Base = $"{s.Actual.Host}:{s.Actual.Puerto}/{s.Actual.Base}" });
        }).WithTags("Ajustes");
    }
}
