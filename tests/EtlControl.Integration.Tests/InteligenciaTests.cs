using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using EtlControl.Infrastructure.Datos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EtlControl.Integration.Tests;

// Fase 4: diagnóstico, grafo, comparador y motor de replicación sobre los datos DEMO (documentacion/10).
[Collection("bd")]
public class InteligenciaTests(BdFixture f)
{
    private static async Task<JsonNode> Json(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    private static JsonNode Op(JsonNode plan, string refe) => plan["operaciones"]!.AsArray().First(o => o!["ref"]!.GetValue<string>() == refe)!;

    private static void Proponer(JsonNode plan, string refe, string columna, string? valor) =>
        Op(plan, refe)["campos"]!.AsArray().First(c => c!["columna"]!.GetValue<string>() == columna)!["propuesto"] = valor;

    private static string? Validacion(JsonNode plan, string refe, string columna) =>
        Op(plan, refe)["campos"]!.AsArray().First(c => c!["columna"]!.GetValue<string>() == columna)!["validacion"]?["severidad"]?.GetValue<string>();

    private async Task<JsonNode> Plan(object solicitud)
    {
        var r = await f.Cliente().PostAsJsonAsync("/api/replicacion/plan", solicitud);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Json(r);
    }

    private EtlControlDbContext Db(IServiceScope s) => s.ServiceProvider.GetRequiredService<EtlControlDbContext>();

    [Fact]
    public async Task Diagnostico_global_reproduce_los_casos_demo()
    {
        var d = await Json(await f.Cliente().GetAsync("/api/diagnostico/global"));
        var cfg = d["configuraciones"]!.AsArray().ToDictionary(c => c!["clave"]!.GetValue<string>() + "@" + c["id"], c => c!);
        string Peor(long id) => cfg.First(k => k.Value["id"]!.GetValue<long>() == id).Value["peor"]!.GetValue<string>();
        bool Tiene(long id, string regla, string sev) => cfg.First(k => k.Value["id"]!.GetValue<long>() == id).Value["hallazgos"]!.AsArray()
            .Any(h => h!["regla"]!.GetValue<string>() == regla && h["severidad"]!.GetValue<string>() == sev);

        Assert.True(Tiene(1, "CNX-002", "ERROR"));   // origen inactivo
        Assert.True(Tiene(1, "PROP-003", "ERROR"));  // propiedad requerida vacía
        Assert.True(Tiene(2, "PROP-001", "ERROR"));  // origen sin propiedades
        Assert.True(Tiene(4, "SP-001", "ERROR"));    // ejecuta_procedure sin procedimientos
        Assert.True(Tiene(5, "CFG-012", "ADVERTENCIA"));
        Assert.Equal("CORRECTO", Peor(3));

        var p = await Json(await f.Cliente().GetAsync("/api/diagnostico/procesos/1"));
        Assert.Equal(3, p["configuraciones"]!.AsArray().Count(c => c!["id"]!.GetValue<long>() is 3 or 4 or 5));
        Assert.Equal(HttpStatusCode.NotFound, (await f.Cliente().GetAsync("/api/diagnostico/conexiones/99999")).StatusCode);
    }

    [Fact]
    public async Task Grafo_de_proceso_une_conexiones_configuraciones_y_procedimientos()
    {
        var g = await Json(await f.Cliente().GetAsync("/api/dependencias/grafo?tipo=proceso&id=1"));
        var nodos = g["nodos"]!.AsArray().Select(n => n!["id"]!.GetValue<string>()).ToList();
        Assert.Contains("pr1", nodos);
        Assert.Contains("cf4", nodos);
        Assert.Contains("cx1", nodos);
        Assert.Equal("ERROR", g["nodos"]!.AsArray().First(n => n!["id"]!.GetValue<string>() == "cf4")!["severidad"]!.GetValue<string>());
        var rel = g["aristas"]!.AsArray().Select(a => a!["relacion"]!.GetValue<string>()).ToHashSet();
        Assert.Superset(new HashSet<string> { "R3", "R4", "R5", "R6", "R7" }, rel);
        Assert.Contains("fa4", nodos); // DEMO_EXT_VENTAS_DETALLE: ejecuta_procedure sin procedimientos (SP-001)

        var cx = await Json(await f.Cliente().GetAsync("/api/dependencias/grafo?tipo=conexion&id=1"));
        Assert.Contains(cx["nodos"]!.AsArray(), n => n!["id"]!.GetValue<string>() == "pr1");
        Assert.Equal(15, (await Json(await f.Cliente().GetAsync("/api/dependencias/esquema")))["relaciones"]!.AsArray().Count);
    }

    [Fact]
    public async Task Comparador_muestra_claves_y_empareja_hijos()
    {
        var c = await Json(await f.Cliente().GetAsync("/api/comparador?tabla=configuracion&idA=1&idB=2"));
        var filas = c["filas"]!.AsArray();
        var origen = filas.First(x => x!["campo"]!.GetValue<string>() == "Conexión origen")!;
        Assert.Equal("DEMO_CX_SQL_RH", origen["a"]!.GetValue<string>());
        Assert.Equal("DIFERENTE", origen["estado"]!.GetValue<string>());
        Assert.Contains(filas, x => x!["seccion"]!.GetValue<string>() == "Propiedades de origen" && x["estado"]!.GetValue<string>() == "SOLO_A");
        Assert.True(c["diferencias"]!.GetValue<int>() > 0);

        var igual = await Json(await f.Cliente().GetAsync("/api/comparador?tabla=conexion&idA=2&idB=2"));
        Assert.Equal(0, igual["diferencias"]!.GetValue<int>());
    }

    [Fact]
    public async Task Replicar_conexion_copia_propiedades_y_deja_fuera_las_sensibles()
    {
        var plan = await Plan(new { tabla = "conexion", id = 1, alcance = "completo" });
        Assert.Equal("DEMO_CX_PG_VENTAS_COPIA", Op(plan, "$cx1")["campos"]!.AsArray().First(c => c!["columna"]!.GetValue<string>() == "clave_conexion")!["propuesto"]!.GetValue<string>());
        var pwd = plan["operaciones"]!.AsArray().First(o => o!["sensible"]!.GetValue<bool>())!;
        Assert.False(pwd["incluir"]!.GetValue<bool>()); // D3
        Proponer(plan, "$cx1", "clave_conexion", "T_REP_CX");
        var host = plan["operaciones"]!.AsArray().First(o => o!["descripcion"]!.GetValue<string>().Contains("host"))!["ref"]!.GetValue<string>();
        Proponer(plan, host, "valor_propiedad", "10.9.9.9");

        var r = await f.Cliente("Replicador").PostAsJsonAsync("/api/replicacion/ejecutar", plan);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var res = await Json(r);
        var id = res["creados"]!.AsArray().First(c => c!["tabla"]!.GetValue<string>() == "etl_conexion")!["id"]!.GetValue<long>();

        using var s = f.Fabrica.Services.CreateScope();
        var db = Db(s);
        var nueva = await db.Conexiones.SingleAsync(x => x.IdConexion == id);
        Assert.False(nueva.Activo); // D9
        var props = await db.Propiedades.Where(p => p.IdConexion == id).ToListAsync();
        Assert.Equal(4, props.Count);
        Assert.DoesNotContain(props, p => p.NombrePropiedad == "password");
        Assert.Equal("10.9.9.9", props.Single(p => p.NombrePropiedad == "host").ValorPropiedad);
        Assert.Equal("10.0.1.25", (await db.Propiedades.SingleAsync(p => p.IdConexion == 1 && p.NombrePropiedad == "host")).ValorPropiedad);

        var bit = (await Json(await f.Cliente().GetAsync("/api/bitacora?accion=REPLICAR"))).AsArray();
        Assert.Contains(bit, b => b!["operador"]!.GetValue<string>() == "Replicador");
    }

    [Fact]
    public async Task Replicar_proceso_completo_reutiliza_conexiones()
    {
        var plan = await Plan(new { tabla = "proceso", id = 1, alcance = "completo" });
        Proponer(plan, "$pr1", "clave_proceso", "T_REP_PRC");
        Assert.Contains(plan["reutilizados"]!.AsArray(), x => x!["tabla"]!.GetValue<string>() == "etl_conexion");
        var res = await Json(await f.Cliente().PostAsJsonAsync("/api/replicacion/ejecutar", plan));
        var creados = res["creados"]!.AsArray();
        Assert.DoesNotContain(creados, c => c!["tabla"]!.GetValue<string>() == "etl_conexion");
        var idp = creados.First(c => c!["tabla"]!.GetValue<string>() == "etl_proceso")!["id"]!.GetValue<long>();

        using var s = f.Fabrica.Services.CreateScope();
        var db = Db(s);
        var cfgs = await db.Configuraciones.Where(c => c.IdProceso == idp).ToListAsync();
        Assert.Equal(3, cfgs.Count);
        var originales = await db.Configuraciones.Where(c => c.IdProceso == 1).Select(c => c.IdConexionOrigen).ToListAsync();
        Assert.Equal(originales.Order(), cfgs.Select(c => c.IdConexionOrigen).Order()); // mismas conexiones, no se replican
        Assert.Equal(1, await db.Procedimientos.CountAsync(p => cfgs.Select(c => c.IdConfiguracion).Contains(p.IdConfiguracion)));
        Assert.Equal(2, await db.Correos.CountAsync(c => c.IdProceso == idp));
    }

    [Fact]
    public async Task Replicar_configuracion_a_otro_proceso_conserva_la_clave()
    {
        var plan = await Plan(new { tabla = "configuracion", id = 5, alcance = "completo", idProcesoDestino = 3 });
        Assert.Equal("CORRECTO", Validacion(plan, "$cf1", "clave_entidad"));
        var r = await f.Cliente().PostAsJsonAsync("/api/replicacion/ejecutar", plan);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var s = f.Fabrica.Services.CreateScope();
        Assert.True(await Db(s).Configuraciones.AnyAsync(c => c.IdProceso == 3 && c.ClaveEntidad == "DEMO_EXT_VENTAS_CABECERA"));
    }

    [Fact]
    public async Task Clave_duplicada_se_marca_y_no_se_ejecuta()
    {
        var plan = await Plan(new { tabla = "proceso", id = 2, alcance = "solo" });
        Proponer(plan, "$pr1", "clave_proceso", "DEMO_PRC_VENTAS");
        var v = await Json(await f.Cliente().PostAsJsonAsync("/api/replicacion/validar", plan));
        Assert.Equal("ERROR", Validacion(v, "$pr1", "clave_proceso"));
        Assert.False(v["funcional"]!.GetValue<bool>());

        var r = await f.Cliente().PostAsJsonAsync("/api/replicacion/ejecutar", plan);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("PLAN_INVALIDO", (await Json(r))["codigo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Error_a_mitad_del_plan_hace_rollback_completo()
    {
        // Simula que otro administrador ganó la carrera: un trigger SOLO de la BD de pruebas lanza 23505
        // al insertar el procedimiento, después de que ya se insertó la configuración.
        using (var s = f.Fabrica.Services.CreateScope())
            await Db(s).Database.ExecuteSqlRawAsync("""
                create or replace function control.tst_falla() returns trigger language plpgsql as $$
                begin if new.observaciones = 'T_FALLA' then
                  raise exception 'duplicado' using errcode = '23505', constraint = 'ux_etl_config_procedure_orden'; end if;
                return new; end $$;
                create trigger tst_falla before insert on control.etl_configuracion_procedure for each row execute function control.tst_falla();
                """);
        try
        {
            var plan = await Plan(new { tabla = "configuracion", id = 5, alcance = "completo" });
            Proponer(plan, "$cf1", "clave_entidad", "T_REP_ROLLBACK");
            Proponer(plan, "$sp1", "observaciones", "T_FALLA");
            var r = await f.Cliente().PostAsJsonAsync("/api/replicacion/ejecutar", plan);
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);

            using var s2 = f.Fabrica.Services.CreateScope();
            Assert.False(await Db(s2).Configuraciones.AnyAsync(c => c.ClaveEntidad == "T_REP_ROLLBACK"));
            var bit = (await Json(await f.Cliente().GetAsync("/api/bitacora?accion=REPLICAR"))).AsArray();
            Assert.Contains(bit, b => b!["resultado"]!.GetValue<string>().StartsWith("ERROR"));
        }
        finally
        {
            using var s3 = f.Fabrica.Services.CreateScope();
            await Db(s3).Database.ExecuteSqlRawAsync("drop trigger tst_falla on control.etl_configuracion_procedure; drop function control.tst_falla();");
        }
    }
}
