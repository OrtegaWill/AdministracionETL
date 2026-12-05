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
        // Fase 4: reglas de diagnóstico (todas las clases IRegla<> del ensamblado)
        foreach (var t in typeof(DependencyInjection).Assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
            foreach (var i in t.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Diagnostico.IRegla<>)))
                s.AddSingleton(i, t);
        s.AddScoped<Diagnostico.MotorDiagnostico>();
        s.AddScoped<Diagnostico.DiagnosticoService>();
        s.AddScoped<Replicacion.MotorReplicacion>();
        s.AddScoped<Dependencias.GrafoService>();
        s.AddScoped<Comparador.ComparadorService>();
        s.AddScoped<Asistente.AsistenteService>();
        s.AddScoped<Exploracion.ExploracionService>();
        return s;
    }
}
