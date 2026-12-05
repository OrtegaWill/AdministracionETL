using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using EtlControl.Application.Exploracion;

namespace EtlControl.Integration.Tests;

// Módulo de Exploración ETL: la propia BD de pruebas hace de conexión secundaria PostgreSQL.
[Collection("bd")]
public class ExploracionTests(BdFixture f)
{
    private static async Task<JsonNode> Json(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    private async Task<long> CrearConexionAsync(string clave, string password = "postgres", int? puerto = null, string tipo = "POSTGRESQL")
    {
        var r = await f.Cliente().PostAsJsonAsync("/api/conexiones", new
        {
            claveConexion = clave, nombre = clave, tipoConexion = tipo, activo = true,
            propiedades = new[]
            {
                new { nombrePropiedad = "host", valorPropiedad = f.Host },
                new { nombrePropiedad = "port", valorPropiedad = (puerto ?? f.Puerto).ToString() },
                new { nombrePropiedad = "db_name", valorPropiedad = "etl_control" },
                new { nombrePropiedad = "user", valorPropiedad = "postgres" },
                new { nombrePropiedad = "password", valorPropiedad = password },
            },
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await Json(r))["idConexion"]!.GetValue<long>();
    }

    private async Task<long> IdConexionAsync(string clave) =>
        (await Json(await f.Cliente().GetAsync($"/api/conexiones?buscar={clave}")))["items"]!.AsArray()
            .First(x => x!["claveConexion"]!.GetValue<string>() == clave)!["idConexion"]!.GetValue<long>();

    // Otras pruebas replican configuraciones DEMO con la misma clave en otros procesos: se toma la original (id menor).
    private async Task<long> IdConfiguracionAsync(string clave) =>
        (await Json(await f.Cliente().GetAsync($"/api/configuraciones?buscar={clave}&orden=id")))["items"]!.AsArray()
            .First(x => x!["claveEntidad"]!.GetValue<string>() == clave)!["idConfiguracion"]!.GetValue<long>();

    private Task<HttpResponseMessage> Consultar(long idConexion, string sql, int? max = null, object? parametros = null) =>
        f.Cliente().PostAsJsonAsync($"/api/exploracion/conexiones/{idConexion}/consulta", new { sql, maxFilas = max, parametros });

    [Fact]
    public async Task Contexto_propone_LAST_DELTA_desde_el_ultimo_checkpoint()
    {
        var id = await IdConfiguracionAsync("DEMO_EXT_VENTAS_CABECERA");
        var j = await Json(await f.Cliente().GetAsync($"/api/exploracion/configuraciones/{id}"));
        Assert.Contains(":LAST_DELTA", j["queryOrigen"]!.GetValue<string>());
        var p = j["parametros"]!.AsArray().Single()!;
        Assert.Equal("LAST_DELTA", p["nombre"]!.GetValue<string>());
        // Otra prueba puede editar el checkpoint (D5): se compara con el más reciente.
        var ultimo = (await Json(await f.Cliente().GetAsync($"/api/monitoreo/configuraciones/{id}/historial")))["checkpoints"]!.AsArray()
            .First(k => k!["esUltimo"]!.GetValue<bool>())!["valorDelta"]!.GetValue<string>();
        Assert.Equal(ultimo, p["valorSugerido"]!.GetValue<string>());
        Assert.StartsWith("Último checkpoint", p["origen"]!.GetValue<string>());
        Assert.True(j["origen"]!["soportada"]!.GetValue<bool>());
        Assert.Empty(j["origen"]!["faltantes"]!.AsArray());
        Assert.Null(j["origen"]!["password"]); // las credenciales no viajan a la interfaz
    }

    [Fact]
    public async Task Configuracion_sin_query_sugiere_select_del_objeto_origen()
    {
        var id = await IdConfiguracionAsync("DEMO_EXT_POLIZAS");
        var j = await Json(await f.Cliente().GetAsync($"/api/exploracion/configuraciones/{id}"));
        Assert.Null(j["queryOrigen"]);
        Assert.Equal("SELECT * FROM FIN.POLIZAS", j["consultaSugerida"]!.GetValue<string>());
        Assert.Contains("service_name o sid", j["origen"]!["faltantes"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public async Task Prueba_consulta_con_parametros_y_limite_de_filas()
    {
        var id = await CrearConexionAsync("T_EXP_PG");
        var p = await Json(await f.Cliente().PostAsync($"/api/exploracion/conexiones/{id}/probar", null));
        Assert.True(p["ok"]!.GetValue<bool>(), p.ToJsonString());
        Assert.StartsWith("Postgres", p["versionServidor"]!.GetValue<string>());

        var r = await Json(await Consultar(id, "SELECT clave_conexion, id_conexion, fecha_alta::date AS dia FROM control.etl_conexion WHERE clave_conexion LIKE :PREF ORDER BY 1;", 2,
            new Dictionary<string, string> { ["PREF"] = "DEMO_CX_%" }));
        Assert.True(r["ok"]!.GetValue<bool>(), r.ToJsonString());
        Assert.Equal(3, r["columnas"]!.AsArray().Count);
        Assert.Equal(2, r["filas"]!.AsArray().Count);
        Assert.True(r["truncado"]!.GetValue<bool>());
        Assert.Equal("DEMO_CX_ORA_FIN", r["filas"]![0]![0]!.GetValue<string>());
        Assert.Contains("'DEMO_CX_%'", r["sqlEjecutado"]!.GetValue<string>());
    }

    [Fact]
    public async Task Parametro_sin_valor_se_reporta_antes_de_conectar()
    {
        var id = await CrearConexionAsync("T_EXP_PARAM");
        var r = await Json(await Consultar(id, "SELECT :A::text, ':B', 1 -- :C"));
        Assert.Equal("PARAMETROS_SIN_VALOR", r["error"]!["codigo"]!.GetValue<string>());
        Assert.Equal(["A"], r["error"]!["faltantes"]!.AsArray().Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public async Task Solo_lectura_bloquea_escrituras_y_nunca_confirma()
    {
        var id = await CrearConexionAsync("T_EXP_RO");
        var r1 = await Json(await Consultar(id, "DELETE FROM control.etl_conexion_propiedad"));
        Assert.Equal("SOLO_LECTURA", r1["error"]!["codigo"]!.GetValue<string>());

        // Pasa el filtro por empezar con WITH, pero la transacción READ ONLY de PostgreSQL lo rechaza.
        var r2 = await Json(await Consultar(id, "WITH x AS (DELETE FROM control.etl_conexion_propiedad RETURNING 1) SELECT count(*) FROM x"));
        Assert.Equal("SOLO_LECTURA", r2["error"]!["codigo"]!.GetValue<string>());
        Assert.Equal("25006", r2["error"]!["codigoMotor"]!.GetValue<string>());
        Assert.False(r2["error"]!["revisarParametros"]!.GetValue<bool>());

        var r3 = await Json(await Consultar(id, "SELECT count(*) FROM control.etl_conexion_propiedad"));
        Assert.True(r3["ok"]!.GetValue<bool>());
        Assert.True(r3["filas"]![0]![0]!.GetValue<long>() > 0);
    }

    [Fact]
    public async Task Error_de_sql_no_pide_revisar_parametros()
    {
        var id = await CrearConexionAsync("T_EXP_SQL");
        var r = await Json(await Consultar(id, "SELECT columna_que_no_existe FROM control.etl_conexion"));
        Assert.False(r["ok"]!.GetValue<bool>());
        Assert.Equal("ERROR_SQL", r["error"]!["codigo"]!.GetValue<string>());
        Assert.Equal("42703", r["error"]!["codigoMotor"]!.GetValue<string>());
        Assert.False(r["error"]!["revisarParametros"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("T_EXP_MALPWD", "incorrecta", null, "AUTENTICACION")]
    [InlineData("T_EXP_MALPTO", "postgres", 1, "CONEXION_RECHAZADA")]
    public async Task Fallo_de_conexion_pide_revisar_parametros(string clave, string password, int? puerto, string codigo)
    {
        var id = await CrearConexionAsync(clave, password, puerto);
        var r = await Json(await f.Cliente().PostAsync($"/api/exploracion/conexiones/{id}/probar", null));
        Assert.False(r["ok"]!.GetValue<bool>());
        Assert.Equal(codigo, r["error"]!["codigo"]!.GetValue<string>());
        Assert.Equal("CONEXION", r["error"]!["etapa"]!.GetValue<string>());
        Assert.True(r["error"]!["revisarParametros"]!.GetValue<bool>());
        // La BD principal sigue funcionando: el fallo de la secundaria no se confunde con BD_NO_DISPONIBLE.
        Assert.Equal(HttpStatusCode.OK, (await f.Cliente().GetAsync("/api/conexiones")).StatusCode);
    }

    [Fact]
    public async Task Conexion_incompleta_o_no_soportada_no_intenta_conectar()
    {
        var ora = await Json(await f.Cliente().PostAsync($"/api/exploracion/conexiones/{await IdConexionAsync("DEMO_CX_ORA_FIN")}/probar", null));
        Assert.Equal("PARAMETROS_INCOMPLETOS", ora["error"]!["codigo"]!.GetValue<string>());
        Assert.True(ora["error"]!["revisarParametros"]!.GetValue<bool>());
        Assert.Equal(["host", "service_name o sid", "user", "password"], ora["error"]!["faltantes"]!.AsArray().Select(x => x!.GetValue<string>()));

        var s3 = await Json(await f.Cliente().PostAsync($"/api/exploracion/conexiones/{await IdConexionAsync("DEMO_CX_S3_LAKE")}/probar", null));
        Assert.Equal("TIPO_NO_SOPORTADO", s3["error"]!["codigo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Lista_esquemas_tablas_y_DDL()
    {
        var id = await CrearConexionAsync("T_EXP_DDL");
        var esq = await Json(await f.Cliente().GetAsync($"/api/exploracion/conexiones/{id}/esquemas"));
        Assert.Contains("control", esq["datos"]!.AsArray().Select(x => x!["nombre"]!.GetValue<string>()));

        var tablas = await Json(await f.Cliente().GetAsync($"/api/exploracion/conexiones/{id}/tablas?esquema=control"));
        Assert.Contains("etl_configuracion", tablas["datos"]!.AsArray().Select(x => x!["nombre"]!.GetValue<string>()));

        var ddl = await Json(await f.Cliente().GetAsync($"/api/exploracion/conexiones/{id}/ddl?esquema=control&tabla=etl_configuracion"));
        Assert.True(ddl["ok"]!.GetValue<bool>(), ddl.ToJsonString());
        var texto = ddl["datos"]!["ddl"]!.GetValue<string>();
        Assert.StartsWith("CREATE TABLE control.etl_configuracion (", texto);
        Assert.Contains("CONSTRAINT chk_tipo_carga CHECK", texto);
        Assert.Contains("FOREIGN KEY (id_proceso) REFERENCES control.etl_proceso(id_proceso)", texto);
        Assert.Contains("PRIMARY KEY (id_configuracion)", texto);
        var cols = ddl["datos"]!["columnas"]!.AsArray();
        Assert.Equal(26, cols.Count);
        Assert.True(cols.Single(c => c!["nombre"]!.GetValue<string>() == "id_configuracion")!["esPk"]!.GetValue<bool>());

        var no = await Json(await f.Cliente().GetAsync($"/api/exploracion/conexiones/{id}/ddl?esquema=control&tabla=no_existe"));
        Assert.Equal("TABLA_NO_EXISTE", no["error"]!["codigo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Guardar_query_con_control_de_concurrencia()
    {
        var id = await IdConfiguracionAsync("DEMO_TRF_VENTAS_RESUMEN");
        var ctx = await Json(await f.Cliente().GetAsync($"/api/exploracion/configuraciones/{id}"));
        var version = ctx["version"]!.GetValue<uint>();

        var r = await f.Cliente().PutAsJsonAsync($"/api/exploracion/configuraciones/{id}/query", new { queryOrigen = "SELECT * FROM staging.tb_ventas_cabecera", version });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var nuevo = await Json(r);
        Assert.Equal("SELECT * FROM staging.tb_ventas_cabecera", nuevo["queryOrigen"]!.GetValue<string>());
        Assert.NotEqual(version, nuevo["version"]!.GetValue<uint>());

        var viejo = await f.Cliente().PutAsJsonAsync($"/api/exploracion/configuraciones/{id}/query", new { queryOrigen = "SELECT 1", version });
        Assert.Equal(HttpStatusCode.Conflict, viejo.StatusCode);

        var bitacora = await Json(await f.Cliente().GetAsync("/api/bitacora?accion=EDITAR_QUERY"));
        Assert.Contains(bitacora.AsArray(), x => x!["detalle"]!.GetValue<string>().Contains("DEMO_TRF_VENTAS_RESUMEN"));
    }

    [Theory]
    [InlineData("SELECT a::text FROM t WHERE x = :P", new[] { "P" })]
    [InlineData("SELECT ':NO' , \"col:NO\" /* :NO */ FROM t -- :NO\nWHERE a > :Uno AND b = :DOS_2 AND c = :uno", new[] { "Uno", "DOS_2" })]
    [InlineData("SELECT to_char(fecha, 'HH24:MI:SS') FROM dual", new string[0])]
    public void Detecta_parametros_fuera_de_cadenas_y_comentarios(string sql, string[] esperados) =>
        Assert.Equal(esperados, SqlParametros.Detectar(sql));

    [Theory]
    [InlineData("  -- comentario\n/* otro */ select 1", true)]
    [InlineData("WITH a AS (SELECT 1) SELECT * FROM a", true)]
    [InlineData("update t set a = 1", false)]
    [InlineData("SELECTX", false)]
    public void Filtro_de_solo_lectura(string sql, bool esperado) => Assert.Equal(esperado, SqlParametros.EsLectura(sql));

    [Fact]
    public void Sustituye_numeros_y_escapa_texto() =>
        Assert.Equal("SELECT * FROM t WHERE a = 10 AND b = 'O''Brien' AND c IS NOT NULL AND d = NULL",
            SqlParametros.Sustituir("SELECT * FROM t WHERE a = :A AND b = :B AND c IS NOT NULL AND d = :D",
                new Dictionary<string, string?> { ["A"] = "10", ["B"] = "O'Brien", ["D"] = null }));
}
