using System.Globalization;
using System.Text;
using System.Text.Json;
using EtlControl.Application.Comun;

namespace EtlControl.Infrastructure.Auditoria;

/// <summary>
/// Bitácora de auditoría en archivo: logs/auditoria-AAAAMMDD.log, un objeto JSON por línea. No usa tablas (decisión de Will).
/// D1: operador declarado en la UI + IP. D3: los valores se registran tal cual (las credenciales ya son texto plano en la BD).
/// </summary>
public sealed class AuditoriaArchivo(string directorio, Func<IOperadorActual?> operador) : IAuditoria
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Lock Candado = new();

    private string Archivo(DateOnly dia) => Path.Combine(directorio, $"auditoria-{dia:yyyyMMdd}.log");

    public void Registrar(string accion, string tabla, string detalle, string resultado = "OK", object? datos = null)
    {
        var op = operador();
        var registro = new RegistroBitacora(DateTimeOffset.Now, op?.Nombre ?? "sistema", op?.Ip ?? "-", accion, tabla, detalle, resultado,
            datos is null ? null : JsonSerializer.Serialize(datos, Json));
        var linea = JsonSerializer.Serialize(registro, Json) + Environment.NewLine;
        lock (Candado)
        {
            Directory.CreateDirectory(directorio);
            File.AppendAllText(Archivo(DateOnly.FromDateTime(DateTime.Now)), linea, Encoding.UTF8);
        }
    }

    public IReadOnlyList<RegistroBitacora> Leer(DateOnly? desde, DateOnly? hasta, string? operadorFiltro, string? accion, int max = 500)
    {
        if (!Directory.Exists(directorio)) return [];
        var hoy = DateOnly.FromDateTime(DateTime.Now);
        var d = desde ?? hoy.AddDays(-30);
        var h = hasta ?? hoy;
        var archivos = Directory.EnumerateFiles(directorio, "auditoria-*.log")
            .Select(f => (f, ok: DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(f)["auditoria-".Length..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia), dia))
            .Where(x => x.ok && x.dia >= d && x.dia <= h)
            .OrderByDescending(x => x.dia);
        var res = new List<RegistroBitacora>();
        foreach (var (f, _, _) in archivos)
        {
            string[] lineas;
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
                lineas = sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (var i = lineas.Length - 1; i >= 0 && res.Count < max; i--)
            {
                RegistroBitacora? r;
                try { r = JsonSerializer.Deserialize<RegistroBitacora>(lineas[i], Json); } catch (JsonException) { continue; }
                if (r is null) continue;
                if (!string.IsNullOrWhiteSpace(operadorFiltro) && !r.Operador.Contains(operadorFiltro, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(accion) && !string.Equals(r.Accion, accion, StringComparison.OrdinalIgnoreCase)) continue;
                res.Add(r);
            }
            if (res.Count >= max) break;
        }
        return res;
    }
}
