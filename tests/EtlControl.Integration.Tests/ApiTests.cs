using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using EtlControl.Infrastructure.Datos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EtlControl.Integration.Tests;

// Escenarios de documentacion/10 que cubre la Fase 3 (CRUD, concurrencia, eliminación controlada, rollback, checkpoint D5).
[Collection("bd")]
public class ApiTests(BdFixture f)
{
    private static async Task<JsonNode> Json(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    private static object NuevaConexion(string clave, uint? version = null, string nombre = "Prueba") => new
    {
        claveConexion = clave, nombre, tipoConexion = "POSTGRESQL", activo = true, version,
        propiedades = version is null ? new[] { new { nombrePropiedad = "host", valorPropiedad = "srv" } } : null,
    };

    [Fact]
    public async Task Salud_verifica_tablas_y_triggers()
    {
        var j = await Json(await f.Cliente().GetAsync("/api/salud"));
        Assert.True(j["ok"]!.GetValue<bool>(), j.ToJsonString());
        Assert.Equal(4, j["puntos"]!.AsArray().Count);
    }

    [Fact]
    public async Task Crear_conexion_y_rechazar_clave_duplicada()
    {
        var c = f.Cliente();
        var r = await c.PostAsJsonAsync("/api/conexiones", NuevaConexion("T_DUP"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var j = await Json(r);
        Assert.Equal(1, j["numPropiedades"]!.GetValue<int>());
        Assert.Equal("postgres", j["usuarioAlta"]!.GetValue<string>()); // DEFAULT de la BD, la app no lo escribe

        var dup = await c.PostAsJsonAsync("/api/conexiones", NuevaConexion("T_DUP"));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal("UNIQUE_CLAVE_CONEXION", (await Json(dup))["codigo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Edicion_concurrente_devuelve_409_con_xmin()
    {
        var c = f.Cliente();
        var j = await Json(await c.PostAsJsonAsync("/api/conexiones", NuevaConexion("T_CONC")));
        var id = j["idConexion"]!.GetValue<long>();
        var v = j["version"]!.GetValue<uint>();

        var a = await c.PutAsJsonAsync($"/api/conexiones/{id}", NuevaConexion("T_CONC", v, "Admin A"));
        Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        var ja = await Json(a);
        Assert.NotEqual(v, ja["version"]!.GetValue<uint>());
        Assert.NotNull(ja["fechaModificacion"]); // trigger de auditoría

        var b = await c.PutAsJsonAsync($"/api/conexiones/{id}", NuevaConexion("T_CONC", v, "Admin B"));
        Assert.Equal(HttpStatusCode.Conflict, b.StatusCode);
        Assert.Equal("CONCURRENCIA", (await Json(b))["codigo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Eliminar_conexion_en_uso_se_bloquea()
    {
        var r = await f.Cliente().DeleteAsync("/api/conexiones/1"); // DEMO_CX_PG_VENTAS, origen de 2 configuraciones
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("TIENE_DEPENDENCIAS", (await Json(r))["codigo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Eliminar_configuracion_pide_confirmar_cascada_de_procedimientos()
    {
        var c = f.Cliente();
        var cfg = await Json(await c.PostAsJsonAsync("/api/configuraciones", new
        {
            idProceso = 1, claveEntidad = "T_CASCADA", activo = false, ordenEjecucion = 99, idConexionOrigen = 1, objetoOrigen = "t",
            idConexionDestino = 2, objetoDestino = "t", tipoCarga = "FULL", preTruncate = false, batchSize = 100,
            ejecutaProcedure = true, tipoTarea = "EXTRACCION", autoCrearDestino = false,
        }));
        var id = cfg["idConfiguracion"]!.GetValue<long>();
        var p = await c.PostAsJsonAsync($"/api/configuraciones/{id}/procedimientos",
            new { ordenEjecucion = 1, idConexion = 2, objetoEjecucion = "control.sp_demo", parametrosEjecucion = "{\"a\":1}", activo = true });
        Assert.Equal(HttpStatusCode.OK, p.StatusCode);

        var sin = await c.DeleteAsync($"/api/configuraciones/{id}");
        Assert.Equal("CONFIRMAR_CASCADA", (await Json(sin))["codigo"]!.GetValue<string>());

        var con = await c.DeleteAsync($"/api/configuraciones/{id}?confirmarProcedimientos=true");
        Assert.Equal(HttpStatusCode.NoContent, con.StatusCode);
        var resto = await Json(await c.GetAsync($"/api/procedimientos?idConfiguracion={id}"));
        Assert.Equal(0, resto["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task Configuracion_con_historial_no_se_puede_eliminar()
    {
        var r = await f.Cliente().DeleteAsync("/api/configuraciones/4?confirmarProcedimientos=true");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Error_de_bd_hace_rollback_de_todo_el_guardado()
    {
        using var scope = f.Fabrica.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EtlControlDbContext>();
        db.Conexiones.Add(new Conexion { ClaveConexion = "T_RB_1", Nombre = "a", TipoConexion = "S3" });
        db.Conexiones.Add(new Conexion { ClaveConexion = "T_RB_DUP", Nombre = "b", TipoConexion = "S3" });
        db.Conexiones.Add(new Conexion { ClaveConexion = "T_RB_DUP", Nombre = "c", TipoConexion = "S3" });
        var ex = await Assert.ThrowsAsync<ConflictoException>(() => db.GuardarAsync());
        Assert.Equal("UNIQUE_CLAVE_CONEXION", ex.Codigo);

        using var scope2 = f.Fabrica.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<EtlControlDbContext>();
        Assert.False(await db2.Conexiones.AnyAsync(x => x.ClaveConexion.StartsWith("T_RB_")));
    }

    [Fact]
    public async Task Checkpoint_solo_se_edita_con_confirmacion_y_queda_en_bitacora()
    {
        var c = f.Cliente("Operador Checkpoint");
        var cp = (await Json(await c.GetAsync("/api/monitoreo/checkpoints?soloUltimos=true")))["items"]!.AsArray()[0]!;
        var id = cp["idCheckpoint"]!.GetValue<long>();
        var v = cp["version"]!.GetValue<uint>();

        var mal = await c.PutAsJsonAsync($"/api/monitoreo/checkpoints/{id}", new { valorDelta = "2026-01-01", version = v, confirmacion = "otra" });
        Assert.Equal("CONFIRMACION_INVALIDA", (await Json(mal))["codigo"]!.GetValue<string>());

        var ok = await c.PutAsJsonAsync($"/api/monitoreo/checkpoints/{id}",
            new { valorDelta = "2026-01-01 00:00:00", version = v, confirmacion = cp["claveEntidad"]!.GetValue<string>() });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var bit = (await Json(await c.GetAsync("/api/bitacora?accion=EDITAR_CHECKPOINT"))).AsArray();
        Assert.Contains(bit, b => b!["operador"]!.GetValue<string>() == "Operador Checkpoint");
    }

    [Fact]
    public async Task Validacion_estructural_responde_problem_json()
    {
        var r = await f.Cliente().PostAsJsonAsync("/api/procesos", new { claveProceso = "", nombre = "x", activo = true, correos = new[] { new { correo = "no-es-correo", tipo = "TO", activo = true } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.True((await Json(r))["detalles"]!.AsArray().Count >= 2);
    }

    [Fact]
    public async Task Dashboard_y_monitoreo_responden()
    {
        var c = f.Cliente();
        var d = await Json(await c.GetAsync("/api/dashboard"));
        Assert.True(d["conexiones"]!["total"]!.GetValue<int>() >= 5);
        foreach (var t in new[] { "ejecuciones", "detalles", "errores", "checkpoints", "notificaciones", "bloqueos" })
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/api/monitoreo/{t}")).StatusCode);
    }
}
