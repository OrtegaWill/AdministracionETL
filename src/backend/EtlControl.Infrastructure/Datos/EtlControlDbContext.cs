using EtlControl.Application.Comun;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;

namespace EtlControl.Infrastructure.Datos;

/// <summary>
/// Mapeo del esquema control existente. Sin migraciones: la app no crea ni altera objetos (decisión de Will).
/// Las columnas de auditoría las llena PostgreSQL (DEFAULT / trigger) y EF solo las lee.
/// Los ids vienen de bigserial / identity y se leen con RETURNING (I-3: nunca por nombre de secuencia).
/// </summary>
public class EtlControlDbContext(DbContextOptions<EtlControlDbContext> options) : DbContext(options), IControlDb
{
    public DbSet<Conexion> Conexiones => Set<Conexion>();
    public DbSet<ConexionPropiedad> Propiedades => Set<ConexionPropiedad>();
    public DbSet<Proceso> Procesos => Set<Proceso>();
    public DbSet<ProcesoCorreo> Correos => Set<ProcesoCorreo>();
    public DbSet<Configuracion> Configuraciones => Set<Configuracion>();
    public DbSet<ConfiguracionProcedure> Procedimientos => Set<ConfiguracionProcedure>();
    public DbSet<Ejecucion> Ejecuciones => Set<Ejecucion>();
    public DbSet<EjecucionDetalle> Detalles => Set<EjecucionDetalle>();
    public DbSet<EtlError> Errores => Set<EtlError>();
    public DbSet<Checkpoint> Checkpoints => Set<Checkpoint>();
    public DbSet<Notificacion> Notificaciones => Set<Notificacion>();
    public DbSet<BloqueoLog> Bloqueos => Set<BloqueoLog>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.HasDefaultSchema("control");

