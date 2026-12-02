using EtlControl.Application.Comun;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Monitoreo;

// Tablas operativas: solo lectura. La única escritura es valor_delta del checkpoint más reciente (D5).

public record EjecucionDto(long IdEjecucion, Guid IdCorrida, long IdProceso, string? ClaveProceso, DateTime FechaInicio, DateTime? FechaFin,
    string Estado, string? UsuarioEjecucion, string? HostEjecucion, string? Observaciones, int NumDetalles, int NumErrores);

public record DetalleDto(long IdEjecucionDetalle, long IdEjecucion, long IdConfiguracion, string? ClaveEntidad, DateTime FechaInicio, DateTime? FechaFin,
    string Estado, long? RegistrosLeidos, long? RegistrosInsertados, long? RegistrosActualizados, long? RegistrosOmitidos, long? RegistrosError,
    long? RegistrosSinCambios, long? FilasAfectadas, double? DuracionMin, string? CodigoError, string? Mensaje, string TipoDetalle);

public record ErrorDto(long IdError, long IdEjecucionDetalle, long? IdEjecucion, string? ClaveEntidad, DateTime FechaError, string? OrigenError,
    string? CodigoError, string? MensajeError, string? DetalleError);

public record CheckpointDto(long IdCheckpoint, long IdConfiguracion, string? ClaveEntidad, long IdEjecucion, string? ValorDelta,
    DateTime FechaActualizacion, uint Version, bool EsUltimo);

public record NotificacionDto(long IdNotificacion, long IdEjecucion, string TipoNotificacion, string Estado, string? Destinatarios, string? Asunto,
    DateTime FechaCreacion, DateTime? FechaEnvio, string? MensajeError);

public record BloqueoDto(long IdBloqueo, string? IdCorrida, string? TablaDestino, string? Operacion, DateTimeOffset FechaDeteccion, int? PidBloqueado,
    int? PidBloqueador, string? UsuarioBloqueador, string? AplicacionBloqueadora, string? IpBloqueador, string? EstadoBloqueador,
    DateTimeOffset? InicioTransaccion, string? TiempoTransaccion, string? ConsultaBloqueada, string? ConsultaBloqueadora, string? WaitEventType, string? WaitEvent);

/// <summary>Edición del checkpoint (D5): se exige escribir la clave de la entidad como segunda confirmación.</summary>
public record CheckpointEditar(string? ValorDelta, uint Version, string Confirmacion);

public record FiltroMonitoreo(long? IdProceso = null, long? IdEjecucion = null, long? IdConfiguracion = null, string? Estado = null,
    DateTime? Desde = null, DateTime? Hasta = null, string? IdCorrida = null);

/// <summary>Todo lo que dejó una corrida (documentacion/03: L1, L2, L4, R8, R9 y L6 por id_corrida).</summary>
public record TrazaEjecucion(EjecucionDto Ejecucion, IReadOnlyList<DetalleDto> Detalles, IReadOnlyList<ErrorDto> Errores,
    IReadOnlyList<CheckpointDto> Checkpoints, IReadOnlyList<NotificacionDto> Notificaciones, IReadOnlyList<BloqueoDto> Bloqueos);

/// <summary>Historial operativo de una configuración (L3 y L5): últimas corridas, totales y checkpoints.</summary>
public record HistorialConfiguracion(long IdConfiguracion, string ClaveEntidad, int Corridas, int CorridasOk, int CorridasError,
    DateTime? UltimaCorrida, string? UltimoEstado, double? DuracionPromedio, long? RegistrosUltima,
    IReadOnlyList<DetalleDto> Detalles, IReadOnlyList<CheckpointDto> Checkpoints, int Errores);

