namespace EtlControl.Application.Ajustes;

/// <summary>Datos de conexión a la BD del esquema control. Texto plano por decisión de Will (W3).</summary>
public record ConexionBd(string Host, int Puerto, string Base, string Usuario, string Password, string Ssl = "Disable")
{
    public string CadenaConexion() =>
        $"Host={Host};Port={Puerto};Database={Base};Username={Usuario};Password={Password};SSL Mode={Ssl};Application Name=ETL Control Manager";
}

public record ResultadoVerificacion(bool Ok, IReadOnlyList<PuntoVerificacion> Puntos, string? Version);
public record PuntoVerificacion(bool Ok, string Texto);

public interface IConexionBdStore
{
    ConexionBd Actual { get; }
    void Guardar(ConexionBd conexion);
}

/// <summary>Comprueba que una BD tenga el esquema control esperado (health check).</summary>
public interface IVerificadorEsquema
{
    Task<ResultadoVerificacion> VerificarAsync(ConexionBd conexion, CancellationToken ct = default);
}

public record ReglaPropiedad(string Nombre, string[]? Alias = null, string? Formato = null);
public record ReglasTipo(string Origen, ReglaPropiedad[] Requeridas, string[] Opcionales);
public record ReglasTipoConexion(int Version, Dictionary<string, ReglasTipo> Tipos, string[] Sensibles);

public interface IReglasStore
{
    ReglasTipoConexion Obtener();
    string ObtenerTexto();
    /// <summary>Valida el JSON y lo guarda; lanza ReglaException si es inválido.</summary>
    void Guardar(string json);
}
