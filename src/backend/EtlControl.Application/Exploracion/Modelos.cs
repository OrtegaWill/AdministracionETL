namespace EtlControl.Application.Exploracion;

/// <summary>Motores que el módulo de Exploración sabe abrir como conexión secundaria.</summary>
public enum MotorBd { PostgreSql, SqlServer, Oracle }

/// <summary>
/// Parámetros ya resueltos (con alias) a partir de etl_conexion_propiedad.
/// Las credenciales viajan en texto plano (W3) pero nunca se devuelven a la interfaz.
/// </summary>
public record ParametrosConexion(MotorBd Motor, string? Host, int? Puerto, string? Base, string? Servicio, string? Sid,
    string? Usuario, string? Password, string? Instancia, IReadOnlyDictionary<string, string> Extra);

/// <summary>Opciones del módulo (appsettings: "Exploracion").</summary>
public record OpcionesExploracion
{
    public int MaxFilasPorDefecto { get; init; } = 200;
    public int MaxFilasTope { get; init; } = 5000;
    public int TimeoutConexionSeg { get; init; } = 10;
    public int TimeoutConsultaSeg { get; init; } = 60;
    /// <summary>true: la consulta corre en una transacción de solo lectura que siempre se revierte.</summary>
    public bool SoloLectura { get; init; } = true;
}

// ---------- Resultados ----------

/// <summary>Etapa en la que falló: CONFIGURACION (faltan datos), CONEXION (abrir la BD) o CONSULTA (el SQL).</summary>
public record ErrorExploracion(string Codigo, string Etapa, string Mensaje, string? Detalle, string? Sugerencia, bool RevisarParametros,
    IReadOnlyList<string>? Faltantes = null, string? CodigoMotor = null);

public record ResumenConexion(long IdConexion, string ClaveConexion, string Nombre, string TipoConexion, bool Activo, bool Soportada,
    string? Motor, string? Servidor, string? Base, string? Usuario, IReadOnlyList<string> Faltantes, IReadOnlyList<string> Avisos);

public record ResultadoPrueba(bool Ok, ResumenConexion Conexion, string? VersionServidor, long Milisegundos, ErrorExploracion? Error);

public record ColumnaResultado(string Nombre, string Tipo);

public record ResultadoConsulta(bool Ok, ResumenConexion Conexion, string SqlEjecutado, IReadOnlyList<ColumnaResultado> Columnas,
    IReadOnlyList<object?[]> Filas, bool Truncado, int MaxFilas, long Milisegundos, bool SoloLectura, ErrorExploracion? Error);

public record EsquemaBd(string Nombre, bool EsDelUsuario);
public record TablaBd(string Esquema, string Nombre, string Tipo, long? FilasEstimadas, string? Comentario);
public record ColumnaBd(int Posicion, string Nombre, string Tipo, bool Nulo, string? Default, bool EsPk, string? Comentario);
public record DdlTabla(string Esquema, string Nombre, string Tipo, IReadOnlyList<ColumnaBd> Columnas, string Ddl, IReadOnlyList<string> Avisos);

public record ResultadoMetadatos<T>(bool Ok, ResumenConexion Conexion, T? Datos, ErrorExploracion? Error);

/// <summary>Parámetro detectado en la consulta (p. ej. :LAST_DELTA) con el valor sugerido.</summary>
public record ParametroConsulta(string Nombre, string? ValorSugerido, string? Origen);

public record ContextoExploracion(long IdConfiguracion, string ClaveEntidad, string? ClaveProceso, string TipoTarea, uint Version,
    string? QueryOrigen, string ConsultaSugerida, string? EsquemaOrigen, string? ObjetoOrigen, string? EsquemaDestino, string ObjetoDestino,
    ResumenConexion Origen, ResumenConexion Destino, IReadOnlyList<ParametroConsulta> Parametros);

// ---------- Entradas ----------

public record SolicitudConsulta(string Sql, int? MaxFilas = null, Dictionary<string, string?>? Parametros = null, long? IdConfiguracion = null);

public record GuardarQuery(string? QueryOrigen, uint Version);

/// <summary>Error del motor ya clasificado (lo lanza Infrastructure y lo convierte el servicio).</summary>
public class ExploracionException(ErrorExploracion error, Exception? interna = null) : Exception(error.Mensaje, interna)
{
    public ErrorExploracion Error { get; } = error;
}

/// <summary>Acceso a una BD secundaria. Lo implementa Infrastructure con Npgsql, SqlClient y ODP.NET.</summary>
public interface IConectorSecundario
{
    Task<string?> ProbarAsync(ParametrosConexion p, CancellationToken ct);
    Task<(IReadOnlyList<ColumnaResultado> Columnas, IReadOnlyList<object?[]> Filas, bool Truncado)> ConsultarAsync(
        ParametrosConexion p, string sql, int maxFilas, bool soloLectura, CancellationToken ct);
    Task<IReadOnlyList<EsquemaBd>> EsquemasAsync(ParametrosConexion p, CancellationToken ct);
    Task<IReadOnlyList<TablaBd>> TablasAsync(ParametrosConexion p, string? esquema, CancellationToken ct);
    Task<DdlTabla> DdlAsync(ParametrosConexion p, string esquema, string tabla, CancellationToken ct);
}
