using EtlControl.Application.Comun;
using EtlControl.Domain.Errores;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace EtlControl.Api.Infra;

/// <summary>Traduce excepciones a application/problem+json con 'codigo', 'detalles' y 'campo'.</summary>
public class ManejadorErrores(IProblemDetailsService problemas, ILogger<ManejadorErrores> log, IAuditoria auditoria) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var (estado, codigo, titulo, detalles, campo) = ex switch
        {
            FluentValidation.ValidationException v => (400, "VALIDACION", "Hay datos inválidos.",
                v.Errors.Select(e => $"{e.PropertyName}: {e.ErrorMessage}").ToList(), v.Errors.FirstOrDefault()?.PropertyName),
            ReglaException r => (r.Estado, r.Codigo, r.Message, r.Detalles.ToList(), null),
            ConflictoException c => (409, c.Codigo, c.Message, new List<string>(), c.Campo),
            NoEncontradoException n => (404, "NO_ENCONTRADO", n.Message, new List<string>(), null),
            PostgresException pg => (500, "BD_" + pg.SqlState, pg.MessageText, new List<string>(), null),
            NpgsqlException or TimeoutException => (503, "BD_NO_DISPONIBLE",
                "No se pudo conectar a la base de datos. Revisa Ajustes > Conexión a BD.", new List<string> { ex.Message }, null),
            BadHttpRequestException b => (400, "SOLICITUD_INVALIDA", b.Message, new List<string>(), null),
            _ => (500, "ERROR_INTERNO", "Ocurrió un error inesperado.", new List<string>(), null),
        };
        if (estado >= 500) log.LogError(ex, "Error en {Ruta}", ctx.Request.Path);
        if (ctx.Request.Method != "GET" && estado != 404)
            auditoria.Registrar(ctx.Request.Method, ctx.Request.Path, titulo, $"ERROR {codigo}");

        ctx.Response.StatusCode = estado;
        var pd = new ProblemDetails { Status = estado, Title = titulo, Type = $"urn:etl-control:{codigo}" };
        pd.Extensions["codigo"] = codigo;
        if (detalles.Count > 0) pd.Extensions["detalles"] = detalles;
        if (campo is not null) pd.Extensions["campo"] = char.ToLowerInvariant(campo[0]) + campo[1..];
        return await problemas.TryWriteAsync(new ProblemDetailsContext { HttpContext = ctx, ProblemDetails = pd, Exception = ex });
    }
}
