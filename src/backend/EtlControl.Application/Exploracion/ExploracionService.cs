using System.Diagnostics;
using System.Globalization;
using System.Text;
using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Exploracion;

/// <summary>
/// Módulo de Exploración ETL: toma la conexión de un registro de etl_configuracion (conexión secundaria: PostgreSQL,
/// SQL Server u Oracle), ejecuta o reescribe su query_origen, diagnostica fallos de conexión y muestra tablas y DDL.
/// La BD principal (esquema control) sigue siendo solo PostgreSQL; aquí no se crean objetos en ninguna BD (W2).
/// </summary>
public class ExploracionService(IControlDb db, IReglasStore reglas, IConectorSecundario conector, IAuditoria auditoria, OpcionesExploracion opciones)
{
    private const string Tabla = "etl_configuracion";

    // ---------- Contexto de una configuración ----------

    public async Task<ContextoExploracion> ContextoAsync(long idConfiguracion, CancellationToken ct)
    {
        var c = await db.Configuraciones.AsNoTracking().Include(x => x.Proceso)
            .FirstOrDefaultAsync(x => x.IdConfiguracion == idConfiguracion, ct) ?? throw new NoEncontradoException(Tabla, idConfiguracion);
        var origen = await ResumenAsync(c.IdConexionOrigen, ct);
        var destino = c.IdConexionDestino == c.IdConexionOrigen ? origen : await ResumenAsync(c.IdConexionDestino, ct);
        var sugerida = ConsultaSugerida(c);
        var sql = string.IsNullOrWhiteSpace(c.QueryOrigen) ? sugerida : c.QueryOrigen!;
        var ultimo = await db.Checkpoints.AsNoTracking().Where(k => k.IdConfiguracion == idConfiguracion)
            .OrderByDescending(k => k.FechaActualizacion).ThenByDescending(k => k.IdCheckpoint).Select(k => k.ValorDelta).FirstOrDefaultAsync(ct);
        var parametros = SqlParametros.Detectar(sql)
            .Select(n => EsDelta(n) && ultimo is not null ? new ParametroConsulta(n, ultimo, "Último checkpoint (etl_checkpoint.valor_delta)") : new ParametroConsulta(n, null, null))
            .ToList();
        return new ContextoExploracion(c.IdConfiguracion, c.ClaveEntidad, c.Proceso?.ClaveProceso, c.TipoTarea, c.Version,
            c.QueryOrigen, sugerida, c.EsquemaOrigen, c.ObjetoOrigen, c.EsquemaDestino, c.ObjetoDestino, origen, destino, parametros);
    }

    private static bool EsDelta(string nombre) => nombre.Contains("DELTA", StringComparison.OrdinalIgnoreCase);

    /// <summary>Si la configuración no tiene query_origen, se propone la lectura completa del objeto origen.</summary>
    private static string ConsultaSugerida(Configuracion c)
    {
        if (string.IsNullOrWhiteSpace(c.ObjetoOrigen)) return "";
        var objeto = string.IsNullOrWhiteSpace(c.EsquemaOrigen) ? c.ObjetoOrigen! : $"{c.EsquemaOrigen}.{c.ObjetoOrigen}";
        var sql = $"SELECT * FROM {objeto}";
        if (!string.IsNullOrWhiteSpace(c.ExpresionDelta)) sql += $"\nWHERE {c.ExpresionDelta} > :LAST_DELTA";
        return sql;
    }

    // ---------- Conexión ----------

    public async Task<ResultadoPrueba> ProbarAsync(long idConexion, CancellationToken ct)
    {
        var (resumen, p, error) = await PrepararAsync(idConexion, ct);
        var sw = Stopwatch.StartNew();
        string? version = null;
        if (error is null)
            try { version = await conector.ProbarAsync(p!, ct); }
            catch (ExploracionException ex) { error = ex.Error; }
        sw.Stop();
        auditoria.Registrar("EXPLORAR_PROBAR", "etl_conexion", $"{resumen.ClaveConexion} (id {idConexion})",
            error is null ? "OK" : $"ERROR {error.Codigo}", error is null ? new { version } : new { error.Codigo, error.Mensaje, error.Detalle });
        return new ResultadoPrueba(error is null, resumen, version, sw.ElapsedMilliseconds, error);
    }

    // ---------- Consultas ----------

