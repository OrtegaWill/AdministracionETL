using System.Text.Json;
using EtlControl.Application.Ajustes;

namespace EtlControl.Infrastructure.Ajustes;

/// <summary>
/// Guarda la conexión a la BD del esquema control en config/conexion.json (texto plano, decisión de Will).
/// El cambio aplica a la siguiente petición: el DbContext lee <see cref="Actual"/> por cada scope.
/// </summary>
public class ConexionBdStore : IConexionBdStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _ruta;
    private readonly Lock _lock = new();
    private ConexionBd _actual;

    public ConexionBdStore(string directorioConfig, ConexionBd porDefecto)
    {
        Directory.CreateDirectory(directorioConfig);
        _ruta = Path.Combine(directorioConfig, "conexion.json");
        _actual = File.Exists(_ruta)
            ? JsonSerializer.Deserialize<ConexionBd>(File.ReadAllText(_ruta), Json) ?? porDefecto
            : porDefecto;
    }

    public ConexionBd Actual { get { lock (_lock) return _actual; } }

    public void Guardar(ConexionBd conexion)
    {
        lock (_lock)
        {
            File.WriteAllText(_ruta, JsonSerializer.Serialize(conexion, Json));
            _actual = conexion;
        }
    }
}
