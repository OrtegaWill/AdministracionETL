using System.Text.Json;
using System.Text.RegularExpressions;
using EtlControl.Domain.Diagnostico;
using static EtlControl.Domain.Diagnostico.Severidad;

namespace EtlControl.Application.Diagnostico;

// Reglas de configuración y procedimientos (documentacion/04 §4.5 y §4.6).

/// <summary>CFG-005: debe haber objeto o query de origen.</summary>
public class ReglaOrigenDefinido : IRegla<ContextoConfiguracion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConfiguracion c)
    {
        if (string.IsNullOrWhiteSpace(c.Cfg.ObjetoOrigen) && string.IsNullOrWhiteSpace(c.Cfg.QueryOrigen))
            yield return new("CFG-005", Advertencia, "Sin objeto ni query de origen", "etl_configuracion", "No queda claro qué se extrae.",
                Accion: Acc.A("Editar configuración", c.Ruta));
    }
}

/// <summary>CFG-010, CFG-011: coherencia de la carga incremental.</summary>
public class ReglaCargaIncremental : IRegla<ContextoConfiguracion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConfiguracion c)
    {
        var cfg = c.Cfg;
        if (c.EsIncremental)
            yield return string.IsNullOrWhiteSpace(cfg.ExpresionDelta)
                ? new("CFG-010", Advertencia, $"Carga {cfg.TipoCarga} sin expresión delta", "etl_configuracion",
                    "La carga incremental necesita el campo o expresión de filtro.", Accion: Acc.A("Capturar expresión delta", c.Ruta))
                : new("CFG-010", Correcto, $"Expresión delta: {cfg.ExpresionDelta}", "etl_configuracion", "La carga incremental tiene su filtro.");
        else if (cfg.QueryOrigen?.Contains(":LAST_DELTA", StringComparison.OrdinalIgnoreCase) == true)
            yield return new("CFG-011", Advertencia, "La query usa :LAST_DELTA pero la carga no es incremental", "etl_configuracion",
                "El marcador solo tiene sentido en cargas DELTA/INCREMENTAL.", Accion: Acc.A("Editar configuración", c.Ruta));
    }
}

/// <summary>CFG-012: pre_truncate vacía el destino antes de cargar.</summary>
public class ReglaPreTruncate : IRegla<ContextoConfiguracion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConfiguracion c)
    {
        if (!c.Cfg.PreTruncate) yield break;
        yield return c.EsIncremental
            ? new("CFG-012", Advertencia, "Pre-truncate en una carga incremental", "etl_configuracion",
                "El destino solo tendrá el último delta. Confirma que sea intencional.", Accion: Acc.A("Revisar carga", c.Ruta))
            : new("CFG-012", Correcto, $"Pre-truncate: se vacía {c.Cfg.EsquemaDestino}.{c.Cfg.ObjetoDestino} antes de cargar", "etl_configuracion",
                "Informativo.");
    }
}

/// <summary>CFG-013: orden repetido en el proceso (puede ser intencional).</summary>
public class ReglaOrdenRepetido : IRegla<ContextoConfiguracion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConfiguracion c)
    {
        var otros = c.I.ConfiguracionesDe(c.Cfg.IdProceso).Where(x => x.IdConfiguracion != c.Cfg.IdConfiguracion && x.OrdenEjecucion == c.Cfg.OrdenEjecucion).ToList();
        if (otros.Count > 0)
            yield return new("CFG-013", Advertencia, $"Orden {c.Cfg.OrdenEjecucion} repetido", "etl_configuracion",
                $"También lo usa {string.Join(", ", otros.Select(x => x.ClaveEntidad))}.");
    }
}

/// <summary>CFG-014: batch_size positivo.</summary>
public class ReglaBatchSize : IRegla<ContextoConfiguracion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConfiguracion c)
    {
        if (c.Cfg.BatchSize is <= 0)
            yield return new("CFG-014", Advertencia, $"batch_size = {c.Cfg.BatchSize}", "etl_configuracion", "Debe ser mayor que cero.", Accion: Acc.A("Editar configuración", c.Ruta));
    }
}

/// <summary>CFG-015: otra configuración activa escribe en el mismo destino.</summary>
public class ReglaDestinoCompartido : IRegla<ContextoConfiguracion>
{
    public IEnumerable<Hallazgo> Evaluar(ContextoConfiguracion c)
    {
        var cfg = c.Cfg;
        var mismos = c.I.Configuraciones.Where(x => x.IdConfiguracion != cfg.IdConfiguracion && x.Activo
            && x.IdConexionDestino == cfg.IdConexionDestino
            && string.Equals(x.EsquemaDestino ?? "", cfg.EsquemaDestino ?? "", StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.ObjetoDestino, cfg.ObjetoDestino, StringComparison.OrdinalIgnoreCase)).ToList();
        if (mismos.Count > 0)
            yield return new("CFG-015", Advertencia, $"Destino compartido con {string.Join(", ", mismos.Select(x => x.ClaveEntidad))}", "etl_configuracion",
                "Dos configuraciones activas escriben en la misma tabla; revisa que sea intencional.", Accion: Acc.A("Revisar destino", c.Ruta));
    }
}