public class MonitoreoService(IControlDb db, IAuditoria auditoria)
{
    public async Task<Pagina<EjecucionDto>> EjecucionesAsync(ConsultaLista c, FiltroMonitoreo f, CancellationToken ct)
    {
        var q = db.Ejecuciones.AsNoTracking().AsQueryable();
        if (f.IdProceso.HasValue) q = q.Where(x => x.IdProceso == f.IdProceso);
        if (f.IdEjecucion.HasValue) q = q.Where(x => x.IdEjecucion == f.IdEjecucion);
        if (!string.IsNullOrWhiteSpace(f.IdCorrida))
            q = Guid.TryParse(f.IdCorrida.Trim(), out var g) ? q.Where(x => x.IdCorrida == g) : q.Where(x => false);
        if (!string.IsNullOrWhiteSpace(f.Estado)) q = q.Where(x => x.Estado == f.Estado);
        if (f.Desde.HasValue) q = q.Where(x => x.FechaInicio >= f.Desde);
        if (f.Hasta.HasValue) q = q.Where(x => x.FechaInicio < f.Hasta);
        // etl_ejecucion → etl_proceso es relación lógica (L1): se resuelve con subconsulta, puede quedar null.
        return await q.OrderByDescending(x => x.FechaInicio).Select(x => new EjecucionDto(
                x.IdEjecucion, x.IdCorrida, x.IdProceso,
                db.Procesos.Where(p => p.IdProceso == x.IdProceso).Select(p => p.ClaveProceso).FirstOrDefault(),
                x.FechaInicio, x.FechaFin, x.Estado, x.UsuarioEjecucion, x.HostEjecucion, x.Observaciones,
                db.Detalles.Count(d => d.IdEjecucion == x.IdEjecucion),
                db.Errores.Count(e => db.Detalles.Any(d => d.IdEjecucionDetalle == e.IdEjecucionDetalle && d.IdEjecucion == x.IdEjecucion))))
            .PaginarAsync(c, ct);
    }

    public async Task<Pagina<DetalleDto>> DetallesAsync(ConsultaLista c, FiltroMonitoreo f, CancellationToken ct)
    {
        var q = db.Detalles.AsNoTracking().AsQueryable();
        if (f.IdProceso.HasValue) q = q.Where(x => db.Ejecuciones.Any(e => e.IdEjecucion == x.IdEjecucion && e.IdProceso == f.IdProceso));
        if (f.IdEjecucion.HasValue) q = q.Where(x => x.IdEjecucion == f.IdEjecucion);
        if (f.IdConfiguracion.HasValue) q = q.Where(x => x.IdConfiguracion == f.IdConfiguracion);
        if (!string.IsNullOrWhiteSpace(f.Estado)) q = q.Where(x => x.Estado == f.Estado);
        if (f.Desde.HasValue) q = q.Where(x => x.FechaInicio >= f.Desde);
        if (f.Hasta.HasValue) q = q.Where(x => x.FechaInicio < f.Hasta);
        return await q.OrderByDescending(x => x.FechaInicio).Select(x => new DetalleDto(
                x.IdEjecucionDetalle, x.IdEjecucion, x.IdConfiguracion,
                db.Configuraciones.Where(k => k.IdConfiguracion == x.IdConfiguracion).Select(k => k.ClaveEntidad).FirstOrDefault(),
                x.FechaInicio, x.FechaFin, x.Estado, x.RegistrosLeidos, x.RegistrosInsertados, x.RegistrosActualizados, x.RegistrosOmitidos,
                x.RegistrosError, x.RegistrosSinCambios, x.FilasAfectadas, x.DuracionMin, x.CodigoError, x.Mensaje, x.TipoDetalle))
            .PaginarAsync(c, ct);
    }

