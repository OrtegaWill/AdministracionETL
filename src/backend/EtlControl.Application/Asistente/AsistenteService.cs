using EtlControl.Application.Comun;
using EtlControl.Application.Replicacion;
using Microsoft.EntityFrameworkCore;
using EtlControl.Domain.Dependencias;
using EtlControl.Domain.Errores;

namespace EtlControl.Application.Asistente;

/// <summary>Proceso del asistente: con Id se reutiliza uno existente; sin Id se crea con los datos dados.</summary>
public record ProcesoAsistente(long? Id, string? Clave, string? Nombre, string? Descripcion, bool Activo = true, bool EnviarCorreo = false, bool EnviarCorreoDiario = false);

public record CorreoAsistente(string Correo, string Tipo = "TO", bool Activo = true);

/// <summary>
/// Conexión del asistente. Con Id se reutiliza y <see cref="Propiedades"/> son solo las que se le agregan (las faltantes);
/// sin Id se crea con sus propiedades. <see cref="MismaQueOrigen"/> (solo destino) usa la conexión del paso de origen.
/// </summary>
public record ConexionAsistente(long? Id, string? Clave, string? Nombre, string? Tipo, string? Descripcion = null, bool Activo = true,
    Dictionary<string, string?>? Propiedades = null, bool MismaQueOrigen = false);

/// <summary>Procedimiento. Conexion: "origen", "destino" o el id de una conexión existente.</summary>
public record ProcedimientoAsistente(int Orden, string Conexion, string Objeto, string? Parametros, bool Activo = true, string? Observaciones = null);

/// <summary>Borrador completo del asistente (documentacion/06). Configuracion: columnas de etl_configuracion por nombre en la BD.</summary>
public record SolicitudAsistente(
    ProcesoAsistente Proceso,
    List<CorreoAsistente>? Correos,
    ConexionAsistente Origen,
    ConexionAsistente Destino,
    Dictionary<string, string?> Configuracion,
    List<ProcedimientoAsistente>? Procedimientos);

/// <summary>
/// El asistente no tiene motor propio: traduce el borrador a un plan de cambios (el mismo contrato de la replicación)
/// y lo valida, diagnostica y ejecuta con <see cref="MotorReplicacion"/>, en una sola transacción.
/// </summary>
public class AsistenteService(MotorReplicacion motor, IControlDb db)
{
    public async Task<PlanReplicacion> ValidarAsync(SolicitudAsistente s, CancellationToken ct) => await motor.ValidarAsync(await PlanAsync(s, ct), ct);

    public async Task<ResultadoReplicacion> EjecutarAsync(SolicitudAsistente s, CancellationToken ct) =>
        await motor.EjecutarAsync(await PlanAsync(s, ct), ct); // EjecutarAsync vuelve a validar contra la BD

    /// <summary>Plan con las claves de los registros reutilizados (para la pantalla y la bitácora).</summary>
    private async Task<PlanReplicacion> PlanAsync(SolicitudAsistente s, CancellationToken ct)
    {
        var plan = Plan(s);
        for (var j = 0; j < plan.Reutilizados.Count; j++)
        {
            var r = plan.Reutilizados[j];
            string? clave = r.Tabla == EsquemaControl.Proceso
                ? await db.Procesos.Where(x => x.IdProceso == r.Id).Select(x => x.ClaveProceso).FirstOrDefaultAsync(ct)
                : await db.Conexiones.Where(x => x.IdConexion == r.Id).Select(x => x.ClaveConexion).FirstOrDefaultAsync(ct);
            if (clave is null) throw new NoEncontradoException(r.Tabla, r.Id);
            plan.Reutilizados[j] = r with { Clave = clave };
        }
        return plan;
    }

