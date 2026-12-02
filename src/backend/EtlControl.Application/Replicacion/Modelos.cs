using EtlControl.Domain.Diagnostico;

namespace EtlControl.Application.Replicacion;

// Contrato del plan de cambios (documentacion/05 §5.5). Viaja ida y vuelta: el usuario lo edita y lo devuelve.

/// <summary>Qué replicar. Tabla: conexion, proceso o configuracion.</summary>
public record SolicitudPlan(string Tabla, long Id, string Alcance = "completo", long? IdProcesoDestino = null, bool CrearInactivo = true);

public class ValidacionCampo
{
    public string Severidad { get; set; } = Domain.Diagnostico.Severidad.Correcto;
    public string Mensaje { get; set; } = "";
}

public class CampoPlan
{
    public string Columna { get; set; } = "";
    public string Etiqueta { get; set; } = "";
    public string Politica { get; set; } = "";
    /// <summary>copiar, cambiar, generar, reasignar, vaciar, revisar, automático (la BD).</summary>
    public string Accion { get; set; } = "";
    public string Tipo { get; set; } = "";
    public bool Editable { get; set; }
    public bool Obligatoria { get; set; }
    public string? Referencia { get; set; }
    public string[]? Valores { get; set; }
    public string? Original { get; set; }
    /// <summary>Texto del valor propuesto. En columnas de relación: un id existente o la referencia ($cx1) a otra operación del plan.</summary>
    public string? Propuesto { get; set; }
    /// <summary>Texto legible de Original/Propuesto en relaciones (clave del registro).</summary>
    public string? OriginalTexto { get; set; }
    public string? PropuestoTexto { get; set; }
    public ValidacionCampo? Validacion { get; set; }
}

public class OperacionPlan
{
    public string Ref { get; set; } = "";
    public string Tabla { get; set; } = "";
    public string Accion { get; set; } = "INSERTAR";
    public long OrigenId { get; set; }
    public string Descripcion { get; set; } = "";
    public bool Incluir { get; set; } = true;
    /// <summary>D3: propiedad sensible, viene desmarcada y el usuario decide.</summary>
    public bool Sensible { get; set; }
    public string? PadreRef { get; set; }
    public List<CampoPlan> Campos { get; set; } = [];
}

public record RegistroReutilizado(string Tabla, long Id, string Clave, string Motivo);

public class PlanReplicacion
{
    public string Tabla { get; set; } = "";
    public long IdOrigen { get; set; }
    public string Alcance { get; set; } = "";
    public long? IdProcesoDestino { get; set; }
    public bool CrearInactivo { get; set; }
    /// <summary>La primera es el registro principal; las demás, sus dependientes.</summary>
    public List<OperacionPlan> Operaciones { get; set; } = [];
    public List<RegistroReutilizado> Reutilizados { get; set; } = [];
    // Resultado de validar (lo llena el servidor).
    public List<Hallazgo> Hallazgos { get; set; } = [];
    public int Errores { get; set; }
    public bool Funcional { get; set; }
}

public record RegistroCreado(string Ref, string Tabla, long Id, string Descripcion);

public record ResultadoReplicacion(IReadOnlyList<RegistroCreado> Creados, IReadOnlyList<RegistroReutilizado> Reutilizados,
    IReadOnlyList<Hallazgo> Hallazgos, bool Funcional, string Ruta);
