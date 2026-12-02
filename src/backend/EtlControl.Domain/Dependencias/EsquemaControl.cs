namespace EtlControl.Domain.Dependencias;

public enum TipoRelacion { FK, Logica }
public enum AlBorrarPadre { Bloquea, Cascada, Nada }

/// <summary>Una relación del esquema control (documentacion/03 §3.2).</summary>
public record Relacion(string Id, string TablaHija, string Columna, string TablaPadre, TipoRelacion Tipo, AlBorrarPadre AlBorrar,
    bool SeReplicaConPadre, string Descripcion);

/// <summary>
/// Grafo del esquema definido en código (no en la BD). Lo leen el análisis de impacto, el diagrama,
/// el orden topológico de inserción y el motor de replicación.
/// </summary>
public static class EsquemaControl
{
    public const string Conexion = "etl_conexion";
    public const string Propiedad = "etl_conexion_propiedad";
    public const string Proceso = "etl_proceso";
    public const string Correo = "etl_proceso_correo";
    public const string Configuracion = "etl_configuracion";
    public const string Procedimiento = "etl_configuracion_procedure";

    public static readonly IReadOnlyList<string> TablasConfiguracion = [Conexion, Propiedad, Proceso, Correo, Configuracion, Procedimiento];
    public static readonly IReadOnlyList<string> TablasOperativas =
        ["etl_ejecucion", "etl_ejecucion_detalle", "etl_error", "etl_checkpoint", "etl_notificacion", "etl_bloqueo_log"];

    public static readonly IReadOnlyList<Relacion> Relaciones =
    [
        new("R1", Propiedad, "id_conexion", Conexion, TipoRelacion.FK, AlBorrarPadre.Bloquea, true, "Propiedades de la conexión"),
        new("R2", Correo, "id_proceso", Proceso, TipoRelacion.FK, AlBorrarPadre.Bloquea, true, "Destinatarios del proceso"),
        new("R3", Configuracion, "id_proceso", Proceso, TipoRelacion.FK, AlBorrarPadre.Bloquea, true, "Configuraciones del proceso"),
        new("R4", Configuracion, "id_conexion_origen", Conexion, TipoRelacion.FK, AlBorrarPadre.Bloquea, false, "Conexión de origen"),
        new("R5", Configuracion, "id_conexion_destino", Conexion, TipoRelacion.FK, AlBorrarPadre.Bloquea, false, "Conexión de destino"),
        new("R6", Procedimiento, "id_configuracion", Configuracion, TipoRelacion.FK, AlBorrarPadre.Cascada, true, "Procedimientos de la configuración"),
        new("R7", Procedimiento, "id_conexion", Conexion, TipoRelacion.FK, AlBorrarPadre.Bloquea, false, "Conexión del procedimiento"),
        new("R8", "etl_checkpoint", "id_ejecucion", "etl_ejecucion", TipoRelacion.FK, AlBorrarPadre.Bloquea, false, "Checkpoint de la ejecución"),
        new("R9", "etl_notificacion", "id_ejecucion", "etl_ejecucion", TipoRelacion.FK, AlBorrarPadre.Bloquea, false, "Notificación de la ejecución"),
        new("L1", "etl_ejecucion", "id_proceso", Proceso, TipoRelacion.Logica, AlBorrarPadre.Nada, false, "Ejecuciones del proceso"),
        new("L2", "etl_ejecucion_detalle", "id_ejecucion", "etl_ejecucion", TipoRelacion.Logica, AlBorrarPadre.Nada, false, "Detalles de la ejecución"),
        new("L3", "etl_ejecucion_detalle", "id_configuracion", Configuracion, TipoRelacion.Logica, AlBorrarPadre.Nada, false, "Historial de la configuración"),
        new("L4", "etl_error", "id_ejecucion_detalle", "etl_ejecucion_detalle", TipoRelacion.Logica, AlBorrarPadre.Nada, false, "Errores del detalle"),
        new("L5", "etl_checkpoint", "id_configuracion", Configuracion, TipoRelacion.Logica, AlBorrarPadre.Nada, false, "Checkpoints de la configuración"),
        new("L6", "etl_bloqueo_log", "id_corrida", "etl_ejecucion", TipoRelacion.Logica, AlBorrarPadre.Nada, false, "Bloqueos de la corrida (uuid vs varchar)"),
    ];

    public static IEnumerable<Relacion> HijasDe(string tabla) => Relaciones.Where(r => r.TablaPadre == tabla);
    public static IEnumerable<Relacion> PadresDe(string tabla) => Relaciones.Where(r => r.TablaHija == tabla);

    /// <summary>Orden topológico de inserción de las tablas de configuración (§3.5), calculado del grafo.</summary>
    public static IReadOnlyList<string> OrdenInsercion()
    {
        var pendientes = TablasConfiguracion.ToList();
        var orden = new List<string>();
        while (pendientes.Count > 0)
        {
            var listo = pendientes.First(t => PadresDe(t).Where(r => r.Tipo == TipoRelacion.FK).All(r => orden.Contains(r.TablaPadre)));
            orden.Add(listo);
            pendientes.Remove(listo);
        }
        return orden;
    }
}
