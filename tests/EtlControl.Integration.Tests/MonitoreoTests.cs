using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using EtlControl.Infrastructure.Datos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EtlControl.Integration.Tests;

// Fase 6: trazabilidad operativa (escenarios 38-44) y concurrencia entre administradores (37).
[Collection("bd")]
public class MonitoreoTests(BdFixture f)
{
    private static async Task<JsonNode> Json(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    [Fact]
    public async Task Traza_de_una_corrida_reune_detalles_errores_notificaciones_y_bloqueos()
    {
        var c = f.Cliente();
        var ej = (await Json(await c.GetAsync("/api/monitoreo/ejecuciones?estado=ERROR")))["items"]!.AsArray()[0]!;
        var t = await Json(await c.GetAsync($"/api/monitoreo/ejecuciones/{ej["idEjecucion"]}/traza"));
        Assert.Equal("ERROR", t["ejecucion"]!["estado"]!.GetValue<string>());
        Assert.NotEmpty(t["detalles"]!.AsArray());
        Assert.NotEmpty(t["notificaciones"]!.AsArray());
        Assert.NotEmpty(t["bloqueos"]!.AsArray()); // L6: etl_bloqueo_log.id_corrida (varchar) = etl_ejecucion.id_corrida (uuid)
        Assert.All(t["detalles"]!.AsArray(), d => Assert.Equal(ej["idEjecucion"]!.GetValue<long>(), d!["idEjecucion"]!.GetValue<long>()));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/monitoreo/ejecuciones/99999/traza")).StatusCode);
    }

    [Fact]
    public async Task Filtros_por_corrida_proceso_y_estado()
    {
        var c = f.Cliente();
        var todas = (await Json(await c.GetAsync("/api/monitoreo/ejecuciones")))["items"]!.AsArray();
        var corrida = todas[0]!["idCorrida"]!.GetValue<string>();
        Assert.Single((await Json(await c.GetAsync($"/api/monitoreo/ejecuciones?idCorrida={corrida}")))["items"]!.AsArray());
        Assert.Empty((await Json(await c.GetAsync("/api/monitoreo/ejecuciones?idCorrida=no-es-uuid")))["items"]!.AsArray());
        Assert.Empty((await Json(await c.GetAsync("/api/monitoreo/detalles?idProceso=99999")))["items"]!.AsArray());
        Assert.All((await Json(await c.GetAsync("/api/monitoreo/detalles?estado=OK")))["items"]!.AsArray(), d => Assert.Equal("OK", d!["estado"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Historial_de_configuracion()
    {
        var h = await Json(await f.Cliente().GetAsync("/api/monitoreo/configuraciones/5/historial"));
        Assert.Equal("DEMO_EXT_VENTAS_CABECERA", h["claveEntidad"]!.GetValue<string>());
        Assert.True(h["corridas"]!.GetValue<int>() >= 1);
        Assert.NotEmpty(h["checkpoints"]!.AsArray());
    }

    [Fact]
    public async Task Las_tablas_operativas_no_tienen_rutas_de_escritura()
    {
        var c = f.Cliente();
        foreach (var t in new[] { "ejecuciones", "detalles", "errores", "notificaciones", "bloqueos" })
        {
            Assert.Contains((await c.PostAsJsonAsync($"/api/monitoreo/{t}", new { })).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            Assert.Contains((await c.DeleteAsync($"/api/monitoreo/{t}/1")).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }
    }

    [Fact]
    public async Task Dos_administradores_con_la_misma_clave_solo_uno_gana()
    {
        async Task<HttpStatusCode> Replicar(string operador)
        {
            var c = f.Cliente(operador);
            var plan = await Json(await c.PostAsJsonAsync("/api/replicacion/plan", new { tabla = "conexion", id = 2, alcance = "completo" }));
            plan["operaciones"]![0]!["campos"]!.AsArray().First(x => x!["columna"]!.GetValue<string>() == "clave_conexion")!["propuesto"] = "T_CONCURRENTE";
            return (await c.PostAsJsonAsync("/api/replicacion/ejecutar", plan)).StatusCode;
        }
        var r = await Task.WhenAll(Replicar("Admin A"), Replicar("Admin B"));
        Assert.Single(r, x => x == HttpStatusCode.OK);
        Assert.Single(r, x => x is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);

        using var s = f.Fabrica.Services.CreateScope();
        var db = s.ServiceProvider.GetRequiredService<EtlControlDbContext>();
        var id = await db.Conexiones.Where(x => x.ClaveConexion == "T_CONCURRENTE").Select(x => x.IdConexion).SingleAsync();
        Assert.Equal(3, await db.Propiedades.CountAsync(p => p.IdConexion == id)); // sin huérfanos del perdedor
    }
}
