using EtlControl.Application.Comun;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Catalogos;

public class ConfiguracionesService(IControlDb db, IAuditoria auditoria, IValidator<ConfiguracionGuardar> validador, IValidator<ProcedimientoGuardar> validadorProc)
{
    private const string Tabla = "etl_configuracion";
    private const string TablaProc = "etl_configuracion_procedure";

    public async Task<Pagina<ConfiguracionDto>> ListarAsync(ConsultaLista c, long? idProceso, long? idConexion, string? tipoCarga, bool? activo, CancellationToken ct)
    {
        var q = db.Configuraciones.AsNoTracking().AsQueryable();
        if (idProceso.HasValue) q = q.Where(x => x.IdProceso == idProceso);
        if (idConexion.HasValue) q = q.Where(x => x.IdConexionOrigen == idConexion || x.IdConexionDestino == idConexion);
        if (!string.IsNullOrWhiteSpace(tipoCarga)) q = q.Where(x => x.TipoCarga == tipoCarga);
        if (activo.HasValue) q = q.Where(x => x.Activo == activo);
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.ClaveEntidad, b) || EF.Functions.ILike(x.ObjetoDestino, b)
                || EF.Functions.ILike(x.ObjetoOrigen ?? "", b) || EF.Functions.ILike(x.Proceso!.ClaveProceso, b));
        }
        q = (c.Orden?.ToLowerInvariant()) switch
        {
            "claveentidad" => c.Desc ? q.OrderByDescending(x => x.ClaveEntidad) : q.OrderBy(x => x.ClaveEntidad),
            "id" => c.Desc ? q.OrderByDescending(x => x.IdConfiguracion) : q.OrderBy(x => x.IdConfiguracion),
            _ => c.Desc
                ? q.OrderByDescending(x => x.Proceso!.ClaveProceso).ThenByDescending(x => x.OrdenEjecucion)
                : q.OrderBy(x => x.Proceso!.ClaveProceso).ThenBy(x => x.OrdenEjecucion).ThenBy(x => x.ClaveEntidad),
        };
        return await q.Select(Proyeccion).PaginarAsync(c, ct);
    }

    private static readonly System.Linq.Expressions.Expression<Func<Configuracion, ConfiguracionDto>> Proyeccion = x => new ConfiguracionDto(
        x.IdConfiguracion, x.IdProceso, x.Proceso!.ClaveProceso, x.ClaveEntidad, x.Descripcion, x.Activo, x.OrdenEjecucion,
        x.IdConexionOrigen, x.ConexionOrigen!.ClaveConexion, x.EsquemaOrigen, x.ObjetoOrigen, x.QueryOrigen,
        x.IdConexionDestino, x.ConexionDestino!.ClaveConexion, x.EsquemaDestino, x.ObjetoDestino,
        x.TipoCarga, x.PreTruncate, x.BatchSize, x.Observaciones, x.ExpresionDelta, x.NumColumnasResta,
        x.EjecutaProcedure, x.TipoTarea, x.AutoCrearDestino,
        x.FechaAlta, x.UsuarioAlta, x.FechaModificacion, x.UsuarioModificacion, x.Version, x.Procedimientos.Count);

    public async Task<ConfiguracionDto> ObtenerAsync(long id, CancellationToken ct) =>
        await db.Configuraciones.AsNoTracking().Where(x => x.IdConfiguracion == id).Select(Proyeccion).FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException(Tabla, id);

    public async Task<ConfiguracionDto> CrearAsync(ConfiguracionGuardar d, CancellationToken ct)
    {
        await validador.ValidateAndThrowAsync(d, ct);
        await ValidarReferenciasAsync(d, ct);
        await ValidarClaveUnicaAsync(d.IdProceso, d.ClaveEntidad, null, ct);
        var e = new Configuracion();
        Copiar(d, e);
        db.Configuraciones.Add(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("CREAR", Tabla, $"{e.ClaveEntidad} (id {e.IdConfiguracion}, proceso {e.IdProceso})", datos: d);
        return await ObtenerAsync(e.IdConfiguracion, ct);
    }

    public async Task<ConfiguracionDto> ActualizarAsync(long id, ConfiguracionGuardar d, CancellationToken ct)
    {
        await validador.ValidateAndThrowAsync(d, ct);
        var e = await db.Configuraciones.FirstOrDefaultAsync(x => x.IdConfiguracion == id, ct) ?? throw new NoEncontradoException(Tabla, id);
        await ValidarReferenciasAsync(d, ct);
        await ValidarClaveUnicaAsync(d.IdProceso, d.ClaveEntidad, id, ct);
        if (d.Version is { } v) db.EsperarVersion(e, v);
        var antes = Instantanea(e);
        Copiar(d, e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("EDITAR", Tabla, $"{e.ClaveEntidad} (id {id})", datos: new { antes, despues = d });
        return await ObtenerAsync(id, ct);
    }

    public async Task<ConfiguracionDto> CambiarActivoAsync(long id, CambioActivo d, CancellationToken ct)
    {
        var e = await db.Configuraciones.FirstOrDefaultAsync(x => x.IdConfiguracion == id, ct) ?? throw new NoEncontradoException(Tabla, id);
        db.EsperarVersion(e, d.Version);
        e.Activo = d.Activo;
        await db.GuardarAsync(ct);
        auditoria.Registrar(d.Activo ? "ACTIVAR" : "DESACTIVAR", Tabla, $"{e.ClaveEntidad} (id {id})");
        return await ObtenerAsync(id, ct);
    }

    public async Task<ImpactoDto> ImpactoAsync(long id, CancellationToken ct)
    {
        var e = await db.Configuraciones.AsNoTracking().FirstOrDefaultAsync(x => x.IdConfiguracion == id, ct) ?? throw new NoEncontradoException(Tabla, id);
        var procs = await db.Procedimientos.Where(p => p.IdConfiguracion == id).OrderBy(p => p.OrdenEjecucion)
            .Select(p => "Procedimiento " + p.OrdenEjecucion + ": " + p.ObjetoEjecucion).ToListAsync(ct);
        // Relaciones lógicas sin FK (L3, L4): historial que quedaría huérfano.
        var detalles = await db.Detalles.CountAsync(x => x.IdConfiguracion == id, ct);
        var checkpoints = await db.Checkpoints.CountAsync(x => x.IdConfiguracion == id, ct);
        var dependientes = procs.ToList();
        if (detalles > 0) dependientes.Add($"{detalles} detalle(s) de ejecución en el historial");
        if (checkpoints > 0) dependientes.Add($"{checkpoints} checkpoint(s)");
        var puede = detalles == 0 && checkpoints == 0;
        return new ImpactoDto(Tabla, id, [], dependientes, puede,
            puede ? null : "La configuración tiene historial de ejecuciones o checkpoints. Desactívala en lugar de eliminarla.");
    }

    /// <summary>Elimina la configuración. Sus procedimientos se borran en cascada (FK ON DELETE CASCADE), por eso se exige confirmarlo.</summary>
    public async Task EliminarAsync(long id, bool confirmarProcedimientos, CancellationToken ct)
    {
        var impacto = await ImpactoAsync(id, ct);
        if (!impacto.PuedeEliminar) throw new ConflictoException("TIENE_DEPENDENCIAS", impacto.MotivoNoEliminar!);
        var e = await db.Configuraciones.Include(x => x.Procedimientos).FirstAsync(x => x.IdConfiguracion == id, ct);
        if (e.Procedimientos.Count > 0 && !confirmarProcedimientos)
            throw new ReglaException("CONFIRMAR_CASCADA",
                $"Se borrarán también {e.Procedimientos.Count} procedimiento(s) asociados. Confirma para continuar.",
                e.Procedimientos.Select(p => p.ObjetoEjecucion).ToList());
        var datos = new { e.ClaveEntidad, e.IdProceso, Procedimientos = e.Procedimientos.Select(p => new { p.OrdenEjecucion, p.IdConexion, p.ObjetoEjecucion, p.ParametrosEjecucion }) };
        db.Configuraciones.Remove(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("ELIMINAR", Tabla, $"{e.ClaveEntidad} (id {id}) con {e.Procedimientos.Count} procedimiento(s)", datos: datos);
    }

    private async Task ValidarReferenciasAsync(ConfiguracionGuardar d, CancellationToken ct)
    {
        var errores = new List<string>();
        if (!await db.Procesos.AnyAsync(x => x.IdProceso == d.IdProceso, ct)) errores.Add($"No existe el proceso {d.IdProceso}.");
        if (!await db.Conexiones.AnyAsync(x => x.IdConexion == d.IdConexionOrigen, ct)) errores.Add($"No existe la conexión de origen {d.IdConexionOrigen}.");
        if (!await db.Conexiones.AnyAsync(x => x.IdConexion == d.IdConexionDestino, ct)) errores.Add($"No existe la conexión de destino {d.IdConexionDestino}.");
        if (errores.Count > 0) throw new ReglaException("REFERENCIA_INEXISTENTE", "Hay referencias que no existen.", errores);
    }

    private async Task ValidarClaveUnicaAsync(long idProceso, string clave, long? excepto, CancellationToken ct)
    {
        var c = clave.Trim();
        if (await db.Configuraciones.AnyAsync(x => x.IdProceso == idProceso && x.ClaveEntidad == c && x.IdConfiguracion != excepto, ct))
            throw new ConflictoException("UNIQUE_CONFIGURACION_ENTIDAD", $"El proceso ya tiene una configuración con la clave {c}.", "claveEntidad");
    }

    private static void Copiar(ConfiguracionGuardar d, Configuracion e)
    {
        e.IdProceso = d.IdProceso; e.ClaveEntidad = d.ClaveEntidad.Trim(); e.Descripcion = d.Descripcion; e.Activo = d.Activo;
        e.OrdenEjecucion = d.OrdenEjecucion; e.IdConexionOrigen = d.IdConexionOrigen; e.EsquemaOrigen = d.EsquemaOrigen;
        e.ObjetoOrigen = d.ObjetoOrigen; e.QueryOrigen = d.QueryOrigen; e.IdConexionDestino = d.IdConexionDestino;
        e.EsquemaDestino = d.EsquemaDestino; e.ObjetoDestino = d.ObjetoDestino.Trim(); e.TipoCarga = d.TipoCarga;
        e.PreTruncate = d.PreTruncate; e.BatchSize = d.BatchSize; e.Observaciones = d.Observaciones; e.ExpresionDelta = d.ExpresionDelta;
        e.NumColumnasResta = d.NumColumnasResta; e.EjecutaProcedure = d.EjecutaProcedure; e.TipoTarea = d.TipoTarea; e.AutoCrearDestino = d.AutoCrearDestino;
    }

    private static object Instantanea(Configuracion e) => new
    {
        e.IdProceso, e.ClaveEntidad, e.Descripcion, e.Activo, e.OrdenEjecucion, e.IdConexionOrigen, e.EsquemaOrigen, e.ObjetoOrigen, e.QueryOrigen,
        e.IdConexionDestino, e.EsquemaDestino, e.ObjetoDestino, e.TipoCarga, e.PreTruncate, e.BatchSize, e.Observaciones, e.ExpresionDelta,
        e.NumColumnasResta, e.EjecutaProcedure, e.TipoTarea, e.AutoCrearDestino,
    };

    // ---------------- Procedimientos ----------------

    private static readonly System.Linq.Expressions.Expression<Func<ConfiguracionProcedure, ProcedimientoDto>> ProyeccionProc = x => new ProcedimientoDto(
        x.IdConfiguracionProcedure, x.IdConfiguracion, x.Configuracion!.ClaveEntidad, x.OrdenEjecucion, x.IdConexion, x.Conexion!.ClaveConexion,
        x.ObjetoEjecucion, x.ParametrosEjecucion, x.Activo, x.Observaciones, x.Version);

    public async Task<Pagina<ProcedimientoDto>> ListarProcedimientosAsync(ConsultaLista c, long? idConfiguracion, CancellationToken ct)
    {
        var q = db.Procedimientos.AsNoTracking().AsQueryable();
        if (idConfiguracion.HasValue) q = q.Where(x => x.IdConfiguracion == idConfiguracion);
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.ObjetoEjecucion, b) || EF.Functions.ILike(x.Configuracion!.ClaveEntidad, b));
        }
        return await q.OrderBy(x => x.Configuracion!.ClaveEntidad).ThenBy(x => x.OrdenEjecucion).Select(ProyeccionProc).PaginarAsync(c, ct);
    }

    public async Task<ProcedimientoDto> ObtenerProcedimientoAsync(long id, CancellationToken ct) =>
        await db.Procedimientos.AsNoTracking().Where(x => x.IdConfiguracionProcedure == id).Select(ProyeccionProc).FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException(TablaProc, id);

    public async Task<ProcedimientoDto> CrearProcedimientoAsync(long idConfiguracion, ProcedimientoGuardar d, CancellationToken ct)
    {
        await validadorProc.ValidateAndThrowAsync(d, ct);
        if (!await db.Configuraciones.AnyAsync(x => x.IdConfiguracion == idConfiguracion, ct)) throw new NoEncontradoException(Tabla, idConfiguracion);
        await ValidarProcedimientoAsync(idConfiguracion, d, null, ct);
        var e = new ConfiguracionProcedure { IdConfiguracion = idConfiguracion };
        CopiarProc(d, e);
        db.Procedimientos.Add(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("CREAR", TablaProc, $"{e.ObjetoEjecucion} orden {e.OrdenEjecucion} (id {e.IdConfiguracionProcedure}, configuración {idConfiguracion})", datos: d);
        return await ObtenerProcedimientoAsync(e.IdConfiguracionProcedure, ct);
    }

    public async Task<ProcedimientoDto> ActualizarProcedimientoAsync(long id, ProcedimientoGuardar d, CancellationToken ct)
    {
        await validadorProc.ValidateAndThrowAsync(d, ct);
        var e = await db.Procedimientos.FirstOrDefaultAsync(x => x.IdConfiguracionProcedure == id, ct) ?? throw new NoEncontradoException(TablaProc, id);
        await ValidarProcedimientoAsync(e.IdConfiguracion, d, id, ct);
        if (d.Version is { } v) db.EsperarVersion(e, v);
        var antes = new { e.OrdenEjecucion, e.IdConexion, e.ObjetoEjecucion, e.ParametrosEjecucion, e.Activo, e.Observaciones };
        CopiarProc(d, e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("EDITAR", TablaProc, $"{e.ObjetoEjecucion} (id {id})", datos: new { antes, despues = d });
        return await ObtenerProcedimientoAsync(id, ct);
    }

    public async Task<ProcedimientoDto> CambiarActivoProcedimientoAsync(long id, CambioActivo d, CancellationToken ct)
    {
        var e = await db.Procedimientos.FirstOrDefaultAsync(x => x.IdConfiguracionProcedure == id, ct) ?? throw new NoEncontradoException(TablaProc, id);
        db.EsperarVersion(e, d.Version);
        e.Activo = d.Activo;
        await db.GuardarAsync(ct);
        auditoria.Registrar(d.Activo ? "ACTIVAR" : "DESACTIVAR", TablaProc, $"{e.ObjetoEjecucion} (id {id})");
        return await ObtenerProcedimientoAsync(id, ct);
    }

    public async Task EliminarProcedimientoAsync(long id, CancellationToken ct)
    {
        var e = await db.Procedimientos.FirstOrDefaultAsync(x => x.IdConfiguracionProcedure == id, ct) ?? throw new NoEncontradoException(TablaProc, id);
        db.Procedimientos.Remove(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("ELIMINAR", TablaProc, $"{e.ObjetoEjecucion} (id {id}, configuración {e.IdConfiguracion})",
            datos: new { e.IdConfiguracion, e.OrdenEjecucion, e.IdConexion, e.ObjetoEjecucion, e.ParametrosEjecucion });
    }

    private async Task ValidarProcedimientoAsync(long idConfiguracion, ProcedimientoGuardar d, long? excepto, CancellationToken ct)
    {
        if (!await db.Conexiones.AnyAsync(x => x.IdConexion == d.IdConexion, ct))
            throw new ReglaException("REFERENCIA_INEXISTENTE", $"No existe la conexión {d.IdConexion}.");
        if (await db.Procedimientos.AnyAsync(x => x.IdConfiguracion == idConfiguracion && x.OrdenEjecucion == d.OrdenEjecucion && x.IdConfiguracionProcedure != excepto, ct))
            throw new ConflictoException("UNIQUE_ORDEN_PROCEDIMIENTO", $"Ya hay un procedimiento con orden {d.OrdenEjecucion} en esta configuración.", "ordenEjecucion");
    }

    private static void CopiarProc(ProcedimientoGuardar d, ConfiguracionProcedure e)
    {
        e.OrdenEjecucion = d.OrdenEjecucion; e.IdConexion = d.IdConexion; e.ObjetoEjecucion = d.ObjetoEjecucion.Trim();
        e.ParametrosEjecucion = string.IsNullOrWhiteSpace(d.ParametrosEjecucion) ? null : d.ParametrosEjecucion;
        e.Activo = d.Activo; e.Observaciones = d.Observaciones;
    }
}
