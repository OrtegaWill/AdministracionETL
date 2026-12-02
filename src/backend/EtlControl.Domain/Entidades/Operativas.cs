namespace EtlControl.Domain.Entidades;

// Tablas operativas: las escribe el motor ETL. La app solo las consulta
// (salvo etl_checkpoint.valor_delta, edición controlada, decisión D5).

public class Ejecucion
{
    public long IdEjecucion { get; set; }
    public Guid IdCorrida { get; set; }
    public long IdProceso { get; set; }
    public DateTime FechaInicio { get; set; }
    public DateTime? FechaFin { get; set; }
    public string Estado { get; set; } = "";
    public string? UsuarioEjecucion { get; set; }
    public string? HostEjecucion { get; set; }
    public string? Observaciones { get; set; }
}

public class EjecucionDetalle
{
    public long IdEjecucionDetalle { get; set; }
    public long IdEjecucion { get; set; }
    public long IdConfiguracion { get; set; }
    public DateTime FechaInicio { get; set; }
    public DateTime? FechaFin { get; set; }
    public string Estado { get; set; } = "";
    public long? RegistrosLeidos { get; set; }
    public long? RegistrosInsertados { get; set; }
    public long? RegistrosActualizados { get; set; }
    public long? RegistrosOmitidos { get; set; }
    public long? RegistrosError { get; set; }
    public string? CodigoError { get; set; }
    public string? Mensaje { get; set; }
    public long? RegistrosSinCambios { get; set; }
    public long? FilasAfectadas { get; set; }
    /// <summary>El SP sp_sync_tabla guarda milisegundos aunque el nombre diga minutos (I-7).</summary>
    public double? DuracionMin { get; set; }
    public string TipoDetalle { get; set; } = "EXTRACCION";
}

public class EtlError
{
    public long IdError { get; set; }
    public long IdEjecucionDetalle { get; set; }
    public DateTime FechaError { get; set; }
    public string? OrigenError { get; set; }
    public string? CodigoError { get; set; }
    public string? MensajeError { get; set; }
    public string? DetalleError { get; set; }
}

public class Checkpoint
{
    public long IdCheckpoint { get; set; }
    public long IdConfiguracion { get; set; }
    public long IdEjecucion { get; set; }
    public string? ValorDelta { get; set; }
    public DateTime FechaActualizacion { get; set; }
    public uint Version { get; set; }
}

public class Notificacion
{
    public long IdNotificacion { get; set; }
    public long IdEjecucion { get; set; }
    public string TipoNotificacion { get; set; } = "EMAIL";
    public string Estado { get; set; } = "PENDIENTE";
    public string? Destinatarios { get; set; }
    public string? Asunto { get; set; }
    public DateTime FechaCreacion { get; set; }
    public DateTime? FechaEnvio { get; set; }
    public string? MensajeError { get; set; }
}

public class BloqueoLog
{
    public long IdBloqueo { get; set; }
    public string? IdCorrida { get; set; }
    public string? TablaDestino { get; set; }
    public string? Operacion { get; set; }
    public DateTimeOffset FechaDeteccion { get; set; }
    public int? PidBloqueado { get; set; }
    public int? PidBloqueador { get; set; }
    public string? UsuarioBloqueador { get; set; }
    public string? AplicacionBloqueadora { get; set; }
    public System.Net.IPAddress? IpBloqueador { get; set; }
    public string? EstadoBloqueador { get; set; }
    public DateTimeOffset? InicioTransaccion { get; set; }
    public TimeSpan? TiempoTransaccion { get; set; }
    public string? ConsultaBloqueada { get; set; }
    public string? ConsultaBloqueadora { get; set; }
    public string? WaitEventType { get; set; }
    public string? WaitEvent { get; set; }
}