    public async Task<ResultadoConsulta> EjecutarAsync(long idConexion, SolicitudConsulta s, CancellationToken ct)
    {
        var max = Math.Clamp(s.MaxFilas ?? opciones.MaxFilasPorDefecto, 1, opciones.MaxFilasTope);
        var (resumen, p, error) = await PrepararAsync(idConexion, ct);
        var sql = (s.Sql ?? "").Trim().TrimEnd(';').Trim();
        if (error is null && sql.Length == 0)
            error = new ErrorExploracion("CONSULTA_VACIA", "CONSULTA", "Escribe una consulta para ejecutar.", null, null, false);
        if (error is null)
        {
            var faltan = SqlParametros.Detectar(sql).Where(n => s.Parametros is null || !s.Parametros.TryGetValue(n, out var v) || v is null).ToList();
            if (faltan.Count > 0)
                error = new ErrorExploracion("PARAMETROS_SIN_VALOR", "CONSULTA", "La consulta tiene parámetros sin valor.",
                    null, "Captura un valor para cada parámetro (por ejemplo el último checkpoint para :LAST_DELTA).", false, faltan);
            else sql = SqlParametros.Sustituir(sql, s.Parametros ?? []);
        }
        if (error is null && opciones.SoloLectura && !SqlParametros.EsLectura(sql))
            error = new ErrorExploracion("SOLO_LECTURA", "CONSULTA", "La exploración solo permite consultas de lectura (SELECT o WITH).", null,
                "Los cambios en las BD origen/destino los hace el motor ETL. Para permitir otras sentencias, un administrador puede poner Exploracion:SoloLectura=false en appsettings.json.", false);

        var sw = Stopwatch.StartNew();
        IReadOnlyList<ColumnaResultado> columnas = [];
        IReadOnlyList<object?[]> filas = [];
        var truncado = false;
        if (error is null)
            try { (columnas, filas, truncado) = await conector.ConsultarAsync(p!, sql, max, opciones.SoloLectura, ct); }
            catch (ExploracionException ex) { error = ex.Error; }
        sw.Stop();

        auditoria.Registrar("EXPLORAR_EJECUTAR", "etl_conexion",
            $"{resumen.ClaveConexion} (id {idConexion})" + (s.IdConfiguracion is { } ic ? $" desde configuración {ic}" : ""),
            error is null ? "OK" : $"ERROR {error.Codigo}",
            new { sql, filas = filas.Count, truncado, ms = sw.ElapsedMilliseconds, error = error?.Mensaje });
        return new ResultadoConsulta(error is null, resumen, sql, columnas, filas, truncado, max, sw.ElapsedMilliseconds, opciones.SoloLectura, error);
    }

    /// <summary>Guarda la consulta editada en etl_configuracion.query_origen (concurrencia por xmin) y la registra en el log.</summary>
    public async Task<ContextoExploracion> GuardarQueryAsync(long idConfiguracion, GuardarQuery d, CancellationToken ct)
    {
        var e = await db.Configuraciones.FirstOrDefaultAsync(x => x.IdConfiguracion == idConfiguracion, ct) ?? throw new NoEncontradoException(Tabla, idConfiguracion);
        db.EsperarVersion(e, d.Version);
        var antes = e.QueryOrigen;
        var nueva = string.IsNullOrWhiteSpace(d.QueryOrigen) ? null : d.QueryOrigen!.Trim();
        if (antes == nueva) return await ContextoAsync(idConfiguracion, ct);
        e.QueryOrigen = nueva;
        await db.GuardarAsync(ct);
        auditoria.Registrar("EDITAR_QUERY", Tabla, $"{e.ClaveEntidad} (id {idConfiguracion}) query_origen", datos: new { antes, despues = nueva });
        return await ContextoAsync(idConfiguracion, ct);
    }

    // ---------- Esquema ----------

    public Task<ResultadoMetadatos<IReadOnlyList<EsquemaBd>>> EsquemasAsync(long idConexion, CancellationToken ct) =>
        MetadatosAsync(idConexion, p => conector.EsquemasAsync(p, ct), ct);

    public Task<ResultadoMetadatos<IReadOnlyList<TablaBd>>> TablasAsync(long idConexion, string? esquema, CancellationToken ct) =>
        MetadatosAsync(idConexion, p => conector.TablasAsync(p, string.IsNullOrWhiteSpace(esquema) ? null : esquema.Trim(), ct), ct);

