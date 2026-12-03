using System.Collections;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net.Sockets;
using EtlControl.Application.Exploracion;

namespace EtlControl.Infrastructure.Exploracion;

/// <summary>Despacha cada operación al conector del motor de la conexión secundaria.</summary>
public class ConectorSecundario(OpcionesExploracion opciones) : IConectorSecundario
{
    private readonly ConectorBase _pg = new ConectorPostgres(opciones);
    private readonly ConectorBase _sql = new ConectorSqlServer(opciones);
    private readonly ConectorBase _ora = new ConectorOracle(opciones);

    private ConectorBase De(ParametrosConexion p) => p.Motor switch
    {
        MotorBd.PostgreSql => _pg,
        MotorBd.SqlServer => _sql,
        MotorBd.Oracle => _ora,
        _ => throw new ArgumentOutOfRangeException(nameof(p)),
    };

    public Task<string?> ProbarAsync(ParametrosConexion p, CancellationToken ct) => De(p).ProbarAsync(p, ct);
    public Task<(IReadOnlyList<ColumnaResultado> Columnas, IReadOnlyList<object?[]> Filas, bool Truncado)> ConsultarAsync(
        ParametrosConexion p, string sql, int maxFilas, bool soloLectura, CancellationToken ct) => De(p).ConsultarAsync(p, sql, maxFilas, soloLectura, ct);
    public Task<IReadOnlyList<EsquemaBd>> EsquemasAsync(ParametrosConexion p, CancellationToken ct) => De(p).Ejecutar(p, "CONSULTA", c => De(p).EsquemasAsync(c, p, ct), ct);
    public Task<IReadOnlyList<TablaBd>> TablasAsync(ParametrosConexion p, string? esquema, CancellationToken ct) => De(p).Ejecutar(p, "CONSULTA", c => De(p).TablasAsync(c, p, esquema, ct), ct);
    public Task<DdlTabla> DdlAsync(ParametrosConexion p, string esquema, string tabla, CancellationToken ct) => De(p).Ejecutar(p, "CONSULTA", c => De(p).DdlAsync(c, esquema, tabla, ct), ct);
}

/// <summary>Lógica común: abrir con diagnóstico, transacción de solo lectura que siempre se revierte, lectura acotada de filas.</summary>
public abstract class ConectorBase(OpcionesExploracion opciones)
{
    protected OpcionesExploracion Opciones { get; } = opciones;
    protected abstract DbConnection Crear(ParametrosConexion p);
    /// <summary>Clasifica un error del driver. etapa = CONEXION (al abrir) o CONSULTA.</summary>
    protected abstract ErrorExploracion? Clasificar(Exception ex, string etapa);
    /// <summary>Prepara la transacción para que no pueda escribir (si el motor lo permite).</summary>
    protected virtual Task SoloLecturaAsync(DbConnection c, DbTransaction tx, CancellationToken ct) => Task.CompletedTask;
    protected virtual void Preparar(DbCommand cmd) { }

    public abstract Task<IReadOnlyList<EsquemaBd>> EsquemasAsync(DbConnection c, ParametrosConexion p, CancellationToken ct);
    public abstract Task<IReadOnlyList<TablaBd>> TablasAsync(DbConnection c, ParametrosConexion p, string? esquema, CancellationToken ct);
    public abstract Task<DdlTabla> DdlAsync(DbConnection c, string esquema, string tabla, CancellationToken ct);

    protected async Task<DbConnection> AbrirAsync(ParametrosConexion p, CancellationToken ct)
    {
        DbConnection? c = null;
        try
        {
            c = Crear(p);
            await c.OpenAsync(ct);
            return c;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (c is not null) await c.DisposeAsync();
            throw Error(ex, "CONEXION");
        }
    }

