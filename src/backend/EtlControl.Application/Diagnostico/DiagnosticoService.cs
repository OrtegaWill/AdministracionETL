using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Domain.Diagnostico;
using EtlControl.Domain.Errores;

namespace EtlControl.Application.Diagnostico;

public record ResultadoDiagnostico(string Tabla, long Id, string Clave, string Peor, IReadOnlyList<Hallazgo> Hallazgos)
{
    public static ResultadoDiagnostico De(string tabla, long id, string clave, IReadOnlyList<Hallazgo> h) => new(tabla, id, clave, Severidad.Peor(h), h);
}

public record DiagnosticoProceso(ResultadoDiagnostico Proceso, IReadOnlyList<ResultadoDiagnostico> Configuraciones);

/// <summary>Todo el diagnóstico de una vez: el frontend lo usa para tablas, dashboard y diagramas sin una llamada por fila.</summary>
public record DiagnosticoGlobal(
    IReadOnlyList<ResultadoDiagnostico> Configuraciones,
    IReadOnlyList<ResultadoDiagnostico> Procesos,
    IReadOnlyList<ResultadoDiagnostico> Conexiones,
    IReadOnlyDictionary<string, int> ConfiguracionesPorEstado);

public class DiagnosticoService(IControlDb db, IReglasStore reglas, MotorDiagnostico motor)
{
    public Task<Instantanea> InstantaneaAsync(CancellationToken ct) => Instantanea.CargarAsync(db, reglas, ct);

    public async Task<ResultadoDiagnostico> ConfiguracionAsync(long id, CancellationToken ct)
    {
        var i = await InstantaneaAsync(ct);
        var c = i.Configuracion(id) ?? throw new NoEncontradoException("etl_configuracion", id);
        return ResultadoDiagnostico.De("etl_configuracion", id, c.ClaveEntidad, motor.Configuracion(i, c));
    }

    public async Task<DiagnosticoProceso> ProcesoAsync(long id, CancellationToken ct)
    {
        var i = await InstantaneaAsync(ct);
        var p = i.Proceso(id) ?? throw new NoEncontradoException("etl_proceso", id);
        return new(ResultadoDiagnostico.De("etl_proceso", id, p.ClaveProceso, motor.Proceso(i, p)),
            i.ConfiguracionesDe(id).Select(c => ResultadoDiagnostico.De("etl_configuracion", c.IdConfiguracion, c.ClaveEntidad, motor.Configuracion(i, c))).ToList());
    }

    public async Task<ResultadoDiagnostico> ConexionAsync(long id, CancellationToken ct)
    {
        var i = await InstantaneaAsync(ct);
        var c = i.Conexion(id) ?? throw new NoEncontradoException("etl_conexion", id);
        return ResultadoDiagnostico.De("etl_conexion", id, c.ClaveConexion, motor.Conexion(i, c));
    }

    public async Task<DiagnosticoGlobal> GlobalAsync(CancellationToken ct)
    {
        var i = await InstantaneaAsync(ct);
        var cfgs = i.Configuraciones.OrderBy(c => c.IdProceso).ThenBy(c => c.OrdenEjecucion)
            .Select(c => ResultadoDiagnostico.De("etl_configuracion", c.IdConfiguracion, c.ClaveEntidad, motor.Configuracion(i, c))).ToList();
        var procs = i.Procesos.OrderBy(p => p.ClaveProceso)
            .Select(p => ResultadoDiagnostico.De("etl_proceso", p.IdProceso, p.ClaveProceso, motor.Proceso(i, p))).ToList();
        var cxs = i.Conexiones.OrderBy(c => c.ClaveConexion)
            .Select(c => ResultadoDiagnostico.De("etl_conexion", c.IdConexion, c.ClaveConexion, motor.Conexion(i, c))).ToList();
        var porEstado = new[] { Severidad.Correcto, Severidad.Advertencia, Severidad.Pendiente, Severidad.Error }
            .ToDictionary(s => s, s => cfgs.Count(c => c.Peor == s));
        return new(cfgs, procs, cxs, porEstado);
    }
}