        mb.Entity<Conexion>(b =>
        {
            b.ToTable("etl_conexion");
            b.HasKey(x => x.IdConexion);
            b.Property(x => x.IdConexion).HasColumnName("id_conexion").UseSerialColumn();
            b.Property(x => x.ClaveConexion).HasColumnName("clave_conexion").HasMaxLength(50);
            b.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(150);
            b.Property(x => x.TipoConexion).HasColumnName("tipo_conexion").HasMaxLength(30);
            b.Property(x => x.Activo).HasColumnName("activo");
            b.Property(x => x.Descripcion).HasColumnName("descripcion");
            Auditoria(b);
            Version(b);
            b.HasMany(x => x.Propiedades).WithOne(x => x.Conexion).HasForeignKey(x => x.IdConexion).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<ConexionPropiedad>(b =>
        {
            b.ToTable("etl_conexion_propiedad");
            b.HasKey(x => x.IdPropiedad);
            b.Property(x => x.IdPropiedad).HasColumnName("id_propiedad").UseSerialColumn();
            b.Property(x => x.IdConexion).HasColumnName("id_conexion");
            b.Property(x => x.NombrePropiedad).HasColumnName("nombre_propiedad").HasMaxLength(100);
            b.Property(x => x.ValorPropiedad).HasColumnName("valor_propiedad");
            Auditoria(b);
            Version(b);
        });

        mb.Entity<Proceso>(b =>
        {
            b.ToTable("etl_proceso");
            b.HasKey(x => x.IdProceso);
            b.Property(x => x.IdProceso).HasColumnName("id_proceso").UseSerialColumn();
            b.Property(x => x.ClaveProceso).HasColumnName("clave_proceso").HasMaxLength(50);
            b.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200);
            b.Property(x => x.Descripcion).HasColumnName("descripcion");
            b.Property(x => x.Activo).HasColumnName("activo");
            b.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion").HasColumnType("timestamp");
            b.Property(x => x.FechaActualizacion).HasColumnName("fecha_actualizacion").HasColumnType("timestamp");
            b.Property(x => x.EnviarCorreo).HasColumnName("enviar_correo");
            b.Property(x => x.EnviarCorreoDiario).HasColumnName("enviar_correo_diario");
            Auditoria(b);
            Version(b);
            b.HasMany(x => x.Correos).WithOne(x => x.Proceso).HasForeignKey(x => x.IdProceso).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Configuraciones).WithOne(x => x.Proceso).HasForeignKey(x => x.IdProceso).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<ProcesoCorreo>(b =>
        {
            b.ToTable("etl_proceso_correo");
            b.HasKey(x => x.IdProcesoCorreo);
            b.Property(x => x.IdProcesoCorreo).HasColumnName("id_proceso_correo").UseSerialColumn();
            b.Property(x => x.IdProceso).HasColumnName("id_proceso");
            b.Property(x => x.Correo).HasColumnName("correo").HasMaxLength(250);
            b.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(10);
            b.Property(x => x.Activo).HasColumnName("activo");
            b.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion").HasColumnType("timestamp");
            Version(b);
        });

        mb.Entity<Configuracion>(b =>
        {
            b.ToTable("etl_configuracion");
            b.HasKey(x => x.IdConfiguracion);
            b.Property(x => x.IdConfiguracion).HasColumnName("id_configuracion").UseSerialColumn();
            b.Property(x => x.IdProceso).HasColumnName("id_proceso");
            b.Property(x => x.ClaveEntidad).HasColumnName("clave_entidad").HasMaxLength(100);
            b.Property(x => x.Descripcion).HasColumnName("descripcion");
            b.Property(x => x.Activo).HasColumnName("activo");
            b.Property(x => x.OrdenEjecucion).HasColumnName("orden_ejecucion");
            b.Property(x => x.IdConexionOrigen).HasColumnName("id_conexion_origen");
            b.Property(x => x.EsquemaOrigen).HasColumnName("esquema_origen").HasMaxLength(200);
            b.Property(x => x.ObjetoOrigen).HasColumnName("objeto_origen").HasMaxLength(300);
            b.Property(x => x.QueryOrigen).HasColumnName("query_origen");
            b.Property(x => x.IdConexionDestino).HasColumnName("id_conexion_destino");
            b.Property(x => x.EsquemaDestino).HasColumnName("esquema_destino").HasMaxLength(200);
            b.Property(x => x.ObjetoDestino).HasColumnName("objeto_destino").HasMaxLength(300);
            b.Property(x => x.TipoCarga).HasColumnName("tipo_carga").HasMaxLength(20);
            b.Property(x => x.PreTruncate).HasColumnName("pre_truncate");
            b.Property(x => x.BatchSize).HasColumnName("batch_size");
            b.Property(x => x.Observaciones).HasColumnName("observaciones");
            b.Property(x => x.ExpresionDelta).HasColumnName("expresion_delta");
            b.Property(x => x.NumColumnasResta).HasColumnName("num_columnas_resta");
            b.Property(x => x.EjecutaProcedure).HasColumnName("ejecuta_procedure");
            b.Property(x => x.TipoTarea).HasColumnName("tipo_tarea").HasMaxLength(30);
            b.Property(x => x.AutoCrearDestino).HasColumnName("auto_crear_destino");
            Auditoria(b);
            Version(b);
            b.HasOne(x => x.ConexionOrigen).WithMany().HasForeignKey(x => x.IdConexionOrigen).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.ConexionDestino).WithMany().HasForeignKey(x => x.IdConexionDestino).OnDelete(DeleteBehavior.Restrict);
            // ON DELETE CASCADE real en la BD (I-9); la app lo confirma antes de borrar.
            b.HasMany(x => x.Procedimientos).WithOne(x => x.Configuracion).HasForeignKey(x => x.IdConfiguracion).OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<ConfiguracionProcedure>(b =>
        {
            b.ToTable("etl_configuracion_procedure");
            b.HasKey(x => x.IdConfiguracionProcedure);
            b.Property(x => x.IdConfiguracionProcedure).HasColumnName("id_configuracion_procedure").UseSerialColumn();
            b.Property(x => x.IdConfiguracion).HasColumnName("id_configuracion");
            b.Property(x => x.OrdenEjecucion).HasColumnName("orden_ejecucion");
            b.Property(x => x.IdConexion).HasColumnName("id_conexion");
            b.Property(x => x.ObjetoEjecucion).HasColumnName("objeto_ejecucion").HasMaxLength(200);
            b.Property(x => x.ParametrosEjecucion).HasColumnName("parametros_ejecucion").HasColumnType("jsonb");
            b.Property(x => x.Activo).HasColumnName("activo");
            b.Property(x => x.Observaciones).HasColumnName("observaciones").HasMaxLength(500);
            Version(b);
            b.HasOne(x => x.Conexion).WithMany().HasForeignKey(x => x.IdConexion).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- Operativas (solo lectura salvo checkpoint D5). Relaciones lógicas sin FK: no se declaran navegaciones.
        mb.Entity<Ejecucion>(b =>
        {
            b.ToTable("etl_ejecucion");
            b.HasKey(x => x.IdEjecucion);
            b.Property(x => x.IdEjecucion).HasColumnName("id_ejecucion");
            b.Property(x => x.IdCorrida).HasColumnName("id_corrida");
            b.Property(x => x.IdProceso).HasColumnName("id_proceso");
            b.Property(x => x.FechaInicio).HasColumnName("fecha_inicio").HasColumnType("timestamp");
            b.Property(x => x.FechaFin).HasColumnName("fecha_fin").HasColumnType("timestamp");
            b.Property(x => x.Estado).HasColumnName("estado");
            b.Property(x => x.UsuarioEjecucion).HasColumnName("usuario_ejecucion");
            b.Property(x => x.HostEjecucion).HasColumnName("host_ejecucion");
            b.Property(x => x.Observaciones).HasColumnName("observaciones");
        });

        mb.Entity<EjecucionDetalle>(b =>
        {
            b.ToTable("etl_ejecucion_detalle");
            b.HasKey(x => x.IdEjecucionDetalle);
            b.Property(x => x.IdEjecucionDetalle).HasColumnName("id_ejecucion_detalle");
            b.Property(x => x.IdEjecucion).HasColumnName("id_ejecucion");
            b.Property(x => x.IdConfiguracion).HasColumnName("id_configuracion");
            b.Property(x => x.FechaInicio).HasColumnName("fecha_inicio").HasColumnType("timestamp");
            b.Property(x => x.FechaFin).HasColumnName("fecha_fin").HasColumnType("timestamp");
            b.Property(x => x.Estado).HasColumnName("estado");
            b.Property(x => x.RegistrosLeidos).HasColumnName("registros_leidos");
            b.Property(x => x.RegistrosInsertados).HasColumnName("registros_insertados");
            b.Property(x => x.RegistrosActualizados).HasColumnName("registros_actualizados");
            b.Property(x => x.RegistrosOmitidos).HasColumnName("registros_omitidos");
            b.Property(x => x.RegistrosError).HasColumnName("registros_error");
            b.Property(x => x.CodigoError).HasColumnName("codigo_error");
            b.Property(x => x.Mensaje).HasColumnName("mensaje");
            b.Property(x => x.RegistrosSinCambios).HasColumnName("registros_sin_cambios");
            b.Property(x => x.FilasAfectadas).HasColumnName("filas_afectadas");
            b.Property(x => x.DuracionMin).HasColumnName("duracion_min");
            b.Property(x => x.TipoDetalle).HasColumnName("tipo_detalle");
        });

        mb.Entity<EtlError>(b =>
        {
            b.ToTable("etl_error");
            b.HasKey(x => x.IdError);
            b.Property(x => x.IdError).HasColumnName("id_error");
            b.Property(x => x.IdEjecucionDetalle).HasColumnName("id_ejecucion_detalle");
            b.Property(x => x.FechaError).HasColumnName("fecha_error").HasColumnType("timestamp");
            b.Property(x => x.OrigenError).HasColumnName("origen_error");
            b.Property(x => x.CodigoError).HasColumnName("codigo_error");
            b.Property(x => x.MensajeError).HasColumnName("mensaje_error");
            b.Property(x => x.DetalleError).HasColumnName("detalle_error");
        });

        mb.Entity<Checkpoint>(b =>
        {
            b.ToTable("etl_checkpoint");
            b.HasKey(x => x.IdCheckpoint);
            b.Property(x => x.IdCheckpoint).HasColumnName("id_checkpoint");
            b.Property(x => x.IdConfiguracion).HasColumnName("id_configuracion");
            b.Property(x => x.IdEjecucion).HasColumnName("id_ejecucion");
            b.Property(x => x.ValorDelta).HasColumnName("valor_delta").HasMaxLength(1000);
            b.Property(x => x.FechaActualizacion).HasColumnName("fecha_actualizacion").HasColumnType("timestamp");
            Version(b);
        });

        mb.Entity<Notificacion>(b =>
        {
            b.ToTable("etl_notificacion");
            b.HasKey(x => x.IdNotificacion);
            b.Property(x => x.IdNotificacion).HasColumnName("id_notificacion");
            b.Property(x => x.IdEjecucion).HasColumnName("id_ejecucion");
            b.Property(x => x.TipoNotificacion).HasColumnName("tipo_notificacion");
            b.Property(x => x.Estado).HasColumnName("estado");
            b.Property(x => x.Destinatarios).HasColumnName("destinatarios");
            b.Property(x => x.Asunto).HasColumnName("asunto");
            b.Property(x => x.FechaCreacion).HasColumnName("fecha_creacion").HasColumnType("timestamp");
            b.Property(x => x.FechaEnvio).HasColumnName("fecha_envio").HasColumnType("timestamp");
            b.Property(x => x.MensajeError).HasColumnName("mensaje_error");
        });

        mb.Entity<BloqueoLog>(b =>
        {
            b.ToTable("etl_bloqueo_log");
            b.HasKey(x => x.IdBloqueo);
            b.Property(x => x.IdBloqueo).HasColumnName("id_bloqueo");
            b.Property(x => x.IdCorrida).HasColumnName("id_corrida");
            b.Property(x => x.TablaDestino).HasColumnName("tabla_destino");
            b.Property(x => x.Operacion).HasColumnName("operacion");
            b.Property(x => x.FechaDeteccion).HasColumnName("fecha_deteccion");
            b.Property(x => x.PidBloqueado).HasColumnName("pid_bloqueado");
            b.Property(x => x.PidBloqueador).HasColumnName("pid_bloqueador");
            b.Property(x => x.UsuarioBloqueador).HasColumnName("usuario_bloqueador");
            b.Property(x => x.AplicacionBloqueadora).HasColumnName("aplicacion_bloqueadora");
            b.Property(x => x.IpBloqueador).HasColumnName("ip_bloqueador").HasColumnType("inet");
            b.Property(x => x.EstadoBloqueador).HasColumnName("estado_bloqueador");
            b.Property(x => x.InicioTransaccion).HasColumnName("inicio_transaccion");
            b.Property(x => x.TiempoTransaccion).HasColumnName("tiempo_transaccion");
            b.Property(x => x.ConsultaBloqueada).HasColumnName("consulta_bloqueada");
            b.Property(x => x.ConsultaBloqueadora).HasColumnName("consulta_bloqueadora");
            b.Property(x => x.WaitEventType).HasColumnName("wait_event_type");
            b.Property(x => x.WaitEvent).HasColumnName("wait_event");
        });
    }

    private static void Auditoria<T>(EntityTypeBuilder<T> b) where T : class
    {
        // Alta: DEFAULT de la BD (EF omite la columna en el INSERT y la lee con RETURNING).
        b.Property<DateTimeOffset?>("FechaAlta").HasColumnName("fecha_alta").ValueGeneratedOnAdd();
        b.Property<string?>("UsuarioAlta").HasColumnName("usuario_alta").ValueGeneratedOnAdd();
        // Modificación: trigger trg_auditoria_modificacion. EF nunca la escribe.
        b.Property<DateTimeOffset?>("FechaModificacion").HasColumnName("fecha_modificacion").ValueGeneratedOnAddOrUpdate();
        b.Property<string?>("UsuarioModificacion").HasColumnName("usuario_modificacion").ValueGeneratedOnAddOrUpdate();
    }

    /// <summary>Concurrencia optimista con la columna de sistema xmin (no se crea nada en la BD).</summary>
    private static void Version<T>(EntityTypeBuilder<T> b) where T : class =>
        b.Property<uint>("Version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

    public void EsperarVersion<T>(T entidad, uint version) where T : class =>
        Entry(entidad).Property<uint>("Version").OriginalValue = version;

    public void Agregar(object entidad) => Add(entidad);

    public async Task<int> GuardarAsync(CancellationToken ct = default)
    {
        try
        {
            return await SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictoException("CONCURRENCIA", "Otro administrador modificó o eliminó este registro. Recarga para ver la versión actual.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg)
        {
            throw TraducirError(pg);
        }
    }

    public static Exception TraducirError(PostgresException pg) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation => pg.ConstraintName switch
        {
            "etl_conexion_clave_conexion_key" => new ConflictoException("UNIQUE_CLAVE_CONEXION", "Ya existe una conexión con esa clave.", "claveConexion"),
            "etl_proceso_clave_proceso_key" => new ConflictoException("UNIQUE_CLAVE_PROCESO", "Ya existe un proceso con esa clave.", "claveProceso"),
            "uq_configuracion_entidad" => new ConflictoException("UNIQUE_CONFIGURACION_ENTIDAD", "El proceso ya tiene una configuración con esa clave de entidad.", "claveEntidad"),
            "ux_etl_config_procedure_orden" => new ConflictoException("UNIQUE_ORDEN_PROCEDIMIENTO", "Ya hay un procedimiento con ese orden en la configuración.", "ordenEjecucion"),
            "ux_etl_proceso_correo" => new ConflictoException("UNIQUE_CORREO_PROCESO", "Ese correo ya está registrado con ese tipo en el proceso.", "correo"),
            _ => new ConflictoException("UNIQUE", $"Valor duplicado ({pg.ConstraintName})."),
        },
        PostgresErrorCodes.ForeignKeyViolation => new ConflictoException("FK", $"El registro tiene dependientes o referencia algo que no existe ({pg.ConstraintName})."),
        PostgresErrorCodes.CheckViolation => new ReglaException("CHECK", $"Un valor no cumple la restricción {pg.ConstraintName}."),
        PostgresErrorCodes.NotNullViolation => new ReglaException("NOT_NULL", $"La columna {pg.ColumnName} es obligatoria."),
        PostgresErrorCodes.StringDataRightTruncation => new ReglaException("LONGITUD", "Un valor excede la longitud permitida por la columna."),
        _ => pg,
    };
}