    public async Task<Pagina<ErrorDto>> ErroresAsync(ConsultaLista c, FiltroMonitoreo f, CancellationToken ct)
    {
        var q = from e in db.Errores.AsNoTracking()
                join d in db.Detalles on e.IdEjecucionDetalle equals d.IdEjecucionDetalle into dj
                from d in dj.DefaultIfEmpty()
                select new { e, d };
        if (f.IdProceso.HasValue) q = q.Where(x => x.d != null && db.Ejecuciones.Any(j => j.IdEjecucion == x.d.IdEjecucion && j.IdProceso == f.IdProceso));
        if (f.IdEjecucion.HasValue) q = q.Where(x => x.d != null && x.d.IdEjecucion == f.IdEjecucion);
        if (f.IdConfiguracion.HasValue) q = q.Where(x => x.d != null && x.d.IdConfiguracion == f.IdConfiguracion);
        if (f.Desde.HasValue) q = q.Where(x => x.e.FechaError >= f.Desde);
        if (f.Hasta.HasValue) q = q.Where(x => x.e.FechaError < f.Hasta);
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.e.MensajeError ?? "", b) || EF.Functions.ILike(x.e.CodigoError ?? "", b));
        }
        return await q.OrderByDescending(x => x.e.FechaError).Select(x => new ErrorDto(
                x.e.IdError, x.e.IdEjecucionDetalle, x.d == null ? null : x.d.IdEjecucion,
                x.d == null ? null : db.Configuraciones.Where(k => k.IdConfiguracion == x.d.IdConfiguracion).Select(k => k.ClaveEntidad).FirstOrDefault(),
                x.e.FechaError, x.e.OrigenError, x.e.CodigoError, x.e.MensajeError, x.e.DetalleError))
            .PaginarAsync(c, ct);
    }

    private IQueryable<Checkpoint> Ultimos(IQueryable<Checkpoint> q) =>
        q.Where(x => !db.Checkpoints.Any(o => o.IdConfiguracion == x.IdConfiguracion
            && (o.FechaActualizacion > x.FechaActualizacion || (o.FechaActualizacion == x.FechaActualizacion && o.IdCheckpoint > x.IdCheckpoint))));

    private IQueryable<CheckpointDto> Proyectar(IQueryable<Checkpoint> q) =>
        q.Select(x => new CheckpointDto(
            x.IdCheckpoint, x.IdConfiguracion,
            db.Configuraciones.Where(k => k.IdConfiguracion == x.IdConfiguracion).Select(k => k.ClaveEntidad).FirstOrDefault(),
            x.IdEjecucion, x.ValorDelta, x.FechaActualizacion, x.Version,
            !db.Checkpoints.Any(o => o.IdConfiguracion == x.IdConfiguracion
                && (o.FechaActualizacion > x.FechaActualizacion || (o.FechaActualizacion == x.FechaActualizacion && o.IdCheckpoint > x.IdCheckpoint)))));

    public async Task<Pagina<CheckpointDto>> CheckpointsAsync(ConsultaLista c, FiltroMonitoreo f, bool soloUltimos, CancellationToken ct)
    {
        var q = db.Checkpoints.AsNoTracking().AsQueryable();
        if (f.IdConfiguracion.HasValue) q = q.Where(x => x.IdConfiguracion == f.IdConfiguracion);
        if (f.IdEjecucion.HasValue) q = q.Where(x => x.IdEjecucion == f.IdEjecucion);
        if (soloUltimos) q = Ultimos(q);
        return await Proyectar(q.OrderByDescending(x => x.FechaActualizacion).ThenByDescending(x => x.IdCheckpoint)).PaginarAsync(c, ct);
    }

    private Task<CheckpointDto?> CheckpointAsync(long id, CancellationToken ct) =>
        Proyectar(db.Checkpoints.AsNoTracking().Where(x => x.IdCheckpoint == id)).FirstOrDefaultAsync(ct);

    /// <summary>D5: solo el checkpoint más reciente de una configuración, con confirmación (clave de la entidad) y registro en log.</summary>
    public async Task<CheckpointDto> EditarCheckpointAsync(long id, CheckpointEditar d, CancellationToken ct)
    {
        var actual = await CheckpointAsync(id, ct) ?? throw new NoEncontradoException("etl_checkpoint", id);
        if (!actual.EsUltimo)
            throw new ReglaException("CHECKPOINT_NO_ES_ULTIMO", "Solo se puede editar el checkpoint más reciente de la configuración.");
        if (!string.Equals(d.Confirmacion?.Trim(), actual.ClaveEntidad, StringComparison.Ordinal))
            throw new ReglaException("CONFIRMACION_INVALIDA", $"Para confirmar escribe exactamente la clave de la entidad ({actual.ClaveEntidad}).");
        if (d.ValorDelta is { Length: > 1000 })
            throw new ReglaException("VALOR_DELTA_LARGO", "valor_delta admite hasta 1000 caracteres.");
        var e = await db.Checkpoints.FirstAsync(x => x.IdCheckpoint == id, ct);
        db.EsperarVersion(e, d.Version);
        var antes = e.ValorDelta;
        e.ValorDelta = d.ValorDelta;
        await db.GuardarAsync(ct);
        auditoria.Registrar("EDITAR_CHECKPOINT", "etl_checkpoint", $"{actual.ClaveEntidad} (checkpoint {id}): '{antes}' → '{d.ValorDelta}'",
            datos: new { antes, despues = d.ValorDelta, actual.IdConfiguracion, actual.IdEjecucion });
        return (await CheckpointAsync(id, ct))!;
    }

    public async Task<Pagina<NotificacionDto>> NotificacionesAsync(ConsultaLista c, FiltroMonitoreo f, CancellationToken ct)
    {
        var q = db.Notificaciones.AsNoTracking().AsQueryable();
        if (f.IdProceso.HasValue) q = q.Where(x => db.Ejecuciones.Any(e => e.IdEjecucion == x.IdEjecucion && e.IdProceso == f.IdProceso));
        if (f.IdEjecucion.HasValue) q = q.Where(x => x.IdEjecucion == f.IdEjecucion);
        if (!string.IsNullOrWhiteSpace(f.Estado)) q = q.Where(x => x.Estado == f.Estado);
        if (f.Desde.HasValue) q = q.Where(x => x.FechaCreacion >= f.Desde);
        if (f.Hasta.HasValue) q = q.Where(x => x.FechaCreacion < f.Hasta);
        return await q.OrderByDescending(x => x.FechaCreacion).Select(x => new NotificacionDto(
            x.IdNotificacion, x.IdEjecucion, x.TipoNotificacion, x.Estado, x.Destinatarios, x.Asunto, x.FechaCreacion, x.FechaEnvio, x.MensajeError))
            .PaginarAsync(c, ct);
    }

    public async Task<Pagina<BloqueoDto>> BloqueosAsync(ConsultaLista c, FiltroMonitoreo f, CancellationToken ct)
    {
        var q = db.Bloqueos.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(f.IdCorrida)) { var corrida = f.IdCorrida.Trim(); q = q.Where(x => x.IdCorrida == corrida); }
        if (f.Desde.HasValue) { var d = new DateTimeOffset(DateTime.SpecifyKind(f.Desde.Value, DateTimeKind.Utc)); q = q.Where(x => x.FechaDeteccion >= d); }
        if (f.Hasta.HasValue) { var h = new DateTimeOffset(DateTime.SpecifyKind(f.Hasta.Value, DateTimeKind.Utc)); q = q.Where(x => x.FechaDeteccion < h); }
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.TablaDestino ?? "", b) || EF.Functions.ILike(x.IdCorrida ?? "", b));
        }
        var pagina = await q.OrderByDescending(x => x.FechaDeteccion).PaginarAsync(c, ct);
        var items = pagina.Items.Select(x => new BloqueoDto(x.IdBloqueo, x.IdCorrida, x.TablaDestino, x.Operacion, x.FechaDeteccion, x.PidBloqueado,
            x.PidBloqueador, x.UsuarioBloqueador, x.AplicacionBloqueadora, x.IpBloqueador?.ToString(), x.EstadoBloqueador, x.InicioTransaccion,
            x.TiempoTransaccion?.ToString(), x.ConsultaBloqueada, x.ConsultaBloqueadora, x.WaitEventType, x.WaitEvent)).ToList();
        return new Pagina<BloqueoDto>(items, pagina.Total, pagina.NumeroPagina, pagina.Tamano);
    }

    private static readonly ConsultaLista Todo = new(1, 1000);

    /// <summary>Trazabilidad de una corrida: ejecución → detalles → errores, checkpoints, notificaciones y bloqueos (por id_corrida).</summary>
    public async Task<TrazaEjecucion> TrazaAsync(long idEjecucion, CancellationToken ct)
    {
        var f = new FiltroMonitoreo(IdEjecucion: idEjecucion);
        var ej = (await EjecucionesAsync(new ConsultaLista(1, 1), f, ct)).Items.FirstOrDefault()
            ?? throw new NoEncontradoException("etl_ejecucion", idEjecucion);
        return new TrazaEjecucion(ej,
            (await DetallesAsync(Todo, f, ct)).Items,
            (await ErroresAsync(Todo, f, ct)).Items,
            (await CheckpointsAsync(Todo, f, false, ct)).Items,
            (await NotificacionesAsync(Todo, f, ct)).Items,
            (await BloqueosAsync(Todo, new FiltroMonitoreo(IdCorrida: ej.IdCorrida.ToString()), ct)).Items);
    }

    public async Task<HistorialConfiguracion> HistorialAsync(long idConfiguracion, int ultimas, CancellationToken ct)
    {
        var clave = await db.Configuraciones.Where(c => c.IdConfiguracion == idConfiguracion).Select(c => c.ClaveEntidad).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("etl_configuracion", idConfiguracion);
        var q = db.Detalles.AsNoTracking().Where(d => d.IdConfiguracion == idConfiguracion);
        var totales = await q.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(), Ok = g.Count(d => d.Estado == "OK"), Error = g.Count(d => d.Estado == "ERROR"), Duracion = g.Average(d => d.DuracionMin),
        }).FirstOrDefaultAsync(ct);
        var f = new FiltroMonitoreo(IdConfiguracion: idConfiguracion);
        var detalles = (await DetallesAsync(new ConsultaLista(1, Math.Clamp(ultimas, 1, 200)), f, ct)).Items;
        var errores = (await ErroresAsync(new ConsultaLista(1, 1), f, ct)).Total;
        var checkpoints = (await CheckpointsAsync(new ConsultaLista(1, 20), f, false, ct)).Items;
        var ultima = detalles.FirstOrDefault();
        return new HistorialConfiguracion(idConfiguracion, clave, totales?.Total ?? 0, totales?.Ok ?? 0, totales?.Error ?? 0,
            ultima?.FechaInicio, ultima?.Estado, totales?.Duracion, ultima?.RegistrosLeidos, detalles, checkpoints, errores);
    }
}
