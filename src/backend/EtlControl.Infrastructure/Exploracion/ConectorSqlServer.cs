using System.Data.Common;
using System.Text;
using EtlControl.Application.Exploracion;
using Microsoft.Data.SqlClient;

namespace EtlControl.Infrastructure.Exploracion;

public class ConectorSqlServer(OpcionesExploracion o) : ConectorBase(o)
{
    protected override DbConnection Crear(ParametrosConexion p)
    {
        var servidor = p.Host + (p.Instancia is null ? "" : "\\" + p.Instancia) + (p.Puerto is null ? "" : "," + p.Puerto);
        var b = new SqlConnectionStringBuilder
        {
            DataSource = servidor, InitialCatalog = p.Base, UserID = p.Usuario, Password = p.Password,
            ConnectTimeout = Opciones.TimeoutConexionSeg, CommandTimeout = Opciones.TimeoutConsultaSeg,
            ApplicationName = "ETL Control Manager (Exploracion)", Pooling = false,
            // Por defecto se acepta el certificado del servidor (habitual en servidores internos); se puede cambiar con las propiedades.
            Encrypt = SqlConnectionEncryptOption.Optional, TrustServerCertificate = true,
        };
        if (p.Extra.TryGetValue("encrypt", out var enc))
            b.Encrypt = enc.Trim().ToLowerInvariant() switch
            {
                "true" or "yes" or "mandatory" or "si" => SqlConnectionEncryptOption.Mandatory,
                "false" or "no" or "optional" => SqlConnectionEncryptOption.Optional,
                "strict" => SqlConnectionEncryptOption.Strict,
                _ => throw new ArgumentException($"encrypt '{enc}' no es válido (true, false o strict)."),
            };
        if (p.Extra.TryGetValue("trust_server_certificate", out var trust))
            b.TrustServerCertificate = trust.Trim().ToLowerInvariant() is "true" or "yes" or "si" or "1";
        return new SqlConnection(b.ConnectionString);
    }

