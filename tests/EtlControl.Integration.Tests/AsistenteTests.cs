using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using EtlControl.Infrastructure.Datos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EtlControl.Integration.Tests;

// Fase 5: el asistente arma un plan de cambios y lo ejecuta con el motor de replicación (escenarios 28-34 y 37 de documentacion/10).
[Collection("bd")]
public class AsistenteTests(BdFixture f)
{
    private static async Task<JsonNode> Json(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    private static object Configuracion(string clave, bool procedimiento = false) => new Dictionary<string, string?>
    {
        ["clave_entidad"] = clave, ["orden_ejecucion"] = "1", ["objeto_origen"] = "t", ["esquema_destino"] = "landing", ["objeto_destino"] = "tb_" + clave.ToLowerInvariant(),
        ["tipo_carga"] = "FULL", ["tipo_tarea"] = "EXTRACCION", ["ejecuta_procedure"] = procedimiento ? "true" : "false", ["batch_size"] = "50000",
    };

    private static readonly Dictionary<string, string?> PropsPg = new() { ["host"] = "h", ["port"] = "5432", ["database"] = "d", ["user"] = "u", ["password"] = "p" };

    [Fact]
    public async Task Flujo_desde_cero_crea_todo_en_una_transaccion()
    {
        var r = await f.Cliente("Asistente").PostAsJsonAsync("/api/asistente/ejecutar", new
        {
            proceso = new { clave = "T_AS_PRC", nombre = "Proceso asistente", enviarCorreo = true },
            correos = new[] { new { correo = "a@x.com", tipo = "TO" } },
            origen = new { clave = "T_AS_ORI", nombre = "Origen", tipo = "POSTGRESQL", propiedades = PropsPg },
            destino = new { mismaQueOrigen = true },
            configuracion = Configuracion("T_AS_ENT", procedimiento: true),
            procedimientos = new[] { new { orden = 1, conexion = "destino", objeto = "control.sp_sync_tabla",
                parametros = """{"p_tabla_landing":"landing.t","p_tabla_staging":"staging.t","p_pk":"id"}""" } },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await Json(r);
        Assert.True(j["funcional"]!.GetValue<bool>(), j.ToJsonString());
        Assert.StartsWith("/configuracion/configuraciones/", j["ruta"]!.GetValue<string>());

        using var s = f.Fabrica.Services.CreateScope();
        var db = s.ServiceProvider.GetRequiredService<EtlControlDbContext>();
        var cfg = await db.Configuraciones.SingleAsync(c => c.ClaveEntidad == "T_AS_ENT");
        var cx = await db.Conexiones.SingleAsync(c => c.ClaveConexion == "T_AS_ORI");
        Assert.Equal(cx.IdConexion, cfg.IdConexionOrigen);
        Assert.Equal(cx.IdConexion, cfg.IdConexionDestino);
        Assert.Equal(5, await db.Propiedades.CountAsync(p => p.IdConexion == cx.IdConexion));
        Assert.Equal(1, await db.Correos.CountAsync(c => c.IdProceso == cfg.IdProceso));
        Assert.Equal(cx.IdConexion, (await db.Procedimientos.SingleAsync(p => p.IdConfiguracion == cfg.IdConfiguracion)).IdConexion);
    }

    [Fact]
    public async Task Reutiliza_proceso_y_conexion_y_completa_solo_las_propiedades_faltantes()
    {
        var plan = await Json(await f.Cliente().PostAsJsonAsync("/api/asistente/validar", new
        {
            proceso = new { id = 1 },
            origen = new { id = 4, propiedades = new Dictionary<string, string?> { ["user"] = "lector" } }, // DEMO_CX_SQL_RH
            destino = new { id = 2 },
            configuracion = Configuracion("T_AS_REUSO"),
        }));
        var tablas = plan["operaciones"]!.AsArray().Select(o => o!["tabla"]!.GetValue<string>()).ToList();
        Assert.Equal(["etl_configuracion", "etl_conexion_propiedad"], tablas);
        Assert.Equal(3, plan["reutilizados"]!.AsArray().Count);
        // La conexión DEMO_CX_SQL_RH está inactiva: el diagnóstico del plan lo dice antes de guardar.
        Assert.Contains(plan["hallazgos"]!.AsArray(), h => h!["regla"]!.GetValue<string>() == "CNX-002" && h["severidad"]!.GetValue<string>() == "ERROR");
        Assert.False(plan["funcional"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Clave_existente_o_datos_incompletos_no_guardan_nada()
    {
        var c = f.Cliente();
        var dup = await c.PostAsJsonAsync("/api/asistente/ejecutar", new
        {
            proceso = new { clave = "DEMO_PRC_VENTAS", nombre = "x" },
            origen = new { id = 1 }, destino = new { id = 2 },
            configuracion = Configuracion("T_AS_DUP"),
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, dup.StatusCode);
        Assert.Equal("PLAN_INVALIDO", (await Json(dup))["codigo"]!.GetValue<string>());

        var incompleto = await Json(await c.PostAsJsonAsync("/api/asistente/validar", new
        {
            proceso = new { id = 1 }, origen = new { id = 1 }, destino = new { id = 2 },
            configuracion = new Dictionary<string, string?> { ["tipo_carga"] = "OTRA" },
        }));
        Assert.True(incompleto["errores"]!.GetValue<int>() >= 3); // clave_entidad, objeto_destino, tipo_carga

        using var s = f.Fabrica.Services.CreateScope();
        Assert.False(await s.ServiceProvider.GetRequiredService<EtlControlDbContext>().Configuraciones.AnyAsync(x => x.ClaveEntidad == "T_AS_DUP"));
    }
}