    private ExploracionException Error(Exception ex, string etapa)
    {
        if (ex is ExploracionException e) return e;
        if (ex is ArgumentException or FormatException or KeyNotFoundException)
            return new(new ErrorExploracion("PARAMETRO_INVALIDO", "CONFIGURACION", "Algún parámetro de la conexión no es válido.", ex.Message,
                "Revisa los valores de las propiedades (puerto, sslmode, encrypt…).", true), ex);
        var err = Clasificar(ex, etapa) ?? Generico(ex, etapa);
        return new(err, ex);
    }

    /// <summary>Errores de red comunes a todos los drivers (socket, DNS, timeout).</summary>
    protected static ErrorExploracion? ErrorRed(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException s)
                return s.SocketErrorCode switch
                {
                    SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => new ErrorExploracion("HOST_DESCONOCIDO", "CONEXION",
                        "No se encontró el servidor (el nombre del host no se resuelve).", Cadena(ex), "Revisa la propiedad host.", true),
                    SocketError.ConnectionRefused => new ErrorExploracion("CONEXION_RECHAZADA", "CONEXION",
                        "El servidor rechazó la conexión: no hay una base escuchando en ese host y puerto.", Cadena(ex), "Revisa host y port.", true),
                    SocketError.TimedOut or SocketError.HostUnreachable or SocketError.NetworkUnreachable => new ErrorExploracion("HOST_INALCANZABLE", "CONEXION",
                        "El servidor no responde (host inalcanzable o bloqueado por firewall).", Cadena(ex), "Revisa host, port y que haya ruta de red desde el servidor de la aplicación.", true),
                    _ => new ErrorExploracion("ERROR_RED", "CONEXION", "No se pudo llegar al servidor (host o puerto incorrectos, servidor apagado o firewall).", Cadena(ex), "Revisa host y port.", true),
                };
            if (e is TimeoutException)
                return new ErrorExploracion("TIMEOUT_CONEXION", "CONEXION", "Se agotó el tiempo de espera al conectar.", ex.Message,
                    "Revisa host y port, o que el servidor esté encendido y accesible.", true);
        }
        return null;
    }

    /// <summary>Mensajes de la excepción y de sus internas, sin repetir (los drivers suelen envolver la causa real).</summary>
    protected static string Cadena(Exception ex)
    {
        var msgs = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException)
            if (!string.IsNullOrWhiteSpace(e.Message) && !msgs.Any(m => m.Contains(e.Message.Trim()))) msgs.Add(e.Message.Trim());
        return string.Join(" → ", msgs);
    }

    private static ErrorExploracion Generico(Exception ex, string etapa) => etapa == "CONEXION"
        ? new("CONEXION_FALLIDA", "CONEXION", "No se pudo conectar a la base de datos.", Cadena(ex), "Revisa los parámetros de la conexión.", true)
        : new("ERROR_SQL", "CONSULTA", "La base de datos rechazó la consulta.", ex.Message, "Corrige la consulta y vuelve a ejecutarla.", false);

    /// <summary>Abre, ejecuta la operación y traduce cualquier error a <see cref="ExploracionException"/>.</summary>
    public async Task<T> Ejecutar<T>(ParametrosConexion p, string etapa, Func<DbConnection, Task<T>> op, CancellationToken ct)
    {
        await using var c = await AbrirAsync(p, ct);
        try { return await op(c); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { throw Error(ex, etapa); }
    }

    public Task<string?> ProbarAsync(ParametrosConexion p, CancellationToken ct) =>
        Ejecutar(p, "CONEXION", async c => (string?)$"{GetType().Name.Replace("Conector", "")} {c.ServerVersion}", ct);

    public Task<(IReadOnlyList<ColumnaResultado> Columnas, IReadOnlyList<object?[]> Filas, bool Truncado)> ConsultarAsync(
        ParametrosConexion p, string sql, int maxFilas, bool soloLectura, CancellationToken ct) =>
        Ejecutar(p, "CONSULTA", async c =>
        {
            await using var tx = await c.BeginTransactionAsync(ct);
            try
            {
                if (soloLectura) await SoloLecturaAsync(c, tx, ct);
                await using var cmd = Comando(c, sql);
                cmd.Transaction = tx;
                await using var r = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
                var columnas = Enumerable.Range(0, r.FieldCount).Select(i => new ColumnaResultado(r.GetName(i), TipoSeguro(r, i))).ToList();
                var filas = new List<object?[]>();
                var truncado = false;
                while (await r.ReadAsync(ct))
                {
                    if (filas.Count >= maxFilas) { truncado = true; break; }
                    var fila = new object?[r.FieldCount];
                    for (var i = 0; i < r.FieldCount; i++) fila[i] = Valor(r, i);
                    filas.Add(fila);
                }
                return ((IReadOnlyList<ColumnaResultado>)columnas, (IReadOnlyList<object?[]>)filas, truncado);
            }
            finally
            {
                // Siempre se revierte: la exploración nunca confirma cambios en la BD secundaria.
                try { await tx.RollbackAsync(CancellationToken.None); } catch { /* la conexión pudo cerrarse */ }
            }
        }, ct);

    protected DbCommand Comando(DbConnection c, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = Opciones.TimeoutConsultaSeg;
        Preparar(cmd);
        foreach (var (n, v) in parametros)
        {
            var prm = cmd.CreateParameter();
            prm.ParameterName = n;
            prm.Value = v ?? DBNull.Value;
            prm.DbType = DbType.String;
            cmd.Parameters.Add(prm);
        }
        return cmd;
    }

    protected async Task<List<object?[]>> FilasAsync(DbConnection c, string sql, CancellationToken ct, params (string, object?)[] parametros)
    {
        await using var cmd = Comando(c, sql, parametros);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var res = new List<object?[]>();
        while (await r.ReadAsync(ct) && res.Count < 5000)
        {
            var f = new object?[r.FieldCount];
            for (var i = 0; i < r.FieldCount; i++) f[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            res.Add(f);
        }
        return res;
    }

    private static string TipoSeguro(DbDataReader r, int i)
    {
        try { return r.GetDataTypeName(i); } catch { return "?"; }
    }

    /// <summary>Convierte el valor a algo serializable y legible en la interfaz.</summary>
    protected virtual object? Valor(DbDataReader r, int i)
    {
        object v;
        try
        {
            if (r.IsDBNull(i)) return null;
            v = r.GetValue(i);
        }
        catch (Exception)
        {
            try { return r.GetProviderSpecificValue(i)?.ToString(); } catch { return "(valor no representable)"; }
        }
        return Normalizar(v);
    }

    protected static object? Normalizar(object? v) => v switch
    {
        null or DBNull => null,
        string s => s.Length > 4000 ? s[..4000] + "…" : s,
        bool or int or short or byte or float or double => v,
        long l => Math.Abs(l) > 9007199254740991 ? l.ToString(CultureInfo.InvariantCulture) : l,
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString(dt.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly t => t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        TimeSpan ts => ts.ToString(),
        byte[] b => "0x" + Convert.ToHexString(b.Length > 64 ? b[..64] : b) + (b.Length > 64 ? $"… ({b.Length} bytes)" : ""),
        Guid g => g.ToString(),
        IEnumerable e => "{" + string.Join(", ", e.Cast<object?>().Take(50).Select(x => Normalizar(x)?.ToString() ?? "NULL")) + "}",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    protected static string? Texto(object? v) => v is null or DBNull ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
    protected static long? Largo(object? v) => v is null or DBNull ? null : Convert.ToInt64(v, CultureInfo.InvariantCulture);
    protected static int Entero(object? v) => v is null or DBNull ? 0 : Convert.ToInt32(v, CultureInfo.InvariantCulture);
    protected static bool Bool(object? v) => v is not (null or DBNull) && Convert.ToBoolean(v, CultureInfo.InvariantCulture);

    protected static ExploracionException TablaNoExiste(string esquema, string tabla) =>
        new(new ErrorExploracion("TABLA_NO_EXISTE", "CONSULTA", $"No se encontró la tabla o vista {esquema}.{tabla} (o el usuario no tiene permiso para verla).",
            null, "Revisa el nombre del esquema y de la tabla.", false));
}