    public async Task<ResultadoMetadatos<DdlTabla>> DdlAsync(long idConexion, string esquema, string tabla, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(esquema) || string.IsNullOrWhiteSpace(tabla))
            throw new ReglaException("TABLA_REQUERIDA", "Indica el esquema y la tabla.", estado: 400);
        return await MetadatosAsync(idConexion, p => conector.DdlAsync(p, esquema.Trim(), tabla.Trim(), ct), ct);
    }

    private async Task<ResultadoMetadatos<T>> MetadatosAsync<T>(long idConexion, Func<ParametrosConexion, Task<T>> leer, CancellationToken ct)
    {
        var (resumen, p, error) = await PrepararAsync(idConexion, ct);
        if (error is not null) return new(false, resumen, default, error);
        try { return new(true, resumen, await leer(p!), null); }
        catch (ExploracionException ex) { return new(false, resumen, default, ex.Error); }
    }

    // ---------- Resolución de parámetros de conexión ----------

    private static readonly string[] AliasUsuario = ["user", "usuario", "username", "user_name", "user_id", "uid", "login"];
    private static readonly string[] AliasPassword = ["password", "pwd", "contrasena", "clave", "pass"];

    public static MotorBd? MotorDe(string tipo) => tipo.Trim().ToUpperInvariant().Replace(" ", "").Replace("_", "") switch
    {
        "POSTGRESQL" or "POSTGRES" or "PG" or "PGSQL" => MotorBd.PostgreSql,
        "SQLSERVER" or "MSSQL" or "MSSQLSERVER" => MotorBd.SqlServer,
        "ORACLE" or "ORA" => MotorBd.Oracle,
        _ => null,
    };

    private async Task<ResumenConexion> ResumenAsync(long idConexion, CancellationToken ct) => (await PrepararAsync(idConexion, ct)).Resumen;

    private async Task<(ResumenConexion Resumen, ParametrosConexion? Parametros, ErrorExploracion? Error)> PrepararAsync(long idConexion, CancellationToken ct)
    {
        var cx = await db.Conexiones.AsNoTracking().Include(x => x.Propiedades)
            .FirstOrDefaultAsync(x => x.IdConexion == idConexion, ct) ?? throw new NoEncontradoException("etl_conexion", idConexion);
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var avisos = new List<string>();
        foreach (var p in cx.Propiedades.OrderBy(p => p.IdPropiedad))
        {
            var nombre = p.NombrePropiedad.Trim();
            if (props.ContainsKey(nombre)) { avisos.Add($"La propiedad '{nombre}' está duplicada; se usa la primera."); continue; }
            if (!string.IsNullOrWhiteSpace(p.ValorPropiedad)) props[nombre] = p.ValorPropiedad.Trim();
        }
        if (!cx.Activo) avisos.Add("La conexión está inactiva en el catálogo; el motor ETL no la usará, pero aquí se puede explorar.");

        var motor = MotorDe(cx.TipoConexion);
        if (motor is null)
        {
            var r0 = new ResumenConexion(cx.IdConexion, cx.ClaveConexion, cx.Nombre, cx.TipoConexion, cx.Activo, false, null, null, null, null, [], avisos);
            return (r0, null, new ErrorExploracion("TIPO_NO_SOPORTADO", "CONFIGURACION",
                $"El tipo de conexión {cx.TipoConexion} no se puede explorar.", null,
                "La exploración admite POSTGRESQL, SQLSERVER y ORACLE.", false));
        }

        var regla = reglas.Obtener().Tipos.FirstOrDefault(t => MotorDe(t.Key) == motor).Value;
        string? Valor(string nombre, IEnumerable<string>? alias = null)
        {
            foreach (var n in new[] { nombre }.Concat(alias ?? []).Concat(regla?.Requeridas.FirstOrDefault(r => r.Nombre.Equals(nombre, StringComparison.OrdinalIgnoreCase))?.Alias ?? []))
                if (props.TryGetValue(n, out var v)) return v;
            return null;
        }

        var host = Valor("host", ["server", "servidor", "hostname", "data_source"]);
        var puertoTxt = Valor("port", ["puerto"]);
        var bd = Valor("database", ["db_name", "dbname", "base", "initial_catalog"]);
        var servicio = Valor("service_name", ["servicio", "service"]);
        var sid = Valor("sid");
        var usuario = Valor("user", AliasUsuario);
        var password = Valor("password", AliasPassword);
        var instancia = Valor("instance", ["instancia"]);

        var faltantes = new List<string>();
        if (host is null) faltantes.Add("host");
        int? puerto = null;
        if (puertoTxt is not null)
        {
            if (int.TryParse(puertoTxt, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 65536) puerto = n;
            else faltantes.Add("port (no es un número de puerto válido)");
        }
        switch (motor)
        {
            case MotorBd.PostgreSql or MotorBd.SqlServer when bd is null: faltantes.Add("database"); break;
            case MotorBd.Oracle when servicio is null && sid is null: faltantes.Add("service_name o sid"); break;
        }
        if (usuario is null) faltantes.Add("user");
        if (password is null) faltantes.Add("password");

        var conocidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "host", "port", "database", "service_name", "sid", "user", "password", "instance" };
        var extra = props.Where(kv => !conocidas.Contains(kv.Key)).ToDictionary(kv => kv.Key.ToLowerInvariant(), kv => kv.Value);
        var servidor = host is null ? null : host + (instancia is null ? "" : "\\" + instancia) + (puerto is null ? "" : ":" + puerto);
        var resumen = new ResumenConexion(cx.IdConexion, cx.ClaveConexion, cx.Nombre, cx.TipoConexion, cx.Activo, true, motor.ToString(),
            servidor, bd ?? servicio ?? sid, usuario, faltantes, avisos);
        if (faltantes.Count > 0)
            return (resumen, null, new ErrorExploracion("PARAMETROS_INCOMPLETOS", "CONFIGURACION",
                $"A la conexión {cx.ClaveConexion} le faltan parámetros para conectarse.", null,
                "Revisa y completa las propiedades de la conexión.", true, faltantes));
        return (resumen, new ParametrosConexion(motor.Value, host, puerto, bd, servicio, sid, usuario, password, instancia, extra), null);
    }
}