/// <summary>SP-001, SP-002, SP-004, SP-005, SP-006, SP-007: procedimientos asociados.</summary>
public class ReglaProcedimientos : IRegla<ContextoConfiguracion>
{
    private static readonly Regex EsquemaTabla = new(@"^[A-Za-z_][\w$]*\.[A-Za-z_][\w$]*$", RegexOptions.Compiled);
    private static readonly string[] ParamsSync = ["p_tabla_landing", "p_tabla_staging", "p_pk"];

    public IEnumerable<Hallazgo> Evaluar(ContextoConfiguracion c)
    {
        const string T = "etl_configuracion_procedure";
        var activos = c.Procedimientos.Where(p => p.Activo).ToList();
        if (!c.Cfg.EjecutaProcedure)
        {
            yield return activos.Count > 0
                ? new("SP-002", Advertencia, "Tiene procedimientos activos pero ejecuta_procedure = false", "etl_configuracion",
                    "Los procedimientos no se ejecutarán.", Accion: Acc.A("Editar configuración", c.Ruta))
                : new("SP-001", NoAplica, "Procedimientos asociados", T, "La configuración no ejecuta procedimientos.");
            yield break;
        }
        if (activos.Count == 0)
        {
            yield return new("SP-001", Error, "ejecuta_procedure = true sin procedimientos activos", T,
                "El motor intentará ejecutar procedimientos que no existen.",
                ["Registrar el procedimiento", "Replicar los procedimientos de otra configuración", "Desactivar ejecuta_procedure"],
                Acc.A("Registrar procedimiento", c.Ruta));
            yield break;
        }
        var ordenes = activos.Select(p => p.OrdenEjecucion).OrderBy(x => x).ToList();
        if (ordenes.Where((o, i) => o != ordenes[0] + i).Any())
            yield return new("SP-007", Advertencia, $"Huecos en el orden de los procedimientos ({string.Join(", ", ordenes)})", T, "Revisa que no falte ninguno.");
        foreach (var p in activos)
        {
            var cx = c.I.Conexion(p.IdConexion);
            if (cx is null || !cx.Activo)
                yield return new("SP-004", Error, $"Procedimiento {p.ObjetoEjecucion} usa una conexión {(cx is null ? "inexistente" : "inactiva")}", T,
                    "No podrá ejecutarse.", Accion: Acc.A("Revisar procedimiento", c.Ruta));
            JsonElement? json = null;
            if (!string.IsNullOrWhiteSpace(p.ParametrosEjecucion))
            {
                string? error = null;
                try { using var d = JsonDocument.Parse(p.ParametrosEjecucion); if (d.RootElement.ValueKind == JsonValueKind.Object) json = d.RootElement.Clone(); else error = "no es un objeto"; }
                catch (JsonException ex) { error = ex.Message; }
                if (error is not null)
                    yield return new("SP-005", Error, $"Parámetros inválidos en {p.ObjetoEjecucion}", T, $"parametros_ejecucion debe ser un objeto JSON: {error}.");
            }
            if (string.Equals(p.ObjetoEjecucion.Trim(), "control.sp_sync_tabla", StringComparison.OrdinalIgnoreCase))
            {
                var faltan = ParamsSync.Where(k => json is not { } j || !j.TryGetProperty(k, out var v) || v.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(v.GetString())).ToList();
                var formato = ParamsSync.Take(2).Where(k => json is { } j && j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(v.GetString()) && !EsquemaTabla.IsMatch(v.GetString()!)).ToList();
                if (faltan.Count > 0)
                    yield return new("SP-006", Advertencia, $"Faltan parámetros de sp_sync_tabla: {string.Join(", ", faltan)}", T, "Son parámetros de la firma del procedimiento.");
                else if (formato.Count > 0)
                    yield return new("SP-006", Advertencia, $"{string.Join(", ", formato)} sin formato esquema.tabla", T, "sp_sync_tabla espera tablas calificadas.");
                else
                    yield return new("SP-006", Correcto, $"sp_sync_tabla (orden {p.OrdenEjecucion}) con parámetros completos", T, "Coincide con la firma del procedimiento.");
            }
        }
    }
}
