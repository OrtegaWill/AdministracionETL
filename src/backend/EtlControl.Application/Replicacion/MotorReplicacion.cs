using System.Text.RegularExpressions;
using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Application.Diagnostico;
using EtlControl.Domain.Dependencias;
using EtlControl.Domain.Diagnostico;
using EtlControl.Domain.Entidades;
using EtlControl.Domain.Errores;
using EtlControl.Domain.Replicacion;
using static EtlControl.Domain.Diagnostico.Severidad;

namespace EtlControl.Application.Replicacion;

/// <summary>
/// Motor genérico de replicación (documentacion/05): genera un plan de cambios a partir de un registro plantilla,
/// lo valida campo a campo y con el motor de diagnóstico, y lo ejecuta en una sola transacción.
/// Nunca envía una PK en un INSERT ni modifica el original.
/// </summary>
public class MotorReplicacion(IControlDb db, IReglasStore reglas, MotorDiagnostico motor, IAuditoria auditoria)
{
    private const string Sufijo = "_COPIA";
    private static readonly Regex Email = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled);
    private static readonly string[] SinEdicion = [nameof(Politica.NuevoId), nameof(Politica.Auditoria), nameof(Politica.Vaciar)];

    public static readonly IReadOnlyDictionary<string, string[]> Alcances = new Dictionary<string, string[]>
    {
        ["conexion"] = ["solo", "completo"],
        ["proceso"] = ["solo", "correos", "configs", "completo"],
        ["configuracion"] = ["solo", "completo"],
    };

    // ======================= Generar =======================

    public async Task<PlanReplicacion> GenerarPlanAsync(SolicitudPlan s, CancellationToken ct)
    {
        if (!Alcances.TryGetValue(s.Tabla, out var alcances)) throw new ReglaException("TABLA_NO_REPLICABLE", $"No se replica '{s.Tabla}'. Usa conexion, proceso o configuracion.");
        if (!alcances.Contains(s.Alcance)) throw new ReglaException("ALCANCE_INVALIDO", $"Alcances para {s.Tabla}: {string.Join(", ", alcances)}.");
        var i = await Instantanea.CargarAsync(db, reglas, ct);
        var plan = new PlanReplicacion { Tabla = s.Tabla, IdOrigen = s.Id, Alcance = s.Alcance, IdProcesoDestino = s.IdProcesoDestino, CrearInactivo = s.CrearInactivo };
        var ops = plan.Operaciones;
        var inactivo = s.CrearInactivo ? new Dictionary<string, string?> { ["activo"] = "false" } : [];

        switch (s.Tabla)
        {
            case "conexion":
            {
                var cx = i.Conexion(s.Id) ?? throw new NoEncontradoException(EsquemaControl.Conexion, s.Id);
                ops.Add(Op(EsquemaControl.Conexion, cx, "$cx1", null, inactivo));
                if (s.Alcance == "completo")
                {
                    var n = 0;
                    foreach (var p in i.PropiedadesDe(cx.IdConexion).OrderBy(p => p.IdPropiedad))
                    {
                        var op = Op(EsquemaControl.Propiedad, p, $"$pp{++n}", "$cx1", new() { ["id_conexion"] = "$cx1" });
                        op.Sensible = i.EsSensible(p.NombrePropiedad);
                        op.Incluir = !op.Sensible; // D3: el usuario decide explícitamente
                        ops.Add(op);
                    }
                }
                break;
            }
            case "proceso":
            {
                var p = i.Proceso(s.Id) ?? throw new NoEncontradoException(EsquemaControl.Proceso, s.Id);
                ops.Add(Op(EsquemaControl.Proceso, p, "$pr1", null, inactivo));
                if (s.Alcance is "correos" or "completo")
                {
                    var n = 0;
                    foreach (var c in i.CorreosDe(p.IdProceso).OrderBy(c => c.IdProcesoCorreo))
                        ops.Add(Op(EsquemaControl.Correo, c, $"$co{++n}", "$pr1", new() { ["id_proceso"] = "$pr1" }, incluir: c.Activo));
                }
                if (s.Alcance is "configs" or "completo")
                {
                    int n = 0, k = 0;
                    foreach (var c in i.ConfiguracionesDe(p.IdProceso))
                    {
                        var r = $"$cf{++n}";
                        // En un proceso nuevo la clave de entidad puede repetirse: la UNIQUE es (id_proceso, clave_entidad).
                        var cfgOp = Op(EsquemaControl.Configuracion, c, r, "$pr1",
                            new(inactivo) { ["id_proceso"] = "$pr1", ["clave_entidad"] = c.ClaveEntidad, ["orden_ejecucion"] = c.OrdenEjecucion.ToString() });
                        ops.Add(cfgOp);
                        Reutilizar(plan, i, c.IdConexionOrigen, $"origen de {c.ClaveEntidad}");
                        Reutilizar(plan, i, c.IdConexionDestino, $"destino de {c.ClaveEntidad}");
                        if (s.Alcance == "completo")
                            foreach (var sp in i.ProcedimientosDe(c.IdConfiguracion))
                            {
                                ops.Add(Op(EsquemaControl.Procedimiento, sp, $"$sp{++k}", r, new() { ["id_configuracion"] = r }));
                                Reutilizar(plan, i, sp.IdConexion, $"procedimiento de {c.ClaveEntidad}");
                            }
                    }
                }
                break;
            }
            case "configuracion":
            {
                var c = i.Configuracion(s.Id) ?? throw new NoEncontradoException(EsquemaControl.Configuracion, s.Id);
                var destino = s.IdProcesoDestino ?? c.IdProceso;
                var pd = i.Proceso(destino) ?? throw new NoEncontradoException(EsquemaControl.Proceso, destino);
                var mismo = destino == c.IdProceso;
                var orden = i.ConfiguracionesDe(destino).Select(x => x.OrdenEjecucion).DefaultIfEmpty(0).Max() + 1;
                ops.Add(Op(EsquemaControl.Configuracion, c, "$cf1", null, new(inactivo)
                {
                    ["id_proceso"] = destino.ToString(),
                    ["clave_entidad"] = mismo ? ConSufijo(c.ClaveEntidad, 100) : c.ClaveEntidad,
                    ["orden_ejecucion"] = orden.ToString(),
                }));
                plan.Reutilizados.Add(new(EsquemaControl.Proceso, pd.IdProceso, pd.ClaveProceso, mismo ? "mismo proceso" : "proceso destino"));
                Reutilizar(plan, i, c.IdConexionOrigen, "conexión de origen");
                Reutilizar(plan, i, c.IdConexionDestino, "conexión de destino");
                if (s.Alcance == "completo")
                {
                    var n = 0;
                    foreach (var sp in i.ProcedimientosDe(c.IdConfiguracion))
                    {
                        ops.Add(Op(EsquemaControl.Procedimiento, sp, $"$sp{++n}", "$cf1", new() { ["id_configuracion"] = "$cf1" }));
                        Reutilizar(plan, i, sp.IdConexion, "conexión del procedimiento");
                    }
                }
                break;
            }
        }
        Validar(plan, i);
        return plan;
    }

    private static void Reutilizar(PlanReplicacion plan, Instantanea i, long idConexion, string motivo)
    {
        if (plan.Reutilizados.Any(r => r.Tabla == EsquemaControl.Conexion && r.Id == idConexion)) return;
        var cx = i.Conexion(idConexion);
        if (cx is not null) plan.Reutilizados.Add(new(EsquemaControl.Conexion, cx.IdConexion, cx.ClaveConexion, motivo));
    }

    private static string ConSufijo(string v, int? max)
    {
        var r = v + Sufijo;
        return max is { } m && r.Length > m ? v[..Math.Max(0, m - Sufijo.Length)] + Sufijo : r;
    }

    private static readonly Dictionary<Politica, string> AccionDe = new()
    {
        [Politica.NuevoId] = "generar", [Politica.Conservar] = "copiar", [Politica.DebeCambiar] = "cambiar", [Politica.Sugerir] = "cambiar",
        [Politica.Relacion] = "reasignar", [Politica.Auditoria] = "automático", [Politica.Vaciar] = "vaciar", [Politica.Sensible] = "decidir",
        [Politica.Revisar] = "revisar",
    };

    /// <summary>Crea una operación con los campos según la política de cada columna.</summary>
    private static OperacionPlan Op(string tabla, object original, string referencia, string? padre, Dictionary<string, string?> fijos, bool incluir = true)
    {
        var op = new OperacionPlan { Ref = referencia, Tabla = tabla, PadreRef = padre, Incluir = incluir, OrigenId = (long)Columnas.Leer(original, PoliticasReplicacion.Tablas[tabla][0].Columna)! };
        foreach (var col in PoliticasReplicacion.Tablas[tabla])
        {
            var orig = Columnas.Texto(Columnas.Leer(original, col.Columna));
            string? propuesto = col.Politica switch
            {
                Politica.NuevoId or Politica.Auditoria or Politica.Vaciar => null,
                Politica.DebeCambiar => orig is null ? null : ConSufijo(orig, col.Longitud),
                Politica.Sugerir when col.Columna == "nombre" => orig is null ? null : Recortar(orig + " (copia)", col.Longitud),
                _ => orig,
            };
            if (col.Politica == Politica.Auditoria)
                orig = $"{Columnas.Texto(Columnas.Leer(original, "usuario_alta"))} · {orig}";
            if (fijos.TryGetValue(col.Columna, out var f)) propuesto = f;
            op.Campos.Add(new CampoPlan
            {
                Columna = col.Columna, Etiqueta = col.Etiqueta, Politica = col.Politica.ToString(), Accion = AccionDe[col.Politica], Tipo = col.Tipo.ToString(),
                Editable = !SinEdicion.Contains(col.Politica.ToString()), Obligatoria = col.Obligatoria, Referencia = col.Referencia, Valores = col.Valores,
                Original = orig, Propuesto = propuesto,
            });
        }
        // En una configuración que va a otro proceso la clave no tiene que cambiar.
        if (tabla == EsquemaControl.Configuracion && padre is not null)
        {
            var clave = op.Campos.First(c => c.Columna == "clave_entidad");
            clave.Politica = nameof(Politica.Conservar);
            clave.Accion = "copiar";
        }
        return op;
    }

    /// <summary>
    /// Operación para un registro nuevo sin plantilla (la usa el asistente): todas las columnas de la tabla,
    /// sin valor original, con los valores dados. Los booleanos obligatorios no dados quedan en false (activo en true).
    /// </summary>
    public static OperacionPlan OperacionNueva(string tabla, string referencia, string? padre, IReadOnlyDictionary<string, string?> valores)
    {
        var op = new OperacionPlan { Ref = referencia, Tabla = tabla, PadreRef = padre, Incluir = true };
        foreach (var col in PoliticasReplicacion.Tablas[tabla])
        {
            var sinValor = SinEdicion.Contains(col.Politica.ToString());
            string? propuesto = sinValor ? null
                : valores.TryGetValue(col.Columna, out var v) ? v
                : col.Tipo == TipoDato.Booleano && col.Obligatoria ? (col.Columna == "activo" ? "true" : "false")
                : null;
            op.Campos.Add(new CampoPlan
            {
                Columna = col.Columna, Etiqueta = col.Etiqueta, Politica = col.Politica == Politica.Relacion ? nameof(Politica.Relacion) : sinValor ? col.Politica.ToString() : nameof(Politica.Conservar),
                Accion = col.Politica == Politica.Relacion ? "reasignar" : sinValor ? AccionDe[col.Politica] : "capturar", Tipo = col.Tipo.ToString(),
                Editable = !sinValor, Obligatoria = col.Obligatoria, Referencia = col.Referencia, Valores = col.Valores, Propuesto = propuesto,
            });
        }
        return op;
    }

    private static string Recortar(string v, int? max) => max is { } m && v.Length > m ? v[..m] : v;

    // ======================= Validar =======================

    public async Task<PlanReplicacion> ValidarAsync(PlanReplicacion plan, CancellationToken ct)
    {
        var i = await Instantanea.CargarAsync(db, reglas, ct);
        Validar(plan, i);
        return plan;
    }

    /// <summary>Operaciones que se ejecutarán: marcadas y con su padre también incluido.</summary>
    private static List<OperacionPlan> Efectivas(PlanReplicacion plan)
    {
        if (plan.Operaciones.Count > 0) plan.Operaciones[0].Incluir = true;
        var incluidas = new Dictionary<string, OperacionPlan>();
        foreach (var op in plan.Operaciones)
            if (op.Incluir && (op.PadreRef is null || incluidas.ContainsKey(op.PadreRef))) incluidas[op.Ref] = op;
        return [.. incluidas.Values];
    }

    private void Validar(PlanReplicacion plan, Instantanea i)
    {
        if (plan.Operaciones.Count == 0) throw new ReglaException("PLAN_VACIO", "El plan no tiene operaciones.");
        var efectivas = Efectivas(plan);
        var porRef = efectivas.ToDictionary(o => o.Ref);

        foreach (var op in plan.Operaciones)
        {
            var politicas = PoliticasReplicacion.Tablas.TryGetValue(op.Tabla, out var p) ? p : throw new ReglaException("TABLA_NO_REPLICABLE", $"Tabla {op.Tabla} no replicable.");
            // Las políticas las decide el servidor: del cliente solo se toma el valor propuesto.
            foreach (var campo in op.Campos)
            {
                var col = politicas.FirstOrDefault(c => c.Columna == campo.Columna) ?? throw new ReglaException("COLUMNA_DESCONOCIDA", $"{op.Tabla}.{campo.Columna} no existe.");
                if (SinEdicion.Contains(col.Politica.ToString())) campo.Propuesto = null;
                campo.Validacion = porRef.ContainsKey(op.Ref) ? ValidarCampo(col, campo, porRef, i) : null;
            }
            op.Descripcion = Describir(op);
        }
        foreach (var op in efectivas) ValidarUnicos(op, efectivas, i);

        plan.Errores = efectivas.SelectMany(o => o.Campos).Count(c => c.Validacion?.Severidad == Error);
        plan.Hallazgos = Diagnosticar(plan, efectivas, i);
        plan.Funcional = plan.Errores == 0 && !plan.Hallazgos.Any(h => h.Severidad == Error);
    }

    private static ValidacionCampo V(string sev, string msg) => new() { Severidad = sev, Mensaje = msg };

    private static ValidacionCampo ValidarCampo(ColumnaReplicable col, CampoPlan c, Dictionary<string, OperacionPlan> refs, Instantanea i)
    {
        var v = c.Propuesto?.Trim();
        if (col.Politica == Politica.Relacion)
        {
            c.OriginalTexto = TextoId(col.Referencia!, c.Original, i);
            if (string.IsNullOrEmpty(v)) return V(Error, "Obligatorio");
            if (v.StartsWith('$'))
            {
                if (!refs.TryGetValue(v, out var destino) || destino.Tabla != col.Referencia) return V(Error, "Apunta a un registro que no se incluye en el plan");
                c.PropuestoTexto = $"{Describir(destino)} (nuevo)";
                return V(Correcto, "Se asigna al registro nuevo");
            }
            c.PropuestoTexto = TextoId(col.Referencia!, v, i);
            if (c.PropuestoTexto is null) return V(Error, $"No existe el registro {v}");
            return V(Correcto, v == c.Original ? "Se reutiliza el mismo" : "Reasignado");
        }
        if (SinEdicion.Contains(col.Politica.ToString())) return V(Correcto, col.Politica == Politica.NuevoId ? "Lo genera la BD" : "");
        if (col.Obligatoria && string.IsNullOrEmpty(v)) return V(Error, "Obligatorio");
        var (_, error) = Columnas.Convertir(col, c.Propuesto);
        if (error is not null) return V(Error, error);
        if (col.Longitud is { } max && (c.Propuesto?.Length ?? 0) > max) return V(Error, $"Máximo {max} caracteres");
        if (col.Valores is { } vals && !string.IsNullOrEmpty(v) && !vals.Contains(v)) return V(Error, $"Valores permitidos: {string.Join(", ", vals)}");
        if (col.Politica == Politica.Revisar && !string.IsNullOrEmpty(v) && v == c.Original?.Trim())
            return V(Advertencia, "Igual al original; revisa que apunte al objeto correcto");
        return V(Correcto, "");
    }

    private static string? TextoId(string tabla, string? id, Instantanea i)
    {
        if (!long.TryParse(id, out var n)) return null;
        return tabla switch
        {
            EsquemaControl.Conexion => i.Conexion(n)?.ClaveConexion,
            EsquemaControl.Proceso => i.Proceso(n)?.ClaveProceso,
            EsquemaControl.Configuracion => i.Configuracion(n)?.ClaveEntidad,
            _ => null,
        };
    }

    private static string? Valor(OperacionPlan op, string columna) => op.Campos.FirstOrDefault(c => c.Columna == columna)?.Propuesto?.Trim();

    private static string Describir(OperacionPlan op) => op.Tabla switch
    {
        EsquemaControl.Conexion => Valor(op, "clave_conexion") ?? "",
        EsquemaControl.Propiedad => Valor(op, "nombre_propiedad") ?? "",
        EsquemaControl.Proceso => Valor(op, "clave_proceso") ?? "",
        EsquemaControl.Correo => $"{Valor(op, "tipo")} {Valor(op, "correo")}",
        EsquemaControl.Configuracion => Valor(op, "clave_entidad") ?? "",
        EsquemaControl.Procedimiento => $"#{Valor(op, "orden_ejecucion")} {Valor(op, "objeto_ejecucion")}",
        _ => op.Ref,
    };

    private static void Marcar(OperacionPlan op, string columna, string sev, string msg)
    {
        var c = op.Campos.FirstOrDefault(x => x.Columna == columna);
        if (c is null || c.Validacion?.Severidad == Error) return;
        c.Validacion = V(sev, msg);
    }

    /// <summary>UNIQUE del DDL (validación previa; la captura de 23505 al guardar cubre las carreras).</summary>
    private static void ValidarUnicos(OperacionPlan op, List<OperacionPlan> todas, Instantanea i)
    {
        var mismas = todas.Where(o => o.Tabla == op.Tabla && o != op).ToList();
        switch (op.Tabla)
        {
            case EsquemaControl.Conexion:
            {
                var clave = Valor(op, "clave_conexion");
                if (string.IsNullOrEmpty(clave)) return;
                if (i.Conexiones.Any(x => x.ClaveConexion == clave))
                    Marcar(op, "clave_conexion", Error, clave == op.Campos.First(c => c.Columna == "clave_conexion").Original ? "Igual al original: violaría UNIQUE" : "Ya existe una conexión con esa clave");
                else if (mismas.Any(o => Valor(o, "clave_conexion") == clave)) Marcar(op, "clave_conexion", Error, "Repetida en el plan");
                else Marcar(op, "clave_conexion", Correcto, "Disponible");
                break;
            }
            case EsquemaControl.Proceso:
            {
                var clave = Valor(op, "clave_proceso");
                if (string.IsNullOrEmpty(clave)) return;
                if (i.Procesos.Any(x => x.ClaveProceso == clave))
                    Marcar(op, "clave_proceso", Error, clave == op.Campos.First(c => c.Columna == "clave_proceso").Original ? "Igual al original: violaría UNIQUE" : "Ya existe un proceso con esa clave");
                else if (mismas.Any(o => Valor(o, "clave_proceso") == clave)) Marcar(op, "clave_proceso", Error, "Repetida en el plan");
                else Marcar(op, "clave_proceso", Correcto, "Disponible");
                break;
            }
            case EsquemaControl.Configuracion:
            {
                var clave = Valor(op, "clave_entidad");
                var proc = Valor(op, "id_proceso");
                if (string.IsNullOrEmpty(clave) || string.IsNullOrEmpty(proc)) return;
                if (long.TryParse(proc, out var idp) && i.ConfiguracionesDe(idp).Any(x => x.ClaveEntidad == clave))
                    Marcar(op, "clave_entidad", Error, "El proceso ya tiene esa clave de entidad (uq_configuracion_entidad)");
                else if (mismas.Any(o => Valor(o, "id_proceso") == proc && Valor(o, "clave_entidad") == clave)) Marcar(op, "clave_entidad", Error, "Repetida en el plan");
                else Marcar(op, "clave_entidad", Correcto, "Disponible en el proceso");
                break;
            }
            case EsquemaControl.Correo:
            {
                var correo = Valor(op, "correo");
                if (string.IsNullOrEmpty(correo)) return;
                if (!Email.IsMatch(correo)) { Marcar(op, "correo", Error, "Formato de correo inválido (COR-003)"); return; }
                var proc = Valor(op, "id_proceso");
                var tipo = Valor(op, "tipo");
                if (mismas.Any(o => Valor(o, "id_proceso") == proc && Valor(o, "tipo") == tipo && string.Equals(Valor(o, "correo"), correo, StringComparison.OrdinalIgnoreCase)))
                    Marcar(op, "correo", Error, "Repetido en el plan (ux_etl_proceso_correo)");
                else if (long.TryParse(proc, out var idp) && i.CorreosDe(idp).Any(x => x.Tipo == tipo && string.Equals(x.Correo, correo, StringComparison.OrdinalIgnoreCase)))
                    Marcar(op, "correo", Error, "Ya registrado en el proceso (ux_etl_proceso_correo)");
                break;
            }
            case EsquemaControl.Procedimiento:
            {
                var cfg = Valor(op, "id_configuracion");
                var orden = Valor(op, "orden_ejecucion");
                if (mismas.Any(o => Valor(o, "id_configuracion") == cfg && Valor(o, "orden_ejecucion") == orden))
                    Marcar(op, "orden_ejecucion", Error, "Orden repetido en la configuración (ux_etl_config_procedure_orden)");
                else if (long.TryParse(cfg, out var idc) && int.TryParse(orden, out var o) && i.ProcedimientosDe(idc).Any(x => x.OrdenEjecucion == o))
                    Marcar(op, "orden_ejecucion", Error, "La configuración ya tiene ese orden");
                break;
            }
            case EsquemaControl.Propiedad:
            {
                var nombre = Valor(op, "nombre_propiedad");
                if (mismas.Any(o => Valor(o, "id_conexion") == Valor(op, "id_conexion") && string.Equals(Valor(o, "nombre_propiedad"), nombre, StringComparison.OrdinalIgnoreCase)))
                    Marcar(op, "nombre_propiedad", Advertencia, "Propiedad repetida (PROP-004)");
                break;
            }
        }
    }

    // ======================= Diagnóstico del plan =======================

    /// <summary>Materializa el plan en una copia de la instantánea (ids negativos) y corre el motor de diagnóstico.</summary>
    private List<Hallazgo> Diagnosticar(PlanReplicacion plan, List<OperacionPlan> efectivas, Instantanea i)
    {
        var copia = new Instantanea
        {
            Conexiones = [.. i.Conexiones], Propiedades = [.. i.Propiedades], Procesos = [.. i.Procesos], Correos = [.. i.Correos],
            Configuraciones = [.. i.Configuraciones], Procedimientos = [.. i.Procedimientos], Reglas = i.Reglas,
        };
        var ids = new Dictionary<string, long>();
        var entidades = new Dictionary<string, object>();
        long siguiente = -1;
        foreach (var tabla in EsquemaControl.OrdenInsercion())
            foreach (var op in efectivas.Where(o => o.Tabla == tabla))
            {
                var e = Materializar(op, ids, tolerante: true);
                var id = siguiente--;
                Columnas.Escribir(e, PoliticasReplicacion.Tablas[tabla][0].Columna, id);
                ids[op.Ref] = id;
                entidades[op.Ref] = e;
                switch (e)
                {
                    case Conexion x: copia.Conexiones.Add(x); break;
                    case ConexionPropiedad x: copia.Propiedades.Add(x); break;
                    case Proceso x: copia.Procesos.Add(x); break;
                    case ProcesoCorreo x: copia.Correos.Add(x); break;
                    case Configuracion x: copia.Configuraciones.Add(x); break;
                    case ConfiguracionProcedure x: copia.Procedimientos.Add(x); break;
                }
            }

        var principal = entidades[plan.Operaciones[0].Ref];
        var h = new List<Hallazgo>();
        switch (principal)
        {
            case Conexion cx:
                h.AddRange(motor.Conexion(copia, cx));
                var omitidas = plan.Operaciones.Where(o => o.Sensible && !o.Incluir).Select(o => o.Descripcion).ToList();
                if (plan.Alcance != "solo" && omitidas.Count > 0)
                    h.Add(new("D3", Pendiente, $"{string.Join(", ", omitidas)} no se copiará", EsquemaControl.Propiedad,
                        "Las propiedades sensibles requieren decisión explícita. Márcala o captura el valor después."));
                break;
            case Proceso p:
                h.AddRange(motor.Proceso(copia, p));
                foreach (var c in copia.ConfiguracionesDe(p.IdProceso))
                    h.AddRange(motor.Configuracion(copia, c).Where(x => x.Tabla is not (EsquemaControl.Proceso or EsquemaControl.Correo))
                        .Select(x => x with { Titulo = $"{c.ClaveEntidad}: {x.Titulo}", Accion = null }));
                break;
            case Configuracion c:
                h.AddRange(motor.Configuracion(copia, c));
                break;
        }
        // Las acciones de un registro aún no guardado no tienen a dónde llevar.
        return h.Select(x => x.Accion?.Ruta.Contains("/-") == true ? x with { Accion = null } : x)
            .DistinctBy(x => (x.Regla, x.Titulo)).ToList();
    }

    /// <summary>Crea la entidad con los valores propuestos. Las relaciones $ref se resuelven con los ids ya generados.</summary>
    private static object Materializar(OperacionPlan op, Dictionary<string, long> ids, bool tolerante)
    {
        var e = Activator.CreateInstance(Columnas.Entidades[op.Tabla])!;
        foreach (var col in PoliticasReplicacion.Tablas[op.Tabla])
        {
            if (SinEdicion.Contains(col.Politica.ToString())) continue;
            var texto = op.Campos.FirstOrDefault(c => c.Columna == col.Columna)?.Propuesto?.Trim();
            object? valor;
            if (col.Politica == Politica.Relacion && texto?.StartsWith('$') == true)
            {
                if (!ids.TryGetValue(texto, out var id)) { if (tolerante) continue; throw new ReglaException("PLAN_INVALIDO", $"Referencia {texto} sin resolver."); }
                valor = id;
            }
            else
            {
                var (v, error) = Columnas.Convertir(col, texto);
                if (error is not null) { if (tolerante) continue; throw new ReglaException("PLAN_INVALIDO", $"{op.Tabla}.{col.Columna}: {error}"); }
                valor = v;
            }
            if (valor is null && col.Tipo == TipoDato.Booleano) continue;
            Columnas.Escribir(e, col.Columna, valor);
        }
        if (e is Proceso pr) pr.FechaCreacion = DateTime.Now;
        if (e is ProcesoCorreo pc) pc.FechaCreacion = DateTime.Now;
        return e;
    }

    // ======================= Ejecutar =======================

    public async Task<ResultadoReplicacion> EjecutarAsync(PlanReplicacion plan, CancellationToken ct)
    {
        var i = await Instantanea.CargarAsync(db, reglas, ct);
        Validar(plan, i);
        var efectivas = Efectivas(plan);
        if (plan.Errores > 0)
            throw new ReglaException("PLAN_INVALIDO", $"El plan tiene {plan.Errores} campo(s) con error.",
                efectivas.SelectMany(o => o.Campos.Where(c => c.Validacion?.Severidad == Error).Select(c => $"{o.Descripcion} · {c.Etiqueta}: {c.Validacion!.Mensaje}")).ToList());

        var principal = plan.Operaciones[0];
        var creados = new List<RegistroCreado>();
        var ids = new Dictionary<string, long>();
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            foreach (var tabla in EsquemaControl.OrdenInsercion())
                foreach (var op in efectivas.Where(o => o.Tabla == tabla))
                {
                    var e = Materializar(op, ids, tolerante: false);
                    db.Agregar(e);
                    await db.GuardarAsync(ct); // RETURNING del id generado por la BD
                    var id = (long)Columnas.Leer(e, PoliticasReplicacion.Tablas[tabla][0].Columna)!;
                    ids[op.Ref] = id;
                    creados.Add(new(op.Ref, tabla, id, op.Descripcion));
                }
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is ConflictoException or ReglaException or DbExcepcion)
        {
            auditoria.Registrar("REPLICAR", principal.Tabla, $"{plan.Tabla} {plan.IdOrigen} → {principal.Descripcion} ({plan.Alcance}); rollback", $"ERROR {ex.Message}",
                new { plan.Tabla, plan.IdOrigen, plan.Alcance, operaciones = efectivas.Select(o => new { o.Ref, o.Tabla, o.Descripcion }) });
            throw;
        }

        auditoria.Registrar("REPLICAR", principal.Tabla, $"{plan.Tabla} {plan.IdOrigen} → {principal.Descripcion} ({plan.Alcance}, {creados.Count} registro(s))",
            datos: new
            {
                plan.Tabla, plan.IdOrigen, plan.Alcance, creados, reutilizados = plan.Reutilizados,
                valores = efectivas.Select(o => new { o.Ref, o.Tabla, campos = o.Campos.Where(c => c.Editable).ToDictionary(c => c.Columna, c => c.Propuesto) }),
            });

        // Re-diagnóstico sobre lo guardado.
        var despues = await Instantanea.CargarAsync(db, reglas, ct);
        var idPrincipal = ids[principal.Ref];
        IReadOnlyList<Hallazgo> h; string ruta;
        switch (principal.Tabla)
        {
            case EsquemaControl.Conexion: h = motor.Conexion(despues, despues.Conexion(idPrincipal)!); ruta = $"/catalogos/conexiones/{idPrincipal}"; break;
            case EsquemaControl.Proceso: h = motor.Proceso(despues, despues.Proceso(idPrincipal)!); ruta = $"/catalogos/procesos/{idPrincipal}"; break;
            default: h = motor.Configuracion(despues, despues.Configuracion(idPrincipal)!); ruta = $"/configuracion/configuraciones/{idPrincipal}"; break;
        }
        return new ResultadoReplicacion(creados, plan.Reutilizados, h, !h.Any(x => x.Severidad == Error), ruta);
    }
}

/// <summary>Marca para errores de BD no traducidos (se re-lanzan tras registrar en la bitácora).</summary>
public class DbExcepcion(string mensaje, Exception interna) : Exception(mensaje, interna);
