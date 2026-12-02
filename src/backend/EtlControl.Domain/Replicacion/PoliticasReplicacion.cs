using EtlControl.Domain.Dependencias;

namespace EtlControl.Domain.Replicacion;

/// <summary>Política por columna (documentacion/05 §5.2).</summary>
public enum Politica { NuevoId, Conservar, DebeCambiar, Sugerir, Relacion, Auditoria, Vaciar, Sensible, Revisar }

public enum TipoDato { Texto, Entero, Booleano, Json, Id }

/// <summary>Columna replicable: nombre en BD, etiqueta, política, tipo, si es obligatoria y longitud máxima.</summary>
public record ColumnaReplicable(string Columna, string Etiqueta, Politica Politica, TipoDato Tipo, bool Obligatoria = false, int? Longitud = null,
    string? Referencia = null, string[]? Valores = null);

/// <summary>Las políticas de las 6 tablas de configuración. Agregar una tabla = declarar sus columnas aquí.</summary>
public static class PoliticasReplicacion
{
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<ColumnaReplicable>> Tablas = new Dictionary<string, IReadOnlyList<ColumnaReplicable>>
    {
        [EsquemaControl.Conexion] =
        [
            new("id_conexion", "ID", Politica.NuevoId, TipoDato.Id),
            new("clave_conexion", "Clave", Politica.DebeCambiar, TipoDato.Texto, true, 50),
            new("nombre", "Nombre", Politica.Sugerir, TipoDato.Texto, true, 150),
            new("tipo_conexion", "Tipo", Politica.Conservar, TipoDato.Texto, true, 30),
            new("activo", "Activa", Politica.Conservar, TipoDato.Booleano, true),
            new("descripcion", "Descripción", Politica.Conservar, TipoDato.Texto),
            new("fecha_alta", "Auditoría", Politica.Auditoria, TipoDato.Texto),
        ],
        [EsquemaControl.Propiedad] =
        [
            new("id_propiedad", "ID", Politica.NuevoId, TipoDato.Id),
            new("id_conexion", "Conexión", Politica.Relacion, TipoDato.Id, true, Referencia: EsquemaControl.Conexion),
            new("nombre_propiedad", "Propiedad", Politica.Conservar, TipoDato.Texto, true, 100),
            new("valor_propiedad", "Valor", Politica.Conservar, TipoDato.Texto),
        ],
        [EsquemaControl.Proceso] =
        [
            new("id_proceso", "ID", Politica.NuevoId, TipoDato.Id),
            new("clave_proceso", "Clave", Politica.DebeCambiar, TipoDato.Texto, true, 50),
            new("nombre", "Nombre", Politica.Sugerir, TipoDato.Texto, true, 200),
            new("descripcion", "Descripción", Politica.Conservar, TipoDato.Texto),
            new("activo", "Activo", Politica.Conservar, TipoDato.Booleano, true),
            new("enviar_correo", "Envía correo", Politica.Conservar, TipoDato.Booleano, true),
            new("enviar_correo_diario", "Correo diario", Politica.Conservar, TipoDato.Booleano, true),
            new("fecha_actualizacion", "Fecha de actualización", Politica.Vaciar, TipoDato.Texto),
            new("fecha_alta", "Auditoría", Politica.Auditoria, TipoDato.Texto),
        ],
        [EsquemaControl.Correo] =
        [
            new("id_proceso_correo", "ID", Politica.NuevoId, TipoDato.Id),
            new("id_proceso", "Proceso", Politica.Relacion, TipoDato.Id, true, Referencia: EsquemaControl.Proceso),
            new("correo", "Correo", Politica.Conservar, TipoDato.Texto, true, 250),
            new("tipo", "Tipo", Politica.Conservar, TipoDato.Texto, true, 10, Valores: ["TO", "CC", "BCC"]),
            new("activo", "Activo", Politica.Conservar, TipoDato.Booleano, true),
        ],
        [EsquemaControl.Configuracion] =
        [
            new("id_configuracion", "ID", Politica.NuevoId, TipoDato.Id),
            new("id_proceso", "Proceso", Politica.Relacion, TipoDato.Id, true, Referencia: EsquemaControl.Proceso),
            new("clave_entidad", "Clave de entidad", Politica.DebeCambiar, TipoDato.Texto, true, 100),
            new("descripcion", "Descripción", Politica.Conservar, TipoDato.Texto),
            new("activo", "Activa", Politica.Conservar, TipoDato.Booleano, true),
            new("orden_ejecucion", "Orden", Politica.Sugerir, TipoDato.Entero, true),
            new("id_conexion_origen", "Conexión origen", Politica.Relacion, TipoDato.Id, true, Referencia: EsquemaControl.Conexion),
            new("esquema_origen", "Esquema origen", Politica.Conservar, TipoDato.Texto, false, 200),
            new("objeto_origen", "Objeto origen", Politica.Conservar, TipoDato.Texto, false, 300),
            new("query_origen", "Query origen", Politica.Revisar, TipoDato.Texto),
            new("id_conexion_destino", "Conexión destino", Politica.Relacion, TipoDato.Id, true, Referencia: EsquemaControl.Conexion),
            new("esquema_destino", "Esquema destino", Politica.Conservar, TipoDato.Texto, false, 200),
            new("objeto_destino", "Objeto destino", Politica.Revisar, TipoDato.Texto, true, 300),
            new("tipo_carga", "Tipo de carga", Politica.Conservar, TipoDato.Texto, true, 20, Valores: ["FULL", "DELTA", "APPEND", "COMPLETA", "INCREMENTAL"]),
            new("pre_truncate", "Pre-truncate", Politica.Conservar, TipoDato.Booleano, true),
            new("batch_size", "Batch size", Politica.Conservar, TipoDato.Entero),
            new("observaciones", "Observaciones", Politica.Conservar, TipoDato.Texto),
            new("expresion_delta", "Expresión delta", Politica.Revisar, TipoDato.Texto),
            new("num_columnas_resta", "Núm. columnas resta", Politica.Conservar, TipoDato.Entero),
            new("ejecuta_procedure", "Ejecuta procedure", Politica.Conservar, TipoDato.Booleano, true),
            new("tipo_tarea", "Tipo de tarea", Politica.Conservar, TipoDato.Texto, true, 30, Valores: ["EXTRACCION", "SQL_TRANSFORM"]),
            new("auto_crear_destino", "Auto crear destino", Politica.Conservar, TipoDato.Booleano, true),
            new("fecha_alta", "Auditoría", Politica.Auditoria, TipoDato.Texto),
        ],
        [EsquemaControl.Procedimiento] =
        [
            new("id_configuracion_procedure", "ID", Politica.NuevoId, TipoDato.Id),
            new("id_configuracion", "Configuración", Politica.Relacion, TipoDato.Id, true, Referencia: EsquemaControl.Configuracion),
            new("orden_ejecucion", "Orden", Politica.Conservar, TipoDato.Entero, true),
            new("id_conexion", "Conexión", Politica.Relacion, TipoDato.Id, true, Referencia: EsquemaControl.Conexion),
            new("objeto_ejecucion", "Objeto", Politica.Conservar, TipoDato.Texto, true, 200),
            new("parametros_ejecucion", "Parámetros", Politica.Revisar, TipoDato.Json),
            new("activo", "Activo", Politica.Conservar, TipoDato.Booleano, true),
            new("observaciones", "Observaciones", Politica.Conservar, TipoDato.Texto, false, 500),
        ],
    };
}
