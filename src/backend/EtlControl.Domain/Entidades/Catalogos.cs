namespace EtlControl.Domain.Entidades;

// Entidades que reflejan el esquema control (ddl_control.sql). Las columnas de auditoría
// las llena PostgreSQL (DEFAULT y trigger trg_auditoria_modificacion); la app nunca las escribe.
// Version mapea la columna de sistema xmin (concurrencia optimista sin columnas nuevas).

public class Conexion
{
    public long IdConexion { get; set; }
    public string ClaveConexion { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string TipoConexion { get; set; } = "";
    public bool Activo { get; set; } = true;
    public string? Descripcion { get; set; }
    public DateTimeOffset? FechaAlta { get; set; }
    public string? UsuarioAlta { get; set; }
    public DateTimeOffset? FechaModificacion { get; set; }
    public string? UsuarioModificacion { get; set; }
    public uint Version { get; set; }
    public List<ConexionPropiedad> Propiedades { get; set; } = [];
}

public class ConexionPropiedad
{
    public long IdPropiedad { get; set; }
    public long IdConexion { get; set; }
    public string NombrePropiedad { get; set; } = "";
    public string? ValorPropiedad { get; set; }
    public DateTimeOffset? FechaAlta { get; set; }
    public string? UsuarioAlta { get; set; }
    public DateTimeOffset? FechaModificacion { get; set; }
    public string? UsuarioModificacion { get; set; }
    public uint Version { get; set; }
    public Conexion? Conexion { get; set; }
}

public class Proceso
{
    public long IdProceso { get; set; }
    public string ClaveProceso { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string? Descripcion { get; set; }
    public bool Activo { get; set; } = true;
    public DateTime FechaCreacion { get; set; }
    public DateTime? FechaActualizacion { get; set; }
    public bool EnviarCorreo { get; set; }
    public bool EnviarCorreoDiario { get; set; }
    public DateTimeOffset? FechaAlta { get; set; }
    public string? UsuarioAlta { get; set; }
    public DateTimeOffset? FechaModificacion { get; set; }
    public string? UsuarioModificacion { get; set; }
    public uint Version { get; set; }
    public List<ProcesoCorreo> Correos { get; set; } = [];
    public List<Configuracion> Configuraciones { get; set; } = [];
}

public class ProcesoCorreo
{
    public long IdProcesoCorreo { get; set; }
    public long IdProceso { get; set; }
    public string Correo { get; set; } = "";
    public string Tipo { get; set; } = "TO";
    public bool Activo { get; set; } = true;
    public DateTime FechaCreacion { get; set; }
    public uint Version { get; set; }
    public Proceso? Proceso { get; set; }
}

public class Configuracion
{
    public long IdConfiguracion { get; set; }
    public long IdProceso { get; set; }
    public string ClaveEntidad { get; set; } = "";
    public string? Descripcion { get; set; }
    public bool Activo { get; set; } = true;
    public int OrdenEjecucion { get; set; }
    public long IdConexionOrigen { get; set; }
    public string? EsquemaOrigen { get; set; }
    public string? ObjetoOrigen { get; set; }
    public string? QueryOrigen { get; set; }
    public long IdConexionDestino { get; set; }
    public string? EsquemaDestino { get; set; }
    public string ObjetoDestino { get; set; } = "";
    public string TipoCarga { get; set; } = "FULL";
    public bool PreTruncate { get; set; }
    public int? BatchSize { get; set; }
    public string? Observaciones { get; set; }
    public string? ExpresionDelta { get; set; }
    public int? NumColumnasResta { get; set; }
    public bool EjecutaProcedure { get; set; }
    public string TipoTarea { get; set; } = "EXTRACCION";
    public bool AutoCrearDestino { get; set; }
    public DateTimeOffset? FechaAlta { get; set; }
    public string? UsuarioAlta { get; set; }
    public DateTimeOffset? FechaModificacion { get; set; }
    public string? UsuarioModificacion { get; set; }
    public uint Version { get; set; }
    public Proceso? Proceso { get; set; }
    public Conexion? ConexionOrigen { get; set; }
    public Conexion? ConexionDestino { get; set; }
    public List<ConfiguracionProcedure> Procedimientos { get; set; } = [];
}

public class ConfiguracionProcedure
{
    public long IdConfiguracionProcedure { get; set; }
    public long IdConfiguracion { get; set; }
    public int OrdenEjecucion { get; set; } = 1;
    public long IdConexion { get; set; }
    public string ObjetoEjecucion { get; set; } = "";
    /// <summary>jsonb; se guarda como texto JSON validado.</summary>
    public string? ParametrosEjecucion { get; set; }
    public bool Activo { get; set; } = true;
    public string? Observaciones { get; set; }
    public uint Version { get; set; }
    public Configuracion? Configuracion { get; set; }
    public Conexion? Conexion { get; set; }
}

public static class Valores
{
    public static readonly string[] TiposCarga = ["FULL", "DELTA", "APPEND", "COMPLETA", "INCREMENTAL"];
    public static readonly string[] TiposTarea = ["EXTRACCION", "SQL_TRANSFORM"];
    public static readonly string[] TiposCorreo = ["TO", "CC", "BCC"];
}
