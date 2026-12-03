using EtlControl.Application.Comun;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace EtlControl.Integration.Tests;

/// <summary>
/// PostgreSQL 18 desechable con el DDL de control y los datos DEMO (database/dev/init),
/// y la API apuntando a él con carpetas temporales de config y logs.
/// </summary>
public sealed class BdFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:18")
        .WithDatabase("etl_control").WithUsername("postgres").WithPassword("postgres").Build();

    public WebApplicationFactory<Program> Fabrica { get; private set; } = null!;
    /// <summary>Host y puerto del contenedor: el módulo de Exploración lo usa también como BD secundaria.</summary>
    public string Host => _pg.Hostname;
    public int Puerto => _pg.GetMappedPublicPort(5432);
    public string DirLogs { get; } = Path.Combine(Path.GetTempPath(), "etlctl-tests-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        var init = Path.Combine(RaizRepo(), "database", "dev", "init");
        foreach (var f in Directory.GetFiles(init, "*.sql").Order())
        {
            var r = await _pg.ExecScriptAsync(await File.ReadAllTextAsync(f));
            if (r.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(f)}: {r.Stderr}");
        }
        var host = _pg.Hostname;
        var puerto = _pg.GetMappedPublicPort(5432);
        Fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConexionBd:Host", host);
            b.UseSetting("ConexionBd:Puerto", puerto.ToString());
            b.UseSetting("ConexionBd:Base", "etl_control");
            b.UseSetting("ConexionBd:Usuario", "postgres");
            b.UseSetting("ConexionBd:Password", "postgres");
            b.UseSetting("Rutas:Config", Path.Combine(DirLogs, "config"));
            b.UseSetting("Rutas:Logs", Path.Combine(DirLogs, "logs"));
        });
    }

    public HttpClient Cliente(string operador = "Pruebas")
    {
        var c = Fabrica.CreateClient();
        c.DefaultRequestHeaders.Add("X-Operador", Uri.EscapeDataString(operador));
        return c;
    }

    public async Task DisposeAsync()
    {
        await Fabrica.DisposeAsync();
        await _pg.DisposeAsync();
        try { Directory.Delete(DirLogs, true); } catch (IOException) { }
    }

    private static string RaizRepo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "database", "dev", "init"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("No se encontró database/dev/init");
    }
}

[CollectionDefinition("bd")]
public class ColeccionBd : ICollectionFixture<BdFixture>;