    protected override ErrorExploracion? Clasificar(Exception ex, string etapa)
    {
        if (ex is SqlException s)
        {
            var cod = s.Number.ToString();
            return s.Number switch
            {
                18456 or 18452 => new("AUTENTICACION", "CONEXION", "Usuario o contraseña incorrectos.", s.Message, "Revisa las propiedades user y password.", true, CodigoMotor: cod),
                18486 or 18487 or 18488 => new("CUENTA_BLOQUEADA", "CONEXION", "La cuenta está bloqueada o su contraseña expiró.", s.Message, "Pide al DBA que la desbloquee o actualiza password.", true, CodigoMotor: cod),
                4060 => new("BASE_NO_EXISTE", "CONEXION", "No se pudo abrir la base de datos indicada (no existe o el usuario no tiene acceso).", s.Message,
                    "Revisa la propiedad database (o db_name).", true, CodigoMotor: cod),
                -2 when etapa == "CONSULTA" => new("TIMEOUT_CONSULTA", "CONSULTA", "La consulta superó el tiempo máximo y se canceló.", s.Message,
                    "Agrega filtros o reduce el volumen de la consulta.", false, CodigoMotor: cod),
                -2 => new("TIMEOUT_CONEXION", "CONEXION", "Se agotó el tiempo de espera al conectar.", s.Message, "Revisa host, port e instance.", true, CodigoMotor: cod),
                53 or 40 or -1 or 2 or 26 or 1225 or 10060 or 10061 or 11001 or 11004 => new("HOST_INALCANZABLE", "CONEXION",
                    "No se pudo llegar al servidor SQL Server (host, puerto o instancia incorrectos, o firewall).", s.Message,
                    "Revisa host, port e instance.", true, CodigoMotor: cod),
                229 or 230 or 262 or 297 => new("SIN_PERMISOS", "CONSULTA", "El usuario de la conexión no tiene permiso sobre ese objeto.", s.Message,
                    "Usa un usuario con permisos de lectura o pide el GRANT al DBA.", false, CodigoMotor: cod),
                _ when etapa == "CONEXION" && s.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase) => new("CERTIFICADO_TLS", "CONEXION",
                    "El certificado TLS del servidor no es de confianza.", s.Message, "Agrega la propiedad trust_server_certificate=true o encrypt=false.", true, CodigoMotor: cod),
                _ when etapa == "CONEXION" && ErrorRed(ex) is { } red => red with { CodigoMotor = cod },
                _ when etapa == "CONEXION" => new("CONEXION_FALLIDA", "CONEXION", "No se pudo conectar a SQL Server.", Cadena(ex), "Revisa los parámetros de la conexión.", true, CodigoMotor: cod),
                _ => new("ERROR_SQL", "CONSULTA", "SQL Server rechazó la consulta.", $"{s.Message} (línea {s.LineNumber})",
                    "Corrige la consulta y vuelve a ejecutarla.", false, CodigoMotor: cod),
            };
        }
        return ErrorRed(ex);
    }

    public override async Task<IReadOnlyList<EsquemaBd>> EsquemasAsync(DbConnection c, ParametrosConexion p, CancellationToken ct) =>
        (await FilasAsync(c, """
            SELECT s.name, CAST(CASE WHEN s.name = SCHEMA_NAME() THEN 1 ELSE 0 END AS bit)
            FROM sys.schemas s
            WHERE s.name NOT IN ('sys', 'INFORMATION_SCHEMA', 'guest') AND s.name NOT LIKE 'db[_]%'
            ORDER BY s.name
            """, ct)).Select(f => new EsquemaBd(Texto(f[0])!, Bool(f[1]))).ToList();

    public override async Task<IReadOnlyList<TablaBd>> TablasAsync(DbConnection c, ParametrosConexion p, string? esquema, CancellationToken ct) =>
        (await FilasAsync(c, """
            SELECT s.name, o.name, CASE o.type WHEN 'U' THEN 'TABLE' ELSE 'VIEW' END,
                   (SELECT SUM(pt.rows) FROM sys.partitions pt WHERE pt.object_id = o.object_id AND pt.index_id IN (0, 1)),
                   CAST(ep.value AS nvarchar(4000))
            FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
            LEFT JOIN sys.extended_properties ep ON ep.class = 1 AND ep.major_id = o.object_id AND ep.minor_id = 0 AND ep.name = 'MS_Description'
            WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND (@esq IS NULL OR s.name = @esq)
            ORDER BY s.name, o.name
            """, ct, ("@esq", esquema))).Select(f => new TablaBd(Texto(f[0])!, Texto(f[1])!, Texto(f[2])!, Largo(f[3]), Texto(f[4]))).ToList();

    public override async Task<DdlTabla> DdlAsync(DbConnection c, string esquema, string tabla, CancellationToken ct)
    {
        var obj = (await FilasAsync(c, """
            SELECT o.object_id, o.type, s.name, o.name, OBJECT_DEFINITION(o.object_id)
            FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE o.type IN ('U', 'V') AND s.name = @esq AND o.name = @tab
            """, ct, ("@esq", esquema), ("@tab", tabla))).FirstOrDefault() ?? throw TablaNoExiste(esquema, tabla);
        var oid = Convert.ToInt32(obj[0]);
        var esVista = Texto(obj[1])!.Trim() == "V";
        var nombreQ = $"[{Texto(obj[2])}].[{Texto(obj[3])}]";

        var cols = await FilasAsync(c, """
            SELECT c.column_id, c.name, t.name, c.max_length, c.precision, c.scale, c.is_nullable, c.is_identity,
                   CAST(ic.seed_value AS nvarchar(50)), CAST(ic.increment_value AS nvarchar(50)), dc.definition, dc.name, cc.definition,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM sys.index_columns x JOIN sys.indexes i ON i.object_id = x.object_id AND i.index_id = x.index_id
                        WHERE i.is_primary_key = 1 AND x.object_id = c.object_id AND x.column_id = c.column_id) THEN 1 ELSE 0 END AS bit),
                   CAST(ep.value AS nvarchar(4000))
            FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
            LEFT JOIN sys.identity_columns ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
            LEFT JOIN sys.default_constraints dc ON dc.object_id = c.default_object_id
            LEFT JOIN sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
            LEFT JOIN sys.extended_properties ep ON ep.class = 1 AND ep.major_id = c.object_id AND ep.minor_id = c.column_id AND ep.name = 'MS_Description'
            WHERE c.object_id = @oid ORDER BY c.column_id
            """, ct, ("@oid", oid.ToString()));
        var columnas = cols.Select(f => new ColumnaBd(Entero(f[0]), Texto(f[1])!, TipoSql(f), Bool(f[6]), Texto(f[10]), Bool(f[13]), Texto(f[14]))).ToList();

        var sb = new StringBuilder();
        if (esVista) sb.Append(Texto(obj[4])?.Trim()).Append("\nGO\n");
        else
        {
            var lineas = cols.Select(f =>
            {
                if (Texto(f[12]) is { } calc) return $"\t[{Texto(f[1])}] AS {calc}";
                var l = $"\t[{Texto(f[1])}] {TipoSql(f)}";
                if (Bool(f[7])) l += $" IDENTITY({Texto(f[8])},{Texto(f[9])})";
                l += Bool(f[6]) ? " NULL" : " NOT NULL";
                if (Texto(f[10]) is { } def) l += $" CONSTRAINT [{Texto(f[11])}] DEFAULT {def}";
                return l;
            }).ToList();
            var indices = await FilasAsync(c, """
                SELECT i.name, i.is_primary_key, i.is_unique_constraint, i.is_unique, i.type_desc,
                       STRING_AGG(QUOTENAME(c.name) + CASE WHEN ic.is_descending_key = 1 THEN ' DESC' ELSE '' END, ', ') WITHIN GROUP (ORDER BY ic.key_ordinal)
                FROM sys.indexes i
                JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.object_id = @oid AND i.type > 0
                GROUP BY i.name, i.is_primary_key, i.is_unique_constraint, i.is_unique, i.type_desc
                ORDER BY i.is_primary_key DESC, i.name
                """, ct, ("@oid", oid.ToString()));
            foreach (var i in indices.Where(i => Bool(i[1]) || Bool(i[2])))
                lineas.Add($"\tCONSTRAINT [{Texto(i[0])}] {(Bool(i[1]) ? "PRIMARY KEY" : "UNIQUE")} {Texto(i[4])} ({Texto(i[5])})");
            var checks = await FilasAsync(c, "SELECT name, definition FROM sys.check_constraints WHERE parent_object_id = @oid ORDER BY name", ct, ("@oid", oid.ToString()));
            lineas.AddRange(checks.Select(k => $"\tCONSTRAINT [{Texto(k[0])}] CHECK {Texto(k[1])}"));
            var fks = await FilasAsync(c, """
                SELECT fk.name,
                       STRING_AGG(QUOTENAME(pc.name), ', ') WITHIN GROUP (ORDER BY fkc.constraint_column_id),
                       QUOTENAME(rs.name) + '.' + QUOTENAME(rt.name),
                       STRING_AGG(QUOTENAME(rc.name), ', ') WITHIN GROUP (ORDER BY fkc.constraint_column_id),
                       fk.delete_referential_action_desc, fk.update_referential_action_desc
                FROM sys.foreign_keys fk
                JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
                JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
                JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
                JOIN sys.objects rt ON rt.object_id = fk.referenced_object_id JOIN sys.schemas rs ON rs.schema_id = rt.schema_id
                WHERE fk.parent_object_id = @oid
                GROUP BY fk.name, rs.name, rt.name, fk.delete_referential_action_desc, fk.update_referential_action_desc
                ORDER BY fk.name
                """, ct, ("@oid", oid.ToString()));
            lineas.AddRange(fks.Select(k =>
            {
                var l = $"\tCONSTRAINT [{Texto(k[0])}] FOREIGN KEY ({Texto(k[1])}) REFERENCES {Texto(k[2])} ({Texto(k[3])})";
                if (Texto(k[4]) is { } del && del != "NO_ACTION") l += " ON DELETE " + del.Replace('_', ' ');
                if (Texto(k[5]) is { } upd && upd != "NO_ACTION") l += " ON UPDATE " + upd.Replace('_', ' ');
                return l;
            }));
            sb.Append("CREATE TABLE ").Append(nombreQ).Append(" (\n").Append(string.Join(",\n", lineas)).Append("\n);\nGO\n");
            foreach (var i in indices.Where(i => !Bool(i[1]) && !Bool(i[2])))
                sb.Append($"CREATE {(Bool(i[3]) ? "UNIQUE " : "")}{Texto(i[4])} INDEX [{Texto(i[0])}] ON {nombreQ} ({Texto(i[5])});\n");
        }
        return new DdlTabla(Texto(obj[2])!, Texto(obj[3])!, esVista ? "VIEW" : "TABLE", columnas, sb.ToString(),
            ["DDL reconstruido desde el catálogo (sys.*): no incluye permisos, triggers, particiones ni opciones de almacenamiento."]);
    }

    private static string TipoSql(object?[] f)
    {
        var t = Texto(f[2])!;
        var len = Entero(f[3]);
        return t switch
        {
            "varchar" or "char" or "varbinary" or "binary" => $"{t}({(len == -1 ? "max" : len.ToString())})",
            "nvarchar" or "nchar" => $"{t}({(len == -1 ? "max" : (len / 2).ToString())})",
            "decimal" or "numeric" => $"{t}({Entero(f[4])},{Entero(f[5])})",
            "datetime2" or "time" or "datetimeoffset" => $"{t}({Entero(f[5])})",
            _ => t,
        };
    }
}
