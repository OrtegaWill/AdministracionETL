using System.Data.Common;
using System.Text;
using EtlControl.Application.Exploracion;
using Npgsql;

namespace EtlControl.Infrastructure.Exploracion;

public class ConectorPostgres(OpcionesExploracion o) : ConectorBase(o)
{
    protected override DbConnection Crear(ParametrosConexion p)
    {
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = p.Host, Port = p.Puerto ?? 5432, Database = p.Base, Username = p.Usuario, Password = p.Password,
            Timeout = Opciones.TimeoutConexionSeg, CommandTimeout = Opciones.TimeoutConsultaSeg,
            ApplicationName = "ETL Control Manager (Exploracion)", Pooling = false,
        };
        if (p.Extra.TryGetValue("sslmode", out var ssl))
            b.SslMode = Enum.TryParse<SslMode>(ssl.Replace("-", ""), true, out var m) ? m
                : throw new ArgumentException($"sslmode '{ssl}' no es válido (disable, allow, prefer, require, verify-ca, verify-full).");
        return new NpgsqlConnection(b.ConnectionString);
    }

    protected override async Task SoloLecturaAsync(DbConnection c, DbTransaction tx, CancellationToken ct)
    {
        await using var cmd = Comando(c, "SET TRANSACTION READ ONLY");
        cmd.Transaction = tx;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    protected override ErrorExploracion? Clasificar(Exception ex, string etapa)
    {
        if (ex is PostgresException pg)
        {
            var cod = pg.SqlState;
            return cod switch
            {
                "28P01" or "28000" => new("AUTENTICACION", "CONEXION", "Usuario o contraseña incorrectos (o el usuario no tiene permiso para entrar).", pg.MessageText,
                    "Revisa las propiedades user y password.", true, CodigoMotor: cod),
                "3D000" => new("BASE_NO_EXISTE", "CONEXION", "La base de datos indicada no existe en el servidor.", pg.MessageText,
                    "Revisa la propiedad database (o db_name).", true, CodigoMotor: cod),
                "53300" => new("DEMASIADAS_CONEXIONES", "CONEXION", "El servidor no acepta más conexiones.", pg.MessageText, "Intenta más tarde.", false, CodigoMotor: cod),
                "57014" => new("TIMEOUT_CONSULTA", "CONSULTA", "La consulta superó el tiempo máximo y se canceló.", pg.MessageText,
                    "Agrega filtros o reduce el volumen de la consulta.", false, CodigoMotor: cod),
                "25006" => new("SOLO_LECTURA", "CONSULTA", "La exploración solo permite consultas de lectura; la sentencia intentó escribir.", pg.MessageText,
                    "Usa SELECT. Los cambios en la BD destino los hace el motor ETL, no esta pantalla.", false, CodigoMotor: cod),
                "42501" => new("SIN_PERMISOS", "CONSULTA", "El usuario de la conexión no tiene permiso sobre ese objeto.", pg.MessageText,
                    "Usa un usuario con permisos de lectura o pide el GRANT al DBA.", false, CodigoMotor: cod),
                _ when cod.StartsWith("08") => new("CONEXION_FALLIDA", "CONEXION", "Se perdió o rechazó la conexión con el servidor.", pg.MessageText,
                    "Revisa los parámetros de la conexión.", true, CodigoMotor: cod),
                _ => new("ERROR_SQL", "CONSULTA", "PostgreSQL rechazó la consulta.", $"{pg.MessageText}{(pg.Position > 0 ? $" (posición {pg.Position})" : "")}",
                    "Corrige la consulta y vuelve a ejecutarla.", false, CodigoMotor: cod),
            };
        }
        return ErrorRed(ex);
    }

    public override async Task<IReadOnlyList<EsquemaBd>> EsquemasAsync(DbConnection c, ParametrosConexion p, CancellationToken ct) =>
        (await FilasAsync(c, """
            SELECT n.nspname, pg_get_userbyid(n.nspowner) = current_user
            FROM pg_namespace n
            WHERE n.nspname NOT IN ('information_schema') AND n.nspname NOT LIKE 'pg\_%'
              AND has_schema_privilege(n.oid, 'USAGE')
            ORDER BY 1
            """, ct)).Select(f => new EsquemaBd(Texto(f[0])!, Bool(f[1]))).ToList();

    public override async Task<IReadOnlyList<TablaBd>> TablasAsync(DbConnection c, ParametrosConexion p, string? esquema, CancellationToken ct) =>
        (await FilasAsync(c, """
            SELECT n.nspname, c.relname,
                   CASE c.relkind WHEN 'v' THEN 'VIEW' WHEN 'm' THEN 'MATERIALIZED VIEW' WHEN 'f' THEN 'FOREIGN TABLE' ELSE 'TABLE' END,
                   CASE WHEN c.relkind IN ('r','p','m') AND c.reltuples >= 0 THEN c.reltuples::bigint END,
                   obj_description(c.oid, 'pg_class')
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r','p','v','m','f') AND NOT c.relispartition
              AND (CASE WHEN @esq IS NULL THEN n.nspname NOT IN ('information_schema') AND n.nspname NOT LIKE 'pg\_%' ELSE n.nspname = @esq END)
            ORDER BY 1, 2
            """, ct, ("esq", esquema))).Select(f => new TablaBd(Texto(f[0])!, Texto(f[1])!, Texto(f[2])!, Largo(f[3]), Texto(f[4]))).ToList();

    public override async Task<DdlTabla> DdlAsync(DbConnection c, string esquema, string tabla, CancellationToken ct)
    {
        // Coincidencia exacta y, si no, sin distinguir mayúsculas.
        var obj = (await FilasAsync(c, """
            SELECT c.oid::bigint, c.relkind::text, n.nspname, c.relname, quote_ident(n.nspname) || '.' || quote_ident(c.relname),
                   obj_description(c.oid, 'pg_class')
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r','p','v','m','f') AND lower(n.nspname) = lower(@esq) AND lower(c.relname) = lower(@tab)
            ORDER BY (n.nspname = @esq AND c.relname = @tab) DESC
            LIMIT 1
            """, ct, ("esq", esquema), ("tab", tabla))).FirstOrDefault() ?? throw TablaNoExiste(esquema, tabla);
        var oid = Convert.ToInt64(obj[0]);
        var kind = Texto(obj[1]);
        var nombreQ = Texto(obj[4])!;
        var tipo = kind switch { "v" => "VIEW", "m" => "MATERIALIZED VIEW", "f" => "FOREIGN TABLE", _ => "TABLE" };

        var cols = (await FilasAsync(c, """
            SELECT a.attnum::int, a.attname, quote_ident(a.attname), format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
                   pg_get_expr(d.adbin, d.adrelid), a.attidentity::text, a.attgenerated::text, col_description(a.attrelid, a.attnum),
                   EXISTS (SELECT 1 FROM pg_constraint k WHERE k.conrelid = a.attrelid AND k.contype = 'p' AND a.attnum = ANY (k.conkey))
            FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE a.attrelid = @oid::bigint::oid AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY a.attnum
            """, ct, ("oid", oid.ToString()))).ToList();
        var columnas = cols.Select(f => new ColumnaBd(Entero(f[0]), Texto(f[1])!, Texto(f[3])!, Bool(f[4]),
            Texto(f[7]) is "s" ? null : Texto(f[5]), Bool(f[9]), Texto(f[8]))).ToList();

        var sb = new StringBuilder();
        if (kind is "v" or "m")
        {
            var def = Texto((await FilasAsync(c, "SELECT pg_get_viewdef(@oid::bigint::oid, true)", ct, ("oid", oid.ToString()))).First()[0]);
            sb.Append(kind == "v" ? "CREATE OR REPLACE VIEW " : "CREATE MATERIALIZED VIEW ").Append(nombreQ).Append(" AS\n").Append(def?.TrimEnd());
            if (!sb.ToString().EndsWith(';')) sb.Append(';');
            sb.Append('\n');
        }
        else
        {
            var lineas = cols.Select(f =>
            {
                var l = $"\t{Texto(f[2])} {Texto(f[3])}";
                var expr = Texto(f[5]);
                l += Texto(f[6]) switch { "a" => " GENERATED ALWAYS AS IDENTITY", "d" => " GENERATED BY DEFAULT AS IDENTITY", _ => "" };
                if (Texto(f[7]) == "s") l += $" GENERATED ALWAYS AS ({expr}) STORED";
                else if (Texto(f[7]) == "v") l += $" GENERATED ALWAYS AS ({expr}) VIRTUAL";
                else if (expr is not null) l += $" DEFAULT {expr}";
                if (!Bool(f[4])) l += " NOT NULL";
                return l;
            }).ToList();
            var cons = await FilasAsync(c, """
                SELECT quote_ident(conname), pg_get_constraintdef(oid, true)
                FROM pg_constraint WHERE conrelid = @oid::bigint::oid AND contype IN ('p','u','c','f','x')
                ORDER BY CASE contype WHEN 'p' THEN 0 WHEN 'u' THEN 1 WHEN 'c' THEN 2 WHEN 'f' THEN 3 ELSE 4 END, conname
                """, ct, ("oid", oid.ToString()));
            lineas.AddRange(cons.Select(f => $"\tCONSTRAINT {Texto(f[0])} {Texto(f[1])}"));
            sb.Append($"CREATE {(kind == "f" ? "FOREIGN " : "")}TABLE ").Append(nombreQ).Append(" (\n").Append(string.Join(",\n", lineas)).Append("\n)");
            if (kind == "p")
            {
                var part = Texto((await FilasAsync(c, "SELECT pg_get_partkeydef(@oid::bigint::oid)", ct, ("oid", oid.ToString()))).First()[0]);
                if (part is not null) sb.Append(" PARTITION BY ").Append(part);
            }
            sb.Append(";\n");
            var indices = await FilasAsync(c, """
                SELECT pg_get_indexdef(i.indexrelid) FROM pg_index i
                WHERE i.indrelid = @oid::bigint::oid AND NOT EXISTS (SELECT 1 FROM pg_constraint k WHERE k.conindid = i.indexrelid AND k.conrelid = i.indrelid)
                ORDER BY 1
                """, ct, ("oid", oid.ToString()));
            foreach (var i in indices) sb.Append(Texto(i[0])).Append(";\n");
        }
        if (Texto(obj[5]) is { } com) sb.Append($"\nCOMMENT ON {(kind == "v" ? "VIEW" : kind == "m" ? "MATERIALIZED VIEW" : "TABLE")} {nombreQ} IS {Literal(com)};\n");
        foreach (var f in cols.Where(f => Texto(f[8]) is not null))
            sb.Append($"COMMENT ON COLUMN {nombreQ}.{Texto(f[2])} IS {Literal(Texto(f[8])!)};\n");
        return new DdlTabla(Texto(obj[2])!, Texto(obj[3])!, tipo, columnas, sb.ToString(),
            ["DDL reconstruido desde el catálogo (pg_catalog): no incluye permisos, triggers ni propietario."]);
    }

    private static string Literal(string s) => "'" + s.Replace("'", "''") + "'";
}
