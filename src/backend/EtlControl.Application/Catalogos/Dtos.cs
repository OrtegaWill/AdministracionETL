namespace EtlControl.Application.Catalogos;

// DTOs de salida: nombres alineados con los modelos del frontend (camelCase en JSON).

public record ConexionDto(long IdConexion, string ClaveConexion, string Nombre, string TipoConexion, bool Activo, string? Descripcion,
    DateTimeOffset? FechaAlta, string? UsuarioAlta, DateTimeOffset? FechaModificacion, string? UsuarioModificacion, uint Version,
    int NumPropiedades, int NumUsos);

public record PropiedadDto(long IdPropiedad, long IdConexion, string? ClaveConexion, string NombrePropiedad, string? ValorPropiedad,
    DateTimeOffset? FechaModificacion, string? UsuarioModificacion, uint Version);

public record ProcesoDto(long IdProceso, string ClaveProceso, string Nombre, string? Descripcion, bool Activo, bool EnviarCorreo, bool EnviarCorreoDiario,
    DateTime FechaCreacion, DateTimeOffset? FechaAlta, string? UsuarioAlta, DateTimeOffset? FechaModificacion, string? UsuarioModificacion, uint Version,
    int NumConfiguraciones, int NumCorreos);

public record CorreoDto(long IdProcesoCorreo, long IdProceso, string? ClaveProceso, string Correo, string Tipo, bool Activo, DateTime FechaCreacion, uint Version);

public record ConfiguracionDto(long IdConfiguracion, long IdProceso, string? ClaveProceso, string ClaveEntidad, string? Descripcion, bool Activo, int OrdenEjecucion,
    long IdConexionOrigen, string? ClaveConexionOrigen, string? EsquemaOrigen, string? ObjetoOrigen, string? QueryOrigen,
    long IdConexionDestino, string? ClaveConexionDestino, string? EsquemaDestino, string ObjetoDestino,
    string TipoCarga, bool PreTruncate, int? BatchSize, string? Observaciones, string? ExpresionDelta, int? NumColumnasResta,
    bool EjecutaProcedure, string TipoTarea, bool AutoCrearDestino,
    DateTimeOffset? FechaAlta, string? UsuarioAlta, DateTimeOffset? FechaModificacion, string? UsuarioModificacion, uint Version, int NumProcedimientos);

public record ProcedimientoDto(long IdConfiguracionProcedure, long IdConfiguracion, string? ClaveEntidad, int OrdenEjecucion, long IdConexion, string? ClaveConexion,
    string ObjetoEjecucion, string? ParametrosEjecucion, bool Activo, string? Observaciones, uint Version);

public record UsoDto(string Rol, long IdConfiguracion, string ClaveEntidad, bool ConfiguracionActiva, long IdProceso, string ClaveProceso);

public record ImpactoDto(string Tabla, long Id, IReadOnlyList<UsoDto> Usos, IReadOnlyList<string> Dependientes, bool PuedeEliminar, string? MotivoNoEliminar);

// DTOs de entrada

public record ConexionGuardar(string ClaveConexion, string Nombre, string TipoConexion, bool Activo, string? Descripcion, uint? Version = null,
    IReadOnlyList<PropiedadGuardar>? Propiedades = null);

public record PropiedadGuardar(string NombrePropiedad, string? ValorPropiedad, uint? Version = null);

public record ProcesoGuardar(string ClaveProceso, string Nombre, string? Descripcion, bool Activo, bool EnviarCorreo, bool EnviarCorreoDiario, uint? Version = null,
    IReadOnlyList<CorreoGuardar>? Correos = null);

public record CorreoGuardar(string Correo, string Tipo, bool Activo, uint? Version = null);

public record ConfiguracionGuardar(long IdProceso, string ClaveEntidad, string? Descripcion, bool Activo, int OrdenEjecucion,
    long IdConexionOrigen, string? EsquemaOrigen, string? ObjetoOrigen, string? QueryOrigen,
    long IdConexionDestino, string? EsquemaDestino, string ObjetoDestino, string TipoCarga, bool PreTruncate, int? BatchSize,
    string? Observaciones, string? ExpresionDelta, int? NumColumnasResta, bool EjecutaProcedure, string TipoTarea, bool AutoCrearDestino,
    uint? Version = null);

public record ProcedimientoGuardar(int OrdenEjecucion, long IdConexion, string ObjetoEjecucion, string? ParametrosEjecucion, bool Activo, string? Observaciones, uint? Version = null);

public record CambioActivo(bool Activo, uint Version);
