using EtlControl.Application.Comun;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Catalogos;

public class ProcesosService(IControlDb db, IAuditoria auditoria, IValidator<ProcesoGuardar> validador, IValidator<CorreoGuardar> validadorCorreo)
{
    private const string Tabla = "etl_proceso";

    public async Task<Pagina<ProcesoDto>> ListarAsync(ConsultaLista c, bool? activo, CancellationToken ct)
    {
        var q = db.Procesos.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.ClaveProceso, b) || EF.Functions.ILike(x.Nombre, b) || EF.Functions.ILike(x.Descripcion ?? "", b));
        }
        if (activo.HasValue) q = q.Where(x => x.Activo == activo);
        q = (c.Orden?.ToLowerInvariant()) switch
        {
            "nombre" => c.Desc ? q.OrderByDescending(x => x.Nombre) : q.OrderBy(x => x.Nombre),
            "id" => c.Desc ? q.OrderByDescending(x => x.IdProceso) : q.OrderBy(x => x.IdProceso),
            _ => c.Desc ? q.OrderByDescending(x => x.ClaveProceso) : q.OrderBy(x => x.ClaveProceso),
        };
        return await q.Select(Proyeccion).PaginarAsync(c, ct);
    }

    private static readonly System.Linq.Expressions.Expression<Func<Proceso, ProcesoDto>> Proyeccion = x => new ProcesoDto(
        x.IdProceso, x.ClaveProceso, x.Nombre, x.Descripcion, x.Activo, x.EnviarCorreo, x.EnviarCorreoDiario, x.FechaCreacion,
        x.FechaAlta, x.UsuarioAlta, x.FechaModificacion, x.UsuarioModificacion, x.Version, x.Configuraciones.Count, x.Correos.Count);

    public async Task<ProcesoDto> ObtenerAsync(long id, CancellationToken ct) =>
        await db.Procesos.AsNoTracking().Where(x => x.IdProceso == id).Select(Proyeccion).FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException(Tabla, id);

    public async Task<ProcesoDto> CrearAsync(ProcesoGuardar d, CancellationToken ct)
    {
        await validador.ValidateAndThrowAsync(d, ct);
        await ValidarClaveUnicaAsync(d.ClaveProceso, null, ct);
        ValidarCorreosSinDuplicar(d.Correos ?? []);
        var e = new Proceso { ClaveProceso = d.ClaveProceso.Trim(), Nombre = d.Nombre.Trim(), Descripcion = d.Descripcion, Activo = d.Activo, EnviarCorreo = d.EnviarCorreo, EnviarCorreoDiario = d.EnviarCorreoDiario, FechaCreacion = DateTime.Now };
        foreach (var c in d.Correos ?? []) e.Correos.Add(new ProcesoCorreo { Correo = c.Correo.Trim(), Tipo = c.Tipo, Activo = c.Activo, FechaCreacion = DateTime.Now });
        db.Procesos.Add(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("CREAR", Tabla, $"{e.ClaveProceso} (id {e.IdProceso}, {e.Correos.Count} destinatarios)", datos: d);
        return await ObtenerAsync(e.IdProceso, ct);
    }

    public async Task<ProcesoDto> ActualizarAsync(long id, ProcesoGuardar d, CancellationToken ct)
    {
        await validador.ValidateAndThrowAsync(d, ct);
        var e = await db.Procesos.FirstOrDefaultAsync(x => x.IdProceso == id, ct) ?? throw new NoEncontradoException(Tabla, id);
        await ValidarClaveUnicaAsync(d.ClaveProceso, id, ct);
        if (d.Version is { } v) db.EsperarVersion(e, v);
        var antes = new { e.ClaveProceso, e.Nombre, e.Descripcion, e.Activo, e.EnviarCorreo, e.EnviarCorreoDiario };
        e.ClaveProceso = d.ClaveProceso.Trim(); e.Nombre = d.Nombre.Trim(); e.Descripcion = d.Descripcion; e.Activo = d.Activo;
        e.EnviarCorreo = d.EnviarCorreo; e.EnviarCorreoDiario = d.EnviarCorreoDiario;
        await db.GuardarAsync(ct);
        auditoria.Registrar("EDITAR", Tabla, $"{e.ClaveProceso} (id {id})", datos: new { antes, despues = d });
        return await ObtenerAsync(id, ct);
    }

    public async Task<ProcesoDto> CambiarActivoAsync(long id, CambioActivo d, CancellationToken ct)
    {
        var e = await db.Procesos.FirstOrDefaultAsync(x => x.IdProceso == id, ct) ?? throw new NoEncontradoException(Tabla, id);
        db.EsperarVersion(e, d.Version);
        e.Activo = d.Activo;
        await db.GuardarAsync(ct);
        var activas = await db.Configuraciones.CountAsync(c => c.IdProceso == id && c.Activo, ct);
        auditoria.Registrar(d.Activo ? "ACTIVAR" : "DESACTIVAR", Tabla, $"{e.ClaveProceso} (id {id}); {activas} configuración(es) activa(s)");
        return await ObtenerAsync(id, ct);
    }

    public async Task<ImpactoDto> ImpactoAsync(long id, CancellationToken ct)
    {
        if (!await db.Procesos.AnyAsync(x => x.IdProceso == id, ct)) throw new NoEncontradoException(Tabla, id);
        var usos = await db.Configuraciones.Where(c => c.IdProceso == id)
            .Select(c => new UsoDto("CONFIGURACION", c.IdConfiguracion, c.ClaveEntidad, c.Activo, c.IdProceso, c.Proceso!.ClaveProceso)).ToListAsync(ct);
        var correos = await db.Correos.Where(c => c.IdProceso == id).Select(c => "Destinatario " + c.Tipo + " " + c.Correo).ToListAsync(ct);
        var ejecuciones = await db.Ejecuciones.CountAsync(x => x.IdProceso == id, ct); // relación lógica L1
        var dependientes = correos.ToList();
        if (ejecuciones > 0) dependientes.Add($"{ejecuciones} ejecución(es) en el historial");
        var puede = usos.Count == 0 && correos.Count == 0 && ejecuciones == 0;
        return new ImpactoDto(Tabla, id, usos, dependientes, puede,
            puede ? null : "El proceso tiene configuraciones, destinatarios o historial de ejecuciones. Desactívalo en lugar de eliminarlo.");
    }

    public async Task EliminarAsync(long id, CancellationToken ct)
    {
        var impacto = await ImpactoAsync(id, ct);
        if (!impacto.PuedeEliminar) throw new ConflictoException("TIENE_DEPENDENCIAS", impacto.MotivoNoEliminar!);
        var e = await db.Procesos.FirstAsync(x => x.IdProceso == id, ct);
        db.Procesos.Remove(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("ELIMINAR", Tabla, $"{e.ClaveProceso} (id {id})", datos: new { e.ClaveProceso, e.Nombre });
    }

    private async Task ValidarClaveUnicaAsync(string clave, long? excepto, CancellationToken ct)
    {
        var c = clave.Trim();
        if (await db.Procesos.AnyAsync(x => x.ClaveProceso == c && x.IdProceso != excepto, ct))
            throw new ConflictoException("UNIQUE_CLAVE_PROCESO", $"Ya existe un proceso con la clave {c}.", "claveProceso");
    }

    private static void ValidarCorreosSinDuplicar(IEnumerable<CorreoGuardar> correos)
    {
        var dup = correos.GroupBy(c => (c.Correo.Trim().ToLowerInvariant(), c.Tipo)).Where(g => g.Count() > 1).Select(g => $"{g.Key.Item2} {g.Key.Item1}").ToList();
        if (dup.Count > 0) throw new ReglaException("CORREO_DUPLICADO", "Hay destinatarios repetidos con el mismo tipo (COR-004).", dup);
    }

    // ---------------- Correos ----------------

    public async Task<Pagina<CorreoDto>> ListarCorreosAsync(ConsultaLista c, long? idProceso, CancellationToken ct)
    {
        var q = db.Correos.AsNoTracking().AsQueryable();
        if (idProceso.HasValue) q = q.Where(x => x.IdProceso == idProceso);
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.Correo, b) || EF.Functions.ILike(x.Proceso!.ClaveProceso, b));
        }
        return await q.OrderBy(x => x.Proceso!.ClaveProceso).ThenBy(x => x.Tipo).ThenBy(x => x.Correo)
            .Select(x => new CorreoDto(x.IdProcesoCorreo, x.IdProceso, x.Proceso!.ClaveProceso, x.Correo, x.Tipo, x.Activo, x.FechaCreacion, x.Version))
            .PaginarAsync(c, ct);
    }

    public async Task<CorreoDto> CrearCorreoAsync(long idProceso, CorreoGuardar d, CancellationToken ct)
    {
        await validadorCorreo.ValidateAndThrowAsync(d, ct);
        var p = await db.Procesos.FirstOrDefaultAsync(x => x.IdProceso == idProceso, ct) ?? throw new NoEncontradoException(Tabla, idProceso);
        await ValidarCorreoUnicoAsync(idProceso, d, null, ct);
        var e = new ProcesoCorreo { IdProceso = idProceso, Correo = d.Correo.Trim(), Tipo = d.Tipo, Activo = d.Activo, FechaCreacion = DateTime.Now };
        db.Correos.Add(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("CREAR", "etl_proceso_correo", $"{p.ClaveProceso}: {e.Tipo} {e.Correo} (id {e.IdProcesoCorreo})");
        return new CorreoDto(e.IdProcesoCorreo, idProceso, p.ClaveProceso, e.Correo, e.Tipo, e.Activo, e.FechaCreacion, e.Version);
    }

    public async Task<CorreoDto> ActualizarCorreoAsync(long id, CorreoGuardar d, CancellationToken ct)
    {
        await validadorCorreo.ValidateAndThrowAsync(d, ct);
        var e = await db.Correos.Include(x => x.Proceso).FirstOrDefaultAsync(x => x.IdProcesoCorreo == id, ct) ?? throw new NoEncontradoException("etl_proceso_correo", id);
        await ValidarCorreoUnicoAsync(e.IdProceso, d, id, ct);
        if (d.Version is { } v) db.EsperarVersion(e, v);
        var antes = new { e.Correo, e.Tipo, e.Activo };
        e.Correo = d.Correo.Trim(); e.Tipo = d.Tipo; e.Activo = d.Activo;
        await db.GuardarAsync(ct);
        auditoria.Registrar("EDITAR", "etl_proceso_correo", $"{e.Proceso!.ClaveProceso}: {e.Tipo} {e.Correo} (id {id})", datos: new { antes, despues = d });
        return new CorreoDto(e.IdProcesoCorreo, e.IdProceso, e.Proceso.ClaveProceso, e.Correo, e.Tipo, e.Activo, e.FechaCreacion, e.Version);
    }

    public async Task EliminarCorreoAsync(long id, CancellationToken ct)
    {
        var e = await db.Correos.Include(x => x.Proceso).FirstOrDefaultAsync(x => x.IdProcesoCorreo == id, ct) ?? throw new NoEncontradoException("etl_proceso_correo", id);
        db.Correos.Remove(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("ELIMINAR", "etl_proceso_correo", $"{e.Proceso!.ClaveProceso}: {e.Tipo} {e.Correo} (id {id})");
    }

    private async Task ValidarCorreoUnicoAsync(long idProceso, CorreoGuardar d, long? excepto, CancellationToken ct)
    {
        var correo = d.Correo.Trim().ToLower();
        if (await db.Correos.AnyAsync(x => x.IdProceso == idProceso && x.Correo.ToLower() == correo && x.Tipo == d.Tipo && x.IdProcesoCorreo != excepto, ct))
            throw new ConflictoException("UNIQUE_CORREO_PROCESO", $"{d.Correo} ya está registrado como {d.Tipo} en este proceso.", "correo");
    }
}
