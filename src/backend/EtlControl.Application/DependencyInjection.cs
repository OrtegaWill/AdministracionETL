using EtlControl.Application.Catalogos;
using EtlControl.Application.Monitoreo;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace EtlControl.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddAplicacion(this IServiceCollection s)
    {
        ValidatorOptions.Global.LanguageManager.Culture = new System.Globalization.CultureInfo("es");
        s.AddValidatorsFromAssemblyContaining<ConexionValidador>(includeInternalTypes: true);
        s.AddScoped<ConexionesService>();
        s.AddScoped<ProcesosService>();
        s.AddScoped<ConfiguracionesService>();
        s.AddScoped<LookupsService>();
        s.AddScoped<MonitoreoService>();
        s.AddScoped<DashboardService>();
        s.AddScoped<Ajustes.InferenciaReglas>();
        return s;
    }
}
