using EtlControl.Domain.Diagnostico;
using EtlControl.Domain.Entidades;
using static EtlControl.Domain.Diagnostico.Severidad;

namespace EtlControl.Application.Diagnostico;

/// <summary>
/// Ejecuta las reglas registradas sobre una instantánea. No accede a la BD, por eso sirve igual para datos guardados
/// y para un plan de replicación todavía no guardado. Responde "¿esto funcionaría?", no solo "¿la BD lo acepta?".
/// </summary>
public class MotorDiagnostico(
    IEnumerable<IRegla<ContextoConexion>> reglasConexion,
    IEnumerable<IRegla<ContextoProceso>> reglasProceso,
    IEnumerable<IRegla<ContextoConfiguracion>> reglasConfiguracion)
{
    public IReadOnlyList<Hallazgo> Conexion(Instantanea i, Conexion cx, string rol = "la conexión")
    {
        var ctx = new ContextoConexion(i, cx, rol);
        return reglasConexion.SelectMany(r => r.Evaluar(ctx)).ToList();
    }

    public IReadOnlyList<Hallazgo> Proceso(Instantanea i, Proceso p)
    {
        var ctx = new ContextoProceso(i, p);
        return reglasProceso.SelectMany(r => r.Evaluar(ctx)).ToList();
    }

    /// <summary>Dependencias funcionales de una configuración (documentacion/03 §3.3).</summary>
    public IReadOnlyList<Hallazgo> Configuracion(Instantanea i, Configuracion cfg)
    {
        var h = new List<Hallazgo>();
        var p = i.Proceso(cfg.IdProceso);
        if (p is null) h.Add(new("PRC-001", Error, "El proceso no existe", "etl_proceso", "Toda configuración pertenece a un proceso."));
        else h.AddRange(Proceso(i, p));

        h.AddRange(ConexionDeConfiguracion(i, cfg.IdConexionOrigen, "origen"));
        if (cfg.IdConexionDestino != cfg.IdConexionOrigen) h.AddRange(ConexionDeConfiguracion(i, cfg.IdConexionDestino, "destino"));

        var ctx = new ContextoConfiguracion(i, cfg);
        h.AddRange(reglasConfiguracion.SelectMany(r => r.Evaluar(ctx)));
        return h;
    }

    private IEnumerable<Hallazgo> ConexionDeConfiguracion(Instantanea i, long id, string rol)
    {
        var cx = i.Conexion(id);
        return cx is null
            ? [new("CNX-001", Error, $"No existe la conexión de {rol}", "etl_conexion", "La configuración apunta a una conexión inexistente.")]
            : Conexion(i, cx, rol);
    }
}
