using System.Data.Common;
using System.Text;
using EtlControl.Application.Exploracion;
using Oracle.ManagedDataAccess.Client;

namespace EtlControl.Infrastructure.Exploracion;

public class ConectorOracle(OpcionesExploracion o) : ConectorBase(o)
{
    protected override DbConnection Crear(ParametrosConexion p)
    {
        var puerto = p.Puerto ?? 1521;
        var origen = p.Extra.GetValueOrDefault("data_source") ?? p.Extra.GetValueOrDefault("tns")
            ?? (p.Servicio is not null
                ? $"//{p.Host}:{puerto}/{p.Servicio}"
                : $"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST={p.Host})(PORT={puerto}))(CONNECT_DATA=(SID={p.Sid})))");
        var b = new OracleConnectionStringBuilder
        {
            DataSource = origen, UserID = p.Usuario, Password = p.Password,
            ConnectionTimeout = Opciones.TimeoutConexionSeg, Pooling = false,
        };
        return new OracleConnection(b.ConnectionString);
    }

    protected override void Preparar(DbCommand cmd)
    {
        if (cmd is OracleCommand oc) { oc.BindByName = true; oc.InitialLONGFetchSize = -1; }
    }

    protected override async Task SoloLecturaAsync(DbConnection c, DbTransaction tx, CancellationToken ct)
    {
        // Debe ser la primera sentencia de la transacción; si el servidor no lo permite, queda el ROLLBACK final como protección.
        try
        {
            await using var cmd = Comando(c, "SET TRANSACTION READ ONLY");
            cmd.Transaction = tx;
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (OracleException) { }
    }

    protected override object? Valor(DbDataReader r, int i)
    {
        // NUMBER puede exceder System.Decimal: se lee como OracleDecimal.
        if (r is OracleDataReader o && !o.IsDBNull(i) && o.GetProviderSpecificFieldType(i) == typeof(Oracle.ManagedDataAccess.Types.OracleDecimal))
        {
            var d = o.GetOracleDecimal(i);
            return d.IsInt && Math.Abs((double)d.Value) < 9007199254740991 ? (object)(long)d.Value : d.ToString();
        }
        return base.Valor(r, i);
    }

    protected override ErrorExploracion? Clasificar(Exception ex, string etapa)
    {
        if (ex is OracleException e)
        {
            // El driver administrado envuelve la causa (ORA-50201 + ORA-12514, socket…): se busca el código real en la cadena.
            var numero = e.Number;
            if (numero >= 50000)
            {
                if (ErrorRed(ex) is { } red) return red with { CodigoMotor = "ORA-" + numero };
                var interno = System.Text.RegularExpressions.Regex.Matches(Cadena(ex), @"ORA-(\d{5})")
                    .Select(m => int.Parse(m.Groups[1].Value)).LastOrDefault(n => n != e.Number);
                if (interno > 0) numero = interno;
            }
            var cod = "ORA-" + numero.ToString("00000");
            var msg = Cadena(ex);
            return numero switch
            {
                1017 or 1005 => new("AUTENTICACION", "CONEXION", "Usuario o contraseña incorrectos.", msg, "Revisa las propiedades user y password.", true, CodigoMotor: cod),
                28000 or 28001 => new("CUENTA_BLOQUEADA", "CONEXION", "La cuenta está bloqueada o su contraseña expiró.", msg, "Pide al DBA que la desbloquee o actualiza password.", true, CodigoMotor: cod),
                12154 or 12514 or 12505 or 12528 => new("SERVICIO_NO_EXISTE", "CONEXION", "El listener no conoce el servicio o SID indicado.", msg,
                    "Revisa service_name (o sid).", true, CodigoMotor: cod),
                12541 or 12543 or 12545 or 12170 or 12537 or 12560 or 12547 or 50232 or 50233 or 50250 => new("HOST_INALCANZABLE", "CONEXION",
                    "No se pudo llegar al listener de Oracle (host o puerto incorrectos, o firewall).", msg, "Revisa host y port.", true, CodigoMotor: cod),
                1013 => new("TIMEOUT_CONSULTA", "CONSULTA", "La consulta superó el tiempo máximo y se canceló.", msg, "Agrega filtros o reduce el volumen de la consulta.", false, CodigoMotor: cod),
                1031 or 1950 => new("SIN_PERMISOS", "CONSULTA", "El usuario de la conexión no tiene permiso sobre ese objeto.", msg,
                    "Usa un usuario con permisos de lectura o pide el GRANT al DBA.", false, CodigoMotor: cod),
                1456 => new("SOLO_LECTURA", "CONSULTA", "La exploración solo permite consultas de lectura; la sentencia intentó escribir.", msg,
                    "Usa SELECT. Los cambios en la BD los hace el motor ETL, no esta pantalla.", false, CodigoMotor: cod),
                _ when etapa == "CONEXION" => new("CONEXION_FALLIDA", "CONEXION", "No se pudo conectar a Oracle.", msg, "Revisa los parámetros de la conexión.", true, CodigoMotor: cod),
                _ => new("ERROR_SQL", "CONSULTA", "Oracle rechazó la consulta.", msg, "Corrige la consulta (sin ';' final) y vuelve a ejecutarla.", false, CodigoMotor: cod),
            };
        }
        return ErrorRed(ex);
    }

    public override async Task<IReadOnlyList<EsquemaBd>> EsquemasAsync(DbConnection c, ParametrosConexion p, CancellationToken ct)
    {
        List<object?[]> f;
        try
        {
            f = await FilasAsync(c, "SELECT username, CASE WHEN username = USER THEN 1 ELSE 0 END FROM all_users WHERE oracle_maintained = 'N' OR username = USER ORDER BY username", ct);
        }
        catch (OracleException ex) when (ex.Number == 904) // Oracle 11g: sin columna oracle_maintained
        {
            f = await FilasAsync(c, "SELECT username, CASE WHEN username = USER THEN 1 ELSE 0 END FROM all_users ORDER BY username", ct);
        }
        return f.Select(x => new EsquemaBd(Texto(x[0])!, Entero(x[1]) == 1)).ToList();
    }

    public override async Task<IReadOnlyList<TablaBd>> TablasAsync(DbConnection c, ParametrosConexion p, string? esquema, CancellationToken ct) =>
        (await FilasAsync(c, """
            SELECT t.owner, t.table_name, 'TABLE', t.num_rows, m.comments
            FROM all_tables t LEFT JOIN all_tab_comments m ON m.owner = t.owner AND m.table_name = t.table_name
            WHERE t.owner IN (NVL(:esq, USER), UPPER(NVL(:esq, USER))) AND t.nested = 'NO' AND t.secondary = 'N'
            UNION ALL
            SELECT v.owner, v.view_name, 'VIEW', NULL, m.comments
            FROM all_views v LEFT JOIN all_tab_comments m ON m.owner = v.owner AND m.table_name = v.view_name
            WHERE v.owner IN (NVL(:esq, USER), UPPER(NVL(:esq, USER)))
            ORDER BY 1, 2
            """, ct, ("esq", esquema))).Select(f => new TablaBd(Texto(f[0])!, Texto(f[1])!, Texto(f[2])!, Largo(f[3]), Texto(f[4]))).ToList();

    public override async Task<DdlTabla> DdlAsync(DbConnection c, string esquema, string tabla, CancellationToken ct)
    {
        var obj = (await FilasAsync(c, """
            SELECT owner, object_name, object_type FROM all_objects
            WHERE object_type IN ('TABLE', 'VIEW') AND owner IN (:esq, UPPER(:esq)) AND object_name IN (:tab, UPPER(:tab))
            ORDER BY CASE WHEN owner = :esq AND object_name = :tab THEN 0 ELSE 1 END
            """, ct, ("esq", esquema), ("tab", tabla))).FirstOrDefault() ?? throw TablaNoExiste(esquema, tabla);
        var (owner, nombre, tipo) = (Texto(obj[0])!, Texto(obj[1])!, Texto(obj[2])!);

        var cols = await FilasAsync(c, """
            SELECT c.column_id, c.column_name, c.data_type, c.data_length, c.data_precision, c.data_scale, c.char_length, c.char_used,
                   c.nullable, c.data_default, m.comments,
                   CASE WHEN EXISTS (SELECT 1 FROM all_constraints k JOIN all_cons_columns kc ON kc.owner = k.owner AND kc.constraint_name = k.constraint_name
                        WHERE k.owner = c.owner AND k.table_name = c.table_name AND k.constraint_type = 'P' AND kc.column_name = c.column_name) THEN 1 ELSE 0 END
            FROM all_tab_columns c
            LEFT JOIN all_col_comments m ON m.owner = c.owner AND m.table_name = c.table_name AND m.column_name = c.column_name
            WHERE c.owner = :own AND c.table_name = :tab ORDER BY c.column_id
            """, ct, ("own", owner), ("tab", nombre));
        var columnas = cols.Select(f => new ColumnaBd(Entero(f[0]), Texto(f[1])!, TipoOra(f), Texto(f[8]) == "Y",
            Texto(f[9])?.Trim(), Entero(f[11]) == 1, Texto(f[10]))).ToList();

        var avisos = new List<string>();
        string? ddl = null;
        try
        {
            try
            {
                await using var t = Comando(c, """
                    BEGIN
                      DBMS_METADATA.SET_TRANSFORM_PARAM(DBMS_METADATA.SESSION_TRANSFORM, 'STORAGE', FALSE);
                      DBMS_METADATA.SET_TRANSFORM_PARAM(DBMS_METADATA.SESSION_TRANSFORM, 'SEGMENT_ATTRIBUTES', FALSE);
                      DBMS_METADATA.SET_TRANSFORM_PARAM(DBMS_METADATA.SESSION_TRANSFORM, 'SQLTERMINATOR', TRUE);
                    END;
                    """);
                await t.ExecuteNonQueryAsync(ct);
            }
            catch (OracleException) { }
            ddl = Texto((await FilasAsync(c, "SELECT DBMS_METADATA.GET_DDL(:tipo, :nom, :own) FROM dual", ct, ("tipo", tipo), ("nom", nombre), ("own", owner))).First()[0])?.Trim();
            if (tipo == "TABLE")
            {
                // Solo índices propios (no los de PK/UNIQUE ni los de LOB, que ya van implícitos en el CREATE TABLE).
                foreach (var i in await IndicesPropiosAsync(c, owner, nombre, ct))
                    ddl += "\n\n" + Texto((await FilasAsync(c, "SELECT DBMS_METADATA.GET_DDL('INDEX', :nom, :own) FROM dual", ct, ("nom", Texto(i[0])), ("own", owner))).First()[0])?.Trim();
            }
            try
            {
                var com = await FilasAsync(c, "SELECT DBMS_METADATA.GET_DEPENDENT_DDL('COMMENT', :nom, :own) FROM dual", ct, ("nom", nombre), ("own", owner));
                if (Texto(com.First()[0]) is { } cm) ddl += "\n\n" + cm.Trim();
            }
            catch (OracleException) { /* ORA-31608: sin comentarios */ }
            avisos.Add("DDL generado por DBMS_METADATA.");
        }
        catch (OracleException ex)
        {
            avisos.Add($"DBMS_METADATA no disponible para este usuario ({ex.Number}); DDL reconstruido desde ALL_TAB_COLUMNS y ALL_CONSTRAINTS.");
            ddl = tipo == "VIEW" ? await VistaAsync(c, owner, nombre, ct) : await ReconstruirAsync(c, owner, nombre, cols, ct);
        }
        return new DdlTabla(owner, nombre, tipo, columnas, ddl ?? "", avisos);
    }

    private async Task<string> VistaAsync(DbConnection c, string owner, string nombre, CancellationToken ct)
    {
        var t = Texto((await FilasAsync(c, "SELECT text FROM all_views WHERE owner = :own AND view_name = :nom", ct, ("own", owner), ("nom", nombre))).FirstOrDefault()?[0]);
        return $"CREATE OR REPLACE VIEW \"{owner}\".\"{nombre}\" AS\n{t?.Trim()};";
    }

    private async Task<string> ReconstruirAsync(DbConnection c, string owner, string nombre, List<object?[]> cols, CancellationToken ct)
    {
        var lineas = cols.Select(f =>
        {
            var l = $"\t\"{Texto(f[1])}\" {TipoOra(f)}";
            if (Texto(f[9])?.Trim() is { Length: > 0 } def) l += $" DEFAULT {def}";
            if (Texto(f[8]) == "N") l += " NOT NULL";
            return l;
        }).ToList();
        var cons = await FilasAsync(c, """
            SELECT k.constraint_name, k.constraint_type, k.search_condition, k.r_owner, k.r_constraint_name, k.delete_rule, k.generated,
                   (SELECT LISTAGG('"' || kc.column_name || '"', ', ') WITHIN GROUP (ORDER BY kc.position) FROM all_cons_columns kc
                     WHERE kc.owner = k.owner AND kc.constraint_name = k.constraint_name),
                   (SELECT r.owner || '"."' || r.table_name FROM all_constraints r WHERE r.owner = k.r_owner AND r.constraint_name = k.r_constraint_name),
                   (SELECT LISTAGG('"' || rc.column_name || '"', ', ') WITHIN GROUP (ORDER BY rc.position) FROM all_cons_columns rc
                     WHERE rc.owner = k.r_owner AND rc.constraint_name = k.r_constraint_name)
            FROM all_constraints k WHERE k.owner = :own AND k.table_name = :nom AND k.constraint_type IN ('P', 'U', 'R', 'C')
            ORDER BY DECODE(k.constraint_type, 'P', 0, 'U', 1, 'C', 2, 3), k.constraint_name
            """, ct, ("own", owner), ("nom", nombre));
        foreach (var k in cons)
        {
            var tipo = Texto(k[1]);
            var cond = Texto(k[2]);
            if (tipo == "C" && Texto(k[6]) == "GENERATED NAME" && cond?.EndsWith("IS NOT NULL") == true) continue; // NOT NULL ya va en la columna
            lineas.Add(tipo switch
            {
                "P" => $"\tCONSTRAINT \"{Texto(k[0])}\" PRIMARY KEY ({Texto(k[7])})",
                "U" => $"\tCONSTRAINT \"{Texto(k[0])}\" UNIQUE ({Texto(k[7])})",
                "C" => $"\tCONSTRAINT \"{Texto(k[0])}\" CHECK ({cond})",
                _ => $"\tCONSTRAINT \"{Texto(k[0])}\" FOREIGN KEY ({Texto(k[7])}) REFERENCES \"{Texto(k[8])}\" ({Texto(k[9])})"
                     + (Texto(k[5]) is { } dr && dr != "NO ACTION" ? " ON DELETE " + dr : ""),
            });
        }
        var sb = new StringBuilder($"CREATE TABLE \"{owner}\".\"{nombre}\" (\n{string.Join(",\n", lineas)}\n);\n");
        foreach (var i in await IndicesPropiosAsync(c, owner, nombre, ct))
            sb.Append($"CREATE {(Texto(i[1]) == "UNIQUE" ? "UNIQUE " : "")}INDEX \"{Texto(i[0])}\" ON \"{owner}\".\"{nombre}\" ({Texto(i[2])});\n");
        return sb.ToString();
    }

    private Task<List<object?[]>> IndicesPropiosAsync(DbConnection c, string owner, string nombre, CancellationToken ct) =>
        FilasAsync(c, """
            SELECT i.index_name, i.uniqueness,
                   (SELECT LISTAGG('"' || ic.column_name || '"' || DECODE(ic.descend, 'DESC', ' DESC'), ', ') WITHIN GROUP (ORDER BY ic.column_position)
                      FROM all_ind_columns ic WHERE ic.index_owner = i.owner AND ic.index_name = i.index_name)
            FROM all_indexes i
            WHERE i.table_owner = :own AND i.table_name = :nom AND i.index_type <> 'LOB'
              AND NOT EXISTS (SELECT 1 FROM all_constraints k WHERE k.owner = i.table_owner AND k.index_name = i.index_name)
            ORDER BY i.index_name
            """, ct, ("own", owner), ("nom", nombre));

    private static string TipoOra(object?[] f)
    {
        var t = Texto(f[2])!;
        return t switch
        {
            "VARCHAR2" or "NVARCHAR2" or "CHAR" or "NCHAR" => $"{t}({Entero(f[6])}{(t.StartsWith('N') ? "" : Texto(f[7]) == "C" ? " CHAR" : " BYTE")})",
            "NUMBER" when f[4] is null && f[5] is null => "NUMBER",
            "NUMBER" when f[4] is null => $"NUMBER(*,{Entero(f[5])})",
            "NUMBER" => Entero(f[5]) == 0 ? $"NUMBER({Entero(f[4])})" : $"NUMBER({Entero(f[4])},{Entero(f[5])})",
            "RAW" => $"RAW({Entero(f[3])})",
            "FLOAT" => $"FLOAT({Entero(f[4])})",
            _ => t,
        };
    }
}
