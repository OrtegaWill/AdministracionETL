using System.Text.Json;
using EtlControl.Application.Ajustes;
using EtlControl.Domain.Errores;

namespace EtlControl.Infrastructure.Ajustes;

/// <summary>Reglas de propiedades por tipo de conexión en config/reglas-tipo-conexion.json (sin tablas nuevas).</summary>
public class ReglasStore : IReglasStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    private readonly string _ruta;
    private readonly Lock _lock = new();

    public ReglasStore(string directorioConfig)
    {
        Directory.CreateDirectory(directorioConfig);
        _ruta = Path.Combine(directorioConfig, "reglas-tipo-conexion.json");
        if (!File.Exists(_ruta)) File.WriteAllText(_ruta, JsonSerializer.Serialize(PorDefecto, Json));
    }

    public ReglasTipoConexion Obtener()
    {
        lock (_lock) return Parsear(File.ReadAllText(_ruta));
    }

    public string ObtenerTexto()
    {
        lock (_lock) return File.ReadAllText(_ruta);
    }

    public void Guardar(string json)
    {
        var reglas = Parsear(json);
        lock (_lock) File.WriteAllText(_ruta, JsonSerializer.Serialize(reglas, Json));
    }

    private static ReglasTipoConexion Parsear(string json)
    {
        ReglasTipoConexion? r;
        try { r = JsonSerializer.Deserialize<ReglasTipoConexion>(json, Json); }
        catch (JsonException ex) { throw new ReglaException("JSON_INVALIDO", $"El JSON de reglas no es válido: {ex.Message}"); }
        var errores = new List<string>();
        if (r is null) errores.Add("El documento está vacío.");
        else
        {
            if (r.Tipos is null || r.Tipos.Count == 0) errores.Add("Debe existir al menos un tipo en 'tipos'.");
            foreach (var (tipo, regla) in r.Tipos ?? [])
            {
                if (regla.Requeridas is null) errores.Add($"{tipo}: falta 'requeridas'.");
                else if (regla.Requeridas.Any(p => string.IsNullOrWhiteSpace(p.Nombre))) errores.Add($"{tipo}: hay una propiedad requerida sin nombre.");
                if (regla.Origen is not ("DOC" or "PROPUESTA")) errores.Add($"{tipo}: 'origen' debe ser DOC o PROPUESTA.");
            }
        }
        if (errores.Count > 0) throw new ReglaException("REGLAS_INVALIDAS", "El JSON de reglas tiene errores.", errores);
        return r!;
    }

    // Igual que documentacion/04. Lo marcado PROPUESTA son advertencias hasta confirmarse (P-1).
    public static readonly ReglasTipoConexion PorDefecto = new(1, new()
    {
        ["POSTGRESQL"] = new("DOC", [new("host"), new("port", Formato: "entero"), new("database", ["db_name", "dbname"])], ["user", "password", "sslmode", "schema"]),
        ["ORACLE"] = new("PROPUESTA", [new("host"), new("port", Formato: "entero"), new("service_name", ["sid"])], ["user", "password"]),
        ["SQLSERVER"] = new("PROPUESTA", [new("host"), new("port", Formato: "entero"), new("database", ["db_name"])], ["user", "password", "instance"]),
        ["MYSQL"] = new("PROPUESTA", [new("host"), new("port", Formato: "entero"), new("database", ["db_name"])], ["user", "password"]),
        ["S3"] = new("PROPUESTA", [new("bucket"), new("region")], ["access_key", "secret_key", "endpoint", "prefix"]),
    }, ["password", "secret_key", "access_key", "token"]);
}