    public static PlanReplicacion Plan(SolicitudAsistente s)
    {
        if (s.Proceso is null || s.Origen is null || s.Destino is null || s.Configuracion is null)
            throw new ReglaException("ASISTENTE_INCOMPLETO", "Faltan proceso, conexiones o configuración.");

        var plan = new PlanReplicacion { Tabla = "asistente", Alcance = "flujo completo", CrearInactivo = false };
        var extra = new List<OperacionPlan>();

        // Paso 1: proceso
        string idProceso;
        if (s.Proceso.Id is { } idp) { idProceso = idp.ToString(); plan.Reutilizados.Add(new(EsquemaControl.Proceso, idp, "", "proceso seleccionado")); }
        else
        {
            idProceso = "$pr1";
            extra.Add(MotorReplicacion.OperacionNueva(EsquemaControl.Proceso, "$pr1", null, new Dictionary<string, string?>
            {
                ["clave_proceso"] = s.Proceso.Clave?.Trim(), ["nombre"] = s.Proceso.Nombre?.Trim(), ["descripcion"] = Nulo(s.Proceso.Descripcion),
                ["activo"] = B(s.Proceso.Activo), ["enviar_correo"] = B(s.Proceso.EnviarCorreo), ["enviar_correo_diario"] = B(s.Proceso.EnviarCorreoDiario),
            }));
        }

        // Paso 2: destinatarios nuevos
        var n = 0;
        foreach (var c in s.Correos ?? [])
            extra.Add(MotorReplicacion.OperacionNueva(EsquemaControl.Correo, $"$co{++n}", idProceso.StartsWith('$') ? idProceso : null, new Dictionary<string, string?>
            {
                ["id_proceso"] = idProceso, ["correo"] = c.Correo?.Trim(), ["tipo"] = c.Tipo, ["activo"] = B(c.Activo),
            }));

        // Pasos 3 y 4: conexiones
        var pp = 0;
        string Conexion(ConexionAsistente c, string referencia, string rol)
        {
            string id;
            if (c.Id is { } idc) { id = idc.ToString(); plan.Reutilizados.Add(new(EsquemaControl.Conexion, idc, "", $"conexión de {rol}")); }
            else
            {
                id = referencia;
                extra.Add(MotorReplicacion.OperacionNueva(EsquemaControl.Conexion, referencia, null, new Dictionary<string, string?>
                {
                    ["clave_conexion"] = c.Clave?.Trim(), ["nombre"] = c.Nombre?.Trim(), ["tipo_conexion"] = c.Tipo, ["descripcion"] = Nulo(c.Descripcion), ["activo"] = B(c.Activo),
                }));
            }
            foreach (var (nombre, valor) in c.Propiedades ?? [])
            {
                if (string.IsNullOrWhiteSpace(nombre)) continue;
                var op = MotorReplicacion.OperacionNueva(EsquemaControl.Propiedad, $"$pp{++pp}", id.StartsWith('$') ? id : null, new Dictionary<string, string?>
                {
                    ["id_conexion"] = id, ["nombre_propiedad"] = nombre.Trim(), ["valor_propiedad"] = valor,
                });
                extra.Add(op);
            }
            return id;
        }
        var origen = Conexion(s.Origen, "$cx1", "origen");
        var destino = s.Destino.MismaQueOrigen ? origen : Conexion(s.Destino, "$cx2", "destino");

        // Paso 5: configuración (la operación principal va primero: es la que se diagnostica y a la que lleva el resultado)
        var valores = new Dictionary<string, string?>(s.Configuracion)
        {
            ["id_proceso"] = idProceso, ["id_conexion_origen"] = origen, ["id_conexion_destino"] = destino,
        };
        var cfg = MotorReplicacion.OperacionNueva(EsquemaControl.Configuracion, "$cf1", null, valores);

        // Paso 6: procedimientos
        var k = 0;
        foreach (var p in s.Procedimientos ?? [])
            extra.Add(MotorReplicacion.OperacionNueva(EsquemaControl.Procedimiento, $"$sp{++k}", "$cf1", new Dictionary<string, string?>
            {
                ["id_configuracion"] = "$cf1", ["orden_ejecucion"] = p.Orden.ToString(),
                ["id_conexion"] = p.Conexion switch { "origen" => origen, "destino" => destino, var x => x },
                ["objeto_ejecucion"] = p.Objeto?.Trim(), ["parametros_ejecucion"] = Nulo(p.Parametros), ["activo"] = B(p.Activo), ["observaciones"] = Nulo(p.Observaciones),
            }));

        plan.Operaciones.Add(cfg);
        plan.Operaciones.AddRange(extra);
        return plan;
    }

    private static string B(bool b) => b ? "true" : "false";
    private static string? Nulo(string? v) => string.IsNullOrWhiteSpace(v) ? null : v;
}