/// <summary>Detecta y sustituye parámetros con nombre (:NOMBRE) fuera de cadenas, comentarios y casts (::).</summary>
public static class SqlParametros
{
    private static readonly string[] Lectura = ["SELECT", "WITH", "VALUES", "TABLE", "SHOW", "EXPLAIN", "("];

    /// <summary>Primera palabra de la sentencia (sin comentarios iniciales) es de lectura.</summary>
    public static bool EsLectura(string sql)
    {
        var s = sql.TrimStart();
        while (true)
        {
            if (s.StartsWith("--")) { var n = s.IndexOf('\n'); s = n < 0 ? "" : s[(n + 1)..].TrimStart(); continue; }
            if (s.StartsWith("/*")) { var n = s.IndexOf("*/", StringComparison.Ordinal); s = n < 0 ? "" : s[(n + 2)..].TrimStart(); continue; }
            break;
        }
        return Lectura.Any(k => s.StartsWith(k, StringComparison.OrdinalIgnoreCase) && (k == "(" || s.Length == k.Length || !char.IsLetterOrDigit(s[k.Length])));
    }

    public static IReadOnlyList<string> Detectar(string? sql)
    {
        var res = new List<string>();
        Recorrer(sql ?? "", (nombre, _) => { if (!res.Contains(nombre, StringComparer.OrdinalIgnoreCase)) res.Add(nombre); return null; });
        return res;
    }

    /// <summary>Números van tal cual; el resto como literal entre comillas simples (escapadas). NULL se respeta.</summary>
    public static string Sustituir(string sql, IReadOnlyDictionary<string, string?> valores)
    {
        var dic = new Dictionary<string, string?>(valores, StringComparer.OrdinalIgnoreCase);
        return Recorrer(sql, (nombre, original) =>
        {
            if (!dic.TryGetValue(nombre, out var v)) return original;
            if (v is null || v.Equals("NULL", StringComparison.OrdinalIgnoreCase)) return "NULL";
            return decimal.TryParse(v, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)
                ? v : "'" + v.Replace("'", "''") + "'";
        });
    }

    private static string Recorrer(string sql, Func<string, string, string?> alEncontrar)
    {
        var sb = new StringBuilder(sql.Length);
        var i = 0;
        while (i < sql.Length)
        {
            var ch = sql[i];
            if (ch is '\'' or '"')
            {
                var fin = sql.IndexOf(ch, i + 1);
                while (fin >= 0 && fin + 1 < sql.Length && sql[fin + 1] == ch) fin = sql.IndexOf(ch, fin + 2);
                fin = fin < 0 ? sql.Length - 1 : fin;
                sb.Append(sql, i, fin - i + 1); i = fin + 1; continue;
            }
            if (ch == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                var fin = sql.IndexOf('\n', i); fin = fin < 0 ? sql.Length : fin;
                sb.Append(sql, i, fin - i); i = fin; continue;
            }
            if (ch == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var fin = sql.IndexOf("*/", i + 2, StringComparison.Ordinal); fin = fin < 0 ? sql.Length : fin + 2;
                sb.Append(sql, i, fin - i); i = fin; continue;
            }
            if (ch == ':' && i + 1 < sql.Length && sql[i + 1] == ':') { sb.Append("::"); i += 2; continue; }
            if (ch == ':' && i + 1 < sql.Length && (char.IsLetter(sql[i + 1]) || sql[i + 1] == '_') && (i == 0 || !(char.IsLetterOrDigit(sql[i - 1]) || sql[i - 1] == '_')))
            {
                var j = i + 1;
                while (j < sql.Length && (char.IsLetterOrDigit(sql[j]) || sql[j] == '_')) j++;
                var original = sql[i..j];
                sb.Append(alEncontrar(sql[(i + 1)..j], original) ?? original);
                i = j; continue;
            }
            sb.Append(ch); i++;
        }
        return sb.ToString();
    }
}
