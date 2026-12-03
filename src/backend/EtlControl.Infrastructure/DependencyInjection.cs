using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Infrastructure.Ajustes;
using EtlControl.Infrastructure.Auditoria;
using EtlControl.Infrastructure.Datos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EtlControl.Infrastructure;

public static class DependencyInjection
{
    /// <param name="directorioConfig">Carpeta de conexion.json y reglas-tipo-conexion.json.</param>
    /// <param name="directorioLogs">Carpeta de la bitácora de auditoría.</param>
    public static IServiceCollection AddInfraestructura(this IServiceCollection s, string directorioConfig, string directorioLogs, ConexionBd conexionPorDefecto)
    {
        s.AddSingleton<IConexionBdStore>(new ConexionBdStore(directorioConfig, conexionPorDefecto));
        s.AddSingleton<IReglasStore>(new ReglasStore(directorioConfig));
        s.AddSingleton<IVerificadorEsquema, VerificadorEsquema>();
        // La cadena se lee en cada scope: cambiar la conexión en Ajustes aplica sin reiniciar.
        s.AddDbContext<EtlControlDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<IConexionBdStore>().Actual.CadenaConexion()));
        s.AddScoped<IControlDb>(sp => sp.GetRequiredService<EtlControlDbContext>());
        // Módulo de Exploración ETL: conexiones secundarias (PostgreSQL, SQL Server, Oracle) solo para consultar.
        s.AddSingleton<Application.Exploracion.IConectorSecundario>(sp =>
            new Exploracion.ConectorSecundario(sp.GetRequiredService<Application.Exploracion.OpcionesExploracion>()));
        s.AddSingleton<IAuditoria>(sp =>
        {
            var accessor = sp.GetService<IOperadorAccessor>();
            return new AuditoriaArchivo(directorioLogs, () => accessor?.Actual);
        });
        return s;
    }
}

/// <summary>Da acceso al operador de la petición en curso desde servicios singleton (lo implementa la API).</summary>
public interface IOperadorAccessor
{
    IOperadorActual? Actual { get; }
}
