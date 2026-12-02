using EtlControl.Application.Comun;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Monitoreo;

public record Conteo(int Total, int Activos);
public record EstadoConteo(string Estado, int Total);
public record ResumenDashboard(Conteo Conexiones, Conteo Procesos, Conteo Configuraciones, Conteo Procedimientos,
    int EjecucionesHoy, IReadOnlyList<EstadoConteo> EjecucionesPorEstado7Dias, int Errores7Dias, int NotificacionesPendientes,
    int NotificacionesConError, int Bloqueos7Dias, IReadOnlyList<EjecucionDto> UltimasEjecuciones);

public class DashboardService(IControlDb db, MonitoreoService monitoreo)
{
    public async Task<ResumenDashboard> ResumenAsync(CancellationToken ct)
    {
        var hoy = DateTime.Today;
        var hace7 = hoy.AddDays(-7);
        var hace7Tz = new DateTimeOffset(hace7.ToUniversalTime(), TimeSpan.Zero);
        var porEstado = await db.Ejecuciones.Where(x => x.FechaInicio >= hace7).GroupBy(x => x.Estado)
            .Select(g => new EstadoConteo(g.Key, g.Count())).ToListAsync(ct);
        var ultimas = await monitoreo.EjecucionesAsync(new ConsultaLista(1, 8), new FiltroMonitoreo(), ct);
        return new ResumenDashboard(
            new Conteo(await db.Conexiones.CountAsync(ct), await db.Conexiones.CountAsync(x => x.Activo, ct)),
            new Conteo(await db.Procesos.CountAsync(ct), await db.Procesos.CountAsync(x => x.Activo, ct)),
            new Conteo(await db.Configuraciones.CountAsync(ct), await db.Configuraciones.CountAsync(x => x.Activo, ct)),
            new Conteo(await db.Procedimientos.CountAsync(ct), await db.Procedimientos.CountAsync(x => x.Activo, ct)),
            await db.Ejecuciones.CountAsync(x => x.FechaInicio >= hoy, ct),
            porEstado,
            await db.Errores.CountAsync(x => x.FechaError >= hace7, ct),
            await db.Notificaciones.CountAsync(x => x.Estado == "PENDIENTE", ct),
            await db.Notificaciones.CountAsync(x => x.Estado == "ERROR", ct),
            await db.Bloqueos.CountAsync(x => x.FechaDeteccion >= hace7Tz, ct),
            ultimas.Items);
    }
}
