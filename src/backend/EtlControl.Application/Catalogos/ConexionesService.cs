using EtlControl.Application.Comun;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace EtlControl.Application.Catalogos;

public class ConexionesService(IControlDb db, IAuditoria auditoria, IValidator<ConexionGuardar> validador, IValidator<PropiedadGuardar> validadorPropiedad)
{
    private const string Tabla = "etl_conexion";

    public async Task<Pagina<ConexionDto>> ListarAsync(ConsultaLista c, string? tipo, bool? activo, CancellationToken ct)
    {
        var q = db.Conexiones.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.ClaveConexion, b) || EF.Functions.ILike(x.Nombre, b) || EF.Functions.ILike(x.Descripcion ?? "", b));
        }
        if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(x => x.TipoConexion == tipo);
        if (activo.HasValue) q = q.Where(x => x.Activo == activo);
        q = (c.Orden?.ToLowerInvariant()) switch
        {
            "nombre" => c.Desc ? q.OrderByDescending(x => x.Nombre) : q.OrderBy(x => x.Nombre),
            "tipo" => c.Desc ? q.OrderByDescending(x => x.TipoConexion) : q.OrderBy(x => x.TipoConexion),
            "id" => c.Desc ? q.OrderByDescending(x => x.IdConexion) : q.OrderBy(x => x.IdConexion),
            _ => c.Desc ? q.OrderByDescending(x => x.ClaveConexion) : q.OrderBy(x => x.ClaveConexion),
        };
        return await q.Select(Proyeccion()).PaginarAsync(c, ct);
    }

    public async Task<ConexionDto> ObtenerAsync(long id, CancellationToken ct) =>
        await db.Conexiones.AsNoTracking().Where(x => x.IdConexion == id).Select(Proyeccion()).FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException(Tabla, id);

    private System.Linq.Expressions.Expression<Func<Conexion, ConexionDto>> Proyeccion() => x => new ConexionDto(
        x.IdConexion, x.ClaveConexion, x.Nombre, x.TipoConexion, x.Activo, x.Descripcion, x.FechaAlta, x.UsuarioAlta,
        x.FechaModificacion, x.UsuarioModificacion, x.Version, x.Propiedades.Count,
        db.Configuraciones.Count(c => c.IdConexionOrigen == x.IdConexion || c.IdConexionDestino == x.IdConexion)
        + db.Procedimientos.Count(p => p.IdConexion == x.IdConexion));

    public async Task<ConexionDto> CrearAsync(ConexionGuardar d, CancellationToken ct)
    {
        await validador.ValidateAndThrowAsync(d, ct);
        await ValidarClaveUnicaAsync(d.ClaveConexion, null, ct);
        var e = new Conexion { ClaveConexion = d.ClaveConexion.Trim(), Nombre = d.Nombre.Trim(), TipoConexion = d.TipoConexion.Trim(), Activo = d.Activo, Descripcion = d.Descripcion };
        foreach (var p in d.Propiedades ?? []) e.Propiedades.Add(new ConexionPropiedad { NombrePropiedad = p.NombrePropiedad.Trim(), ValorPropiedad = p.ValorPropiedad });
        db.Conexiones.Add(e);
        await db.GuardarAsync(ct); // una sola transacción: conexión + propiedades
        auditoria.Registrar("CREAR", Tabla, $"{e.ClaveConexion} (id {e.IdConexion}, {e.Propiedades.Count} propiedades)", datos: d);
        return await ObtenerAsync(e.IdConexion, ct);
    }

    public async Task<ConexionDto> ActualizarAsync(long id, ConexionGuardar d, CancellationToken ct)
    {
        await validador.ValidateAndThrowAsync(d, ct);
        var e = await db.Conexiones.FirstOrDefaultAsync(x => x.IdConexion == id, ct) ?? throw new NoEncontradoException(Tabla, id);
        await ValidarClaveUnicaAsync(d.ClaveConexion, id, ct);
        if (d.Version is { } v) db.EsperarVersion(e, v);
        var antes = new { e.ClaveConexion, e.Nombre, e.TipoConexion, e.Activo, e.Descripcion };
        e.ClaveConexion = d.ClaveConexion.Trim(); e.Nombre = d.Nombre.Trim(); e.TipoConexion = d.TipoConexion.Trim(); e.Activo = d.Activo; e.Descripcion = d.Descripcion;
        await db.GuardarAsync(ct);
        auditoria.Registrar("EDITAR", Tabla, $"{e.ClaveConexion} (id {id})", datos: new { antes, despues = d });
        return await ObtenerAsync(id, ct);
    }

    public async Task<ConexionDto> CambiarActivoAsync(long id, CambioActivo d, CancellationToken ct)
    {
        var e = await db.Conexiones.FirstOrDefaultAsync(x => x.IdConexion == id, ct) ?? throw new NoEncontradoException(Tabla, id);
        db.EsperarVersion(e, d.Version);
        e.Activo = d.Activo;
        await db.GuardarAsync(ct);
        var impacto = await ImpactoAsync(id, ct);
        auditoria.Registrar(d.Activo ? "ACTIVAR" : "DESACTIVAR", Tabla, $"{e.ClaveConexion} (id {id}); usada por {impacto.Usos.Count} configuración(es)/procedimiento(s)");
        return await ObtenerAsync(id, ct);
    }

    public async Task<ImpactoDto> ImpactoAsync(long id, CancellationToken ct)
    {
        if (!await db.Conexiones.AnyAsync(x => x.IdConexion == id, ct)) throw new NoEncontradoException(Tabla, id);
        var origen = db.Configuraciones.Where(c => c.IdConexionOrigen == id).Select(c => new UsoDto("ORIGEN", c.IdConfiguracion, c.ClaveEntidad, c.Activo, c.IdProceso, c.Proceso!.ClaveProceso));
        var destino = db.Configuraciones.Where(c => c.IdConexionDestino == id).Select(c => new UsoDto("DESTINO", c.IdConfiguracion, c.ClaveEntidad, c.Activo, c.IdProceso, c.Proceso!.ClaveProceso));
        var proc = db.Procedimientos.Where(p => p.IdConexion == id).Select(p => new UsoDto("PROCEDIMIENTO", p.IdConfiguracion, p.Configuracion!.ClaveEntidad, p.Configuracion.Activo, p.Configuracion.IdProceso, p.Configuracion.Proceso!.ClaveProceso));
        var usos = (await origen.ToListAsync(ct)).Concat(await destino.ToListAsync(ct)).Concat(await proc.ToListAsync(ct)).ToList();
        var props = await db.Propiedades.Where(p => p.IdConexion == id).Select(p => "Propiedad " + p.NombrePropiedad).ToListAsync(ct);
        var puede = usos.Count == 0;
        return new ImpactoDto(Tabla, id, usos, props, puede, puede ? null : "La conexión es usada por configuraciones o procedimientos (llaves foráneas). Desactívala en lugar de eliminarla.");
    }

    /// <summary>Eliminación controlada: solo sin usos; borra sus propiedades en la misma transacción si se confirma.</summary>
    public async Task EliminarAsync(long id, bool incluirPropiedades, CancellationToken ct)
    {
        var impacto = await ImpactoAsync(id, ct);
        if (!impacto.PuedeEliminar)
            throw new ConflictoException("TIENE_DEPENDENCIAS", impacto.MotivoNoEliminar!);
        var e = await db.Conexiones.Include(x => x.Propiedades).FirstAsync(x => x.IdConexion == id, ct);
        if (e.Propiedades.Count > 0 && !incluirPropiedades)
            throw new ReglaException("CONFIRMAR_PROPIEDADES", $"La conexión tiene {e.Propiedades.Count} propiedad(es). Confirma que también se eliminen.", impacto.Dependientes);
        db.Propiedades.RemoveRange(e.Propiedades);
        db.Conexiones.Remove(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("ELIMINAR", Tabla, $"{e.ClaveConexion} (id {id}) y {e.Propiedades.Count} propiedad(es)",
            datos: new { e.ClaveConexion, e.Nombre, e.TipoConexion, propiedades = e.Propiedades.Select(p => new { p.NombrePropiedad, p.ValorPropiedad }) });
    }

    private async Task ValidarClaveUnicaAsync(string clave, long? excepto, CancellationToken ct)
    {
        var c = clave.Trim();
        if (await db.Conexiones.AnyAsync(x => x.ClaveConexion == c && x.IdConexion != excepto, ct))
            throw new ConflictoException("UNIQUE_CLAVE_CONEXION", $"Ya existe una conexión con la clave {c}.", "claveConexion");
    }

    // ---------------- Propiedades ----------------

    public async Task<Pagina<PropiedadDto>> ListarPropiedadesAsync(ConsultaLista c, long? idConexion, CancellationToken ct)
    {
        var q = db.Propiedades.AsNoTracking().AsQueryable();
        if (idConexion.HasValue) q = q.Where(p => p.IdConexion == idConexion);
        if (!string.IsNullOrWhiteSpace(c.Buscar))
        {
            var b = $"%{c.Buscar.Trim()}%";
            q = q.Where(p => EF.Functions.ILike(p.NombrePropiedad, b) || EF.Functions.ILike(p.ValorPropiedad ?? "", b) || EF.Functions.ILike(p.Conexion!.ClaveConexion, b));
        }
        return await q.OrderBy(p => p.Conexion!.ClaveConexion).ThenBy(p => p.NombrePropiedad).ThenBy(p => p.IdPropiedad)
            .Select(p => new PropiedadDto(p.IdPropiedad, p.IdConexion, p.Conexion!.ClaveConexion, p.NombrePropiedad, p.ValorPropiedad, p.FechaModificacion, p.UsuarioModificacion, p.Version))
            .PaginarAsync(c, ct);
    }

    public async Task<PropiedadDto> CrearPropiedadAsync(long idConexion, PropiedadGuardar d, CancellationToken ct)
    {
        await validadorPropiedad.ValidateAndThrowAsync(d, ct);
        var cx = await db.Conexiones.FirstOrDefaultAsync(x => x.IdConexion == idConexion, ct) ?? throw new NoEncontradoException(Tabla, idConexion);
        var nombre = d.NombrePropiedad.Trim();
        // La BD permite duplicados; la app los evita al crear (PROP-004).
        if (await db.Propiedades.AnyAsync(p => p.IdConexion == idConexion && p.NombrePropiedad.ToLower() == nombre.ToLower(), ct))
            throw new ConflictoException("PROPIEDAD_DUPLICADA", $"{cx.ClaveConexion} ya tiene la propiedad {nombre}.", "nombrePropiedad");
        var e = new ConexionPropiedad { IdConexion = idConexion, NombrePropiedad = nombre, ValorPropiedad = d.ValorPropiedad };
        db.Propiedades.Add(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("CREAR", "etl_conexion_propiedad", $"{cx.ClaveConexion}.{nombre} (id {e.IdPropiedad})", datos: d);
        return new PropiedadDto(e.IdPropiedad, idConexion, cx.ClaveConexion, e.NombrePropiedad, e.ValorPropiedad, e.FechaModificacion, e.UsuarioModificacion, e.Version);
    }

    public async Task<PropiedadDto> ActualizarPropiedadAsync(long idPropiedad, PropiedadGuardar d, CancellationToken ct)
    {
        await validadorPropiedad.ValidateAndThrowAsync(d, ct);
        var e = await db.Propiedades.Include(p => p.Conexion).FirstOrDefaultAsync(p => p.IdPropiedad == idPropiedad, ct)
            ?? throw new NoEncontradoException("etl_conexion_propiedad", idPropiedad);
        if (d.Version is { } v) db.EsperarVersion(e, v);
        var antes = new { e.NombrePropiedad, e.ValorPropiedad };
        e.NombrePropiedad = d.NombrePropiedad.Trim(); e.ValorPropiedad = d.ValorPropiedad;
        await db.GuardarAsync(ct);
        await db.Propiedades.Entry(e).ReloadAsync(ct);
        auditoria.Registrar("EDITAR", "etl_conexion_propiedad", $"{e.Conexion!.ClaveConexion}.{e.NombrePropiedad} (id {idPropiedad})", datos: new { antes, despues = d });
        return new PropiedadDto(e.IdPropiedad, e.IdConexion, e.Conexion.ClaveConexion, e.NombrePropiedad, e.ValorPropiedad, e.FechaModificacion, e.UsuarioModificacion, e.Version);
    }

    public async Task EliminarPropiedadAsync(long idPropiedad, CancellationToken ct)
    {
        var e = await db.Propiedades.Include(p => p.Conexion).FirstOrDefaultAsync(p => p.IdPropiedad == idPropiedad, ct)
            ?? throw new NoEncontradoException("etl_conexion_propiedad", idPropiedad);
        db.Propiedades.Remove(e);
        await db.GuardarAsync(ct);
        auditoria.Registrar("ELIMINAR", "etl_conexion_propiedad", $"{e.Conexion!.ClaveConexion}.{e.NombrePropiedad} (id {idPropiedad})", datos: new { e.NombrePropiedad, e.ValorPropiedad });
    }
}
