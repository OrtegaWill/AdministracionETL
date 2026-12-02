using System.Text.RegularExpressions;
using EtlControl.Domain.Diagnostico;
using static EtlControl.Domain.Diagnostico.Severidad;

namespace EtlControl.Application.Diagnostico;

// Reglas de procesos y correos (documentacion/04 §4.4).

/// <summary>PRC-002: el proceso habilita la ejecución de sus configuraciones.</summary>
public class ReglaProcesoActivo : IRegla<ContextoProceso>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoProceso c)
    {
        var p = c.Proceso;
        yield return p.Activo
            ? new("PRC-002", Correcto, $"Proceso {p.ClaveProceso} activo", "etl_proceso", "El proceso habilita la ejecución global.")
            : new("PRC-002", Advertencia, $"El proceso {p.ClaveProceso} está inactivo", "etl_proceso",
                "Sus configuraciones no se ejecutarán hasta activarlo.", Accion: Acc.A("Abrir proceso", c.Ruta));
    }
}

/// <summary>COR-001, 002, 005, 006: destinatarios según las banderas de envío (D8: advertencia).</summary>
public class ReglaDestinatarios : IRegla<ContextoProceso>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoProceso c)
    {
        var p = c.Proceso;
        const string T = "etl_proceso_correo";
        if (!p.EnviarCorreo && !p.EnviarCorreoDiario)
        {
            yield return new("COR-006", NoAplica, "Notificaciones por correo", T, "El proceso no tiene activadas las banderas de envío.");
            yield break;
        }
        var activos = c.Correos.Where(x => x.Activo).ToList();
        if (activos.Count == 0)
            yield return new("COR-001", Advertencia, $"{p.ClaveProceso} envía correo pero no tiene destinatarios activos", T,
                "enviar_correo o enviar_correo_diario están activos.", ["Agregar destinatarios", "Desactivar el envío de correo"],
                Acc.A("Agregar destinatarios", c.Ruta));
        else if (!activos.Any(x => x.Tipo == "TO"))
            yield return new("COR-002", Advertencia, "No hay destinatario TO activo", T, "Solo hay copias (CC/BCC).", Accion: Acc.A("Revisar destinatarios", c.Ruta));
        else
            yield return new("COR-001", Correcto, $"{activos.Count} destinatario(s) activo(s)", T, "El proceso tiene a quién notificar.");

        foreach (var g in c.Correos.GroupBy(x => x.Correo.Trim().ToLowerInvariant()).Where(g => g.Select(x => x.Tipo).Distinct().Count() > 1))
            yield return new("COR-005", Advertencia, $"{g.Key} aparece como {string.Join(" y ", g.Select(x => x.Tipo).Distinct())}", T,
                "Recibirá el mismo aviso más de una vez.");
    }
}

/// <summary>COR-003: formato de correo (advertencia sobre datos existentes).</summary>
public class ReglaFormatoCorreo : IRegla<ContextoProceso>
{
    private static readonly Regex Email = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled);
    public IEnumerable<Hallazgo> Evaluar(ContextoProceso c) =>
        c.Correos.Where(x => !Email.IsMatch(x.Correo.Trim())).Select(x => new Hallazgo("COR-003", Advertencia, $"Correo inválido: \"{x.Correo}\"",
            "etl_proceso_correo", "No tiene formato de correo electrónico.", Accion: Acc.A("Corregir", c.Ruta)));
}
