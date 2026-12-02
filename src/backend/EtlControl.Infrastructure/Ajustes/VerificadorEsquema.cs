using EtlControl.Application.Ajustes;
using Npgsql;

namespace EtlControl.Infrastructure.Ajustes;

/// <summary>Health check contra information_schema / pg_catalog (riesgo "la BD real difiere del DDL"). Solo lectura.</summary>
public class VerificadorEsquema : IVerificadorEsquema
{
    public static readonly string[] Tablas =
    [
        "etl_conexion", "etl_conexion_propiedad", "etl_proceso", "etl_proceso_correo", "etl_configuracion", "etl_configuracion_procedure",
        "etl_ejecucion", "etl_ejecucion_detalle", "etl_error", "etl_checkpoint", "etl_notificacion", "etl_bloqueo_log",
    ];

    public static readonly string[] TablasConTrigger = ["etl_conexion", "etl_conexion_propiedad", "etl_proceso", "etl_configuracion"];

    public async Task<ResultadoVerificacion> VerificarAsync(ConexionBd conexion, CancellationToken ct = default)
    {
        var puntos = new List<PuntoVerificacion>();
        string? version = null;
        try
        {
            await using var cn = new NpgsqlConnection(conexion.CadenaConexion() + ";Timeout=8;Command Timeout=15");
            await cn.OpenAsync(ct);
            await using (var cmd = new NpgsqlCommand("select version()", cn)) version = (string?)await cmd.ExecuteScalarAsync(ct);
            puntos.Add(new(true, $"Conexión abierta con {conexion.Usuario}@{conexion.Host}:{conexion.Puerto}/{conexion.Base}"));

            var existentes = new HashSet<string>();
            await using (var cmd = new NpgsqlCommand("select table_name from information_schema.tables where table_schema = 'control'", cn))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct)) existentes.Add(rd.GetString(0));
            var faltan = Tablas.Where(t => !existentes.Contains(t)).ToList();
            puntos.Add(new(faltan.Count == 0, faltan.Count == 0
                ? "Las 12 tablas del esquema control existen"
                : $"Faltan tablas en control: {string.Join(", ", faltan)}"));

            var conTrigger = new HashSet<string>();
            await using (var cmd = new NpgsqlCommand("""
                select c.relname from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace
                where n.nspname = 'control' and t.tgname = 'trg_auditoria_modificacion' and not t.tgisinternal
                """, cn))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct)) conTrigger.Add(rd.GetString(0));
            var sinTrigger = TablasConTrigger.Where(t => !conTrigger.Contains(t)).ToList();
            puntos.Add(new(sinTrigger.Count == 0, sinTrigger.Count == 0
                ? "Los 4 triggers de auditoría existen (P-5)"
                : $"Sin trigger de auditoría: {string.Join(", ", sinTrigger)}. fecha/usuario_modificacion no se llenarán."));

            await using (var cmd = new NpgsqlCommand("""
                select has_table_privilege(current_user, 'control.etl_configuracion', 'INSERT,UPDATE,DELETE')
                """, cn))
            {
                var puede = faltan.Contains("etl_configuracion") ? false : (bool)(await cmd.ExecuteScalarAsync(ct))!;
                puntos.Add(new(puede, puede ? "El usuario puede escribir en las tablas de configuración" : "El usuario no tiene permisos de escritura en control.etl_configuracion"));
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            puntos.Add(new(false, $"No se pudo conectar: {ex.Message}"));
        }
        return new ResultadoVerificacion(puntos.All(p => p.Ok), puntos, version);
    }
}
