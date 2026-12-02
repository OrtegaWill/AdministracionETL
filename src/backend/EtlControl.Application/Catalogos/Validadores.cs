using System.Text.Json;
using EtlControl.Domain.Entidades;
using FluentValidation;

namespace EtlControl.Application.Catalogos;

// Validaciones estructurales tomadas del DDL (longitudes, NOT NULL, CHECK).
// Las reglas de negocio y de dependencias son del motor de diagnóstico (Fase 4).

public class ConexionValidador : AbstractValidator<ConexionGuardar>
{
    public ConexionValidador()
    {
        RuleFor(x => x.ClaveConexion).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Nombre).NotEmpty().MaximumLength(150);
        RuleFor(x => x.TipoConexion).NotEmpty().MaximumLength(30);
        RuleForEach(x => x.Propiedades).SetValidator(new PropiedadValidador());
    }
}

public class PropiedadValidador : AbstractValidator<PropiedadGuardar>
{
    public PropiedadValidador() => RuleFor(x => x.NombrePropiedad).NotEmpty().MaximumLength(100);
}

public class ProcesoValidador : AbstractValidator<ProcesoGuardar>
{
    public ProcesoValidador()
    {
        RuleFor(x => x.ClaveProceso).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Nombre).NotEmpty().MaximumLength(200);
        RuleForEach(x => x.Correos).SetValidator(new CorreoValidador());
    }
}

public class CorreoValidador : AbstractValidator<CorreoGuardar>
{
    public CorreoValidador()
    {
        RuleFor(x => x.Correo).NotEmpty().MaximumLength(250).EmailAddress().WithMessage("Formato de correo inválido (COR-003).");
        RuleFor(x => x.Tipo).Must(t => Valores.TiposCorreo.Contains(t)).WithMessage("El tipo debe ser TO, CC o BCC.");
    }
}

public class ConfiguracionValidador : AbstractValidator<ConfiguracionGuardar>
{
    public ConfiguracionValidador()
    {
        RuleFor(x => x.IdProceso).GreaterThan(0);
        RuleFor(x => x.ClaveEntidad).NotEmpty().MaximumLength(100);
        RuleFor(x => x.IdConexionOrigen).GreaterThan(0);
        RuleFor(x => x.IdConexionDestino).GreaterThan(0);
        RuleFor(x => x.EsquemaOrigen).MaximumLength(200);
        RuleFor(x => x.ObjetoOrigen).MaximumLength(300);
        RuleFor(x => x.EsquemaDestino).MaximumLength(200);
        RuleFor(x => x.ObjetoDestino).NotEmpty().MaximumLength(300);
        RuleFor(x => x.TipoCarga).Must(t => Valores.TiposCarga.Contains(t)).WithMessage("tipo_carga debe ser FULL, DELTA, APPEND, COMPLETA o INCREMENTAL.");
        RuleFor(x => x.TipoTarea).Must(t => Valores.TiposTarea.Contains(t)).WithMessage("tipo_tarea debe ser EXTRACCION o SQL_TRANSFORM.");
        RuleFor(x => x.BatchSize).GreaterThan(0).When(x => x.BatchSize.HasValue);
    }
}

public class ProcedimientoValidador : AbstractValidator<ProcedimientoGuardar>
{
    public ProcedimientoValidador()
    {
        RuleFor(x => x.IdConexion).GreaterThan(0);
        RuleFor(x => x.ObjetoEjecucion).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Observaciones).MaximumLength(500);
        RuleFor(x => x.ParametrosEjecucion).Must(EsObjetoJson!).When(x => !string.IsNullOrWhiteSpace(x.ParametrosEjecucion))
            .WithMessage("parametros_ejecucion debe ser un objeto JSON válido (SP-005).");
    }

    private static bool EsObjetoJson(string texto)
    {
        try { using var d = JsonDocument.Parse(texto); return d.RootElement.ValueKind == JsonValueKind.Object; }
        catch (JsonException) { return false; }
    }
}
