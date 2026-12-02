using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Application.Diagnostico;
using EtlControl.Domain.Dependencias;
using EtlControl.Domain.Diagnostico;
using EtlControl.Domain.Errores;

namespace EtlControl.Application.Dependencias;

/// <summary>Nodo del diagrama. Tipo: conexion, proceso, configuracion, procedimiento, correos o faltante (dependencia que no existe).</summary>
public record NodoGrafo(string Id, string Tipo, string Tabla, long? IdRegistro, string Titulo, string Subtitulo, bool Activo,
    string Severidad, int Hallazgos, string? Ruta);

/// <summary>Arista: la relación del esquema (R1–R9, L1–L6) que une dos nodos.</summary>
public record AristaGrafo(string De, string A, string Relacion, string Etiqueta);

public record GrafoDependencias(string Tipo, long Id, IReadOnlyList<NodoGrafo> Nodos, IReadOnlyList<AristaGrafo> Aristas);

public record EsquemaDependencias(IReadOnlyList<Relacion> Relaciones, IReadOnlyList<string> OrdenInsercion,
    IReadOnlyList<string> TablasConfiguracion, IReadOnlyList<string> TablasOperativas);

/// <summary>
/// Grafo de dependencias de un proceso o de una conexión, con la severidad del diagnóstico en cada nodo
/// (Mejoras.md: motor visual de dependencias). Las aristas llevan el id de la relación del esquema.
/// </summary>
public class GrafoService(IControlDb db, IReglasStore reglas, MotorDiagnostico motor)
{
    public static EsquemaDependencias Esquema() =>
        new(EsquemaControl.Relaciones, EsquemaControl.OrdenInsercion(), EsquemaControl.TablasConfiguracion, EsquemaControl.TablasOperativas);

    public async Task<GrafoDependencias> GrafoAsync(string tipo, long id, CancellationToken ct)
    {
        var i = await Instantanea.CargarAsync(db, reglas, ct);
        var g = new Constructor(i, motor);
        switch (tipo)
        {
            case "proceso":
            {
                var p = i.Proceso(id) ?? throw new NoEncontradoException(EsquemaControl.Proceso, id);
                g.ProcesoCompleto(p);
                break;
            }
            case "conexion":
            {
                var cx = i.Conexion(id) ?? throw new NoEncontradoException(EsquemaControl.Conexion, id);
                var ncx = g.Conexion(cx.IdConexion);
                foreach (var c in i.Configuraciones.Where(c => c.IdConexionOrigen == id || c.IdConexionDestino == id))
                {
                    var nc = g.Configuracion(c);
                    if (c.IdConexionOrigen == id) g.Arista(ncx, nc, "R4", "origen");
                    if (c.IdConexionDestino == id) g.Arista(nc, ncx, "R5", "destino");
                    g.Arista(g.Proceso(c.IdProceso), nc, "R3", "configuración");
                }
                foreach (var sp in i.Procedimientos.Where(s => s.IdConexion == id))
                {
                    var cfg = i.Configuracion(sp.IdConfiguracion);
                    if (cfg is null) continue;
                    var nc = g.Configuracion(cfg);
                    var ns = g.Procedimiento(sp);
                    g.Arista(nc, ns, "R6", "procedimiento");
                    g.Arista(ns, ncx, "R7", "se ejecuta en");
                    g.Arista(g.Proceso(cfg.IdProceso), nc, "R3", "configuración");
                }
                break;
            }
            default:
                throw new ReglaException("TIPO_GRAFO", "El grafo se pide por proceso o por conexion.");
        }
        return new(tipo, id, g.Nodos.Values.ToList(), g.Aristas);
    }

    private sealed class Constructor(Instantanea i, MotorDiagnostico motor)
    {
        public readonly Dictionary<string, NodoGrafo> Nodos = [];
        public readonly List<AristaGrafo> Aristas = [];

        private static (string, int) Diag(IReadOnlyList<Hallazgo> h) =>
            (Severidad.Peor(h), h.Count(x => x.Severidad is Severidad.Error or Severidad.Advertencia or Severidad.Pendiente));

        public void Arista(string de, string a, string rel, string etiqueta)
        {
            if (!Aristas.Any(x => x.De == de && x.A == a && x.Relacion == rel)) Aristas.Add(new(de, a, rel, etiqueta));
        }

        public string Conexion(long id)
        {
            var key = $"cx{id}";
            if (Nodos.ContainsKey(key)) return key;
            var cx = i.Conexion(id);
            if (cx is null)
            {
                Nodos[key] = new(key, "conexion", EsquemaControl.Conexion, id, $"#{id}", "Conexión inexistente", false, Severidad.Error, 1, null);
                return key;
            }
            var (sev, n) = Diag(motor.Conexion(i, cx));
            Nodos[key] = new(key, "conexion", EsquemaControl.Conexion, id, cx.ClaveConexion,
                $"{cx.TipoConexion} · {i.PropiedadesDe(id).Count()} propiedad(es)", cx.Activo, sev, n, $"/catalogos/conexiones/{id}");
            return key;
        }

        public string Proceso(long id)
        {
            var key = $"pr{id}";
            if (Nodos.ContainsKey(key)) return key;
            var p = i.Proceso(id);
            if (p is null)
            {
                Nodos[key] = new(key, "proceso", EsquemaControl.Proceso, id, $"#{id}", "Proceso inexistente", false, Severidad.Error, 1, null);
                return key;
            }
            var (sev, n) = Diag(motor.Proceso(i, p));
            Nodos[key] = new(key, "proceso", EsquemaControl.Proceso, id, p.ClaveProceso,
                $"Proceso · {(p.Activo ? "activo" : "inactivo")}", p.Activo, sev, n, $"/catalogos/procesos/{id}");
            return key;
        }

        public string Configuracion(Domain.Entidades.Configuracion c)
        {
            var key = $"cf{c.IdConfiguracion}";
            if (Nodos.ContainsKey(key)) return key;
            var (sev, n) = Diag(motor.Configuracion(i, c));
            Nodos[key] = new(key, "configuracion", EsquemaControl.Configuracion, c.IdConfiguracion, $"{c.OrdenEjecucion}. {c.ClaveEntidad}",
                $"{c.TipoCarga} · {c.ObjetoDestino}", c.Activo, sev, n, $"/configuracion/configuraciones/{c.IdConfiguracion}");
            return key;
        }

        public string Procedimiento(Domain.Entidades.ConfiguracionProcedure s)
        {
            var key = $"sp{s.IdConfiguracionProcedure}";
            if (Nodos.ContainsKey(key)) return key;
            var cx = i.Conexion(s.IdConexion);
            var sev = cx?.Activo == true ? Severidad.Correcto : s.Activo ? Severidad.Error : Severidad.NoAplica;
            Nodos[key] = new(key, "procedimiento", EsquemaControl.Procedimiento, s.IdConfiguracionProcedure, s.ObjetoEjecucion,
                $"Orden {s.OrdenEjecucion} · {(s.Activo ? "activo" : "inactivo")}", s.Activo, sev, sev == Severidad.Error ? 1 : 0,
                $"/configuracion/configuraciones/{s.IdConfiguracion}");
            return key;
        }

        public void ProcesoCompleto(Domain.Entidades.Proceso p)
        {
            var np = Proceso(p.IdProceso);
            var correos = i.CorreosDe(p.IdProceso).ToList();
            if (correos.Count > 0 || p.EnviarCorreo || p.EnviarCorreoDiario)
            {
                var activos = correos.Count(c => c.Activo);
                var sev = !p.EnviarCorreo && !p.EnviarCorreoDiario ? Severidad.NoAplica : activos > 0 ? Severidad.Correcto : Severidad.Advertencia;
                Nodos["co"] = new("co", "correos", EsquemaControl.Correo, null, "Destinatarios",
                    $"{activos} activo(s) de {correos.Count}", activos > 0, sev, sev == Severidad.Advertencia ? 1 : 0, $"/catalogos/procesos/{p.IdProceso}");
                Arista(np, "co", "R2", "notifica a");
            }
            foreach (var c in i.ConfiguracionesDe(p.IdProceso))
            {
                var nc = Configuracion(c);
                Arista(np, nc, "R3", "configuración");
                Arista(Conexion(c.IdConexionOrigen), nc, "R4", "origen");
                Arista(nc, Conexion(c.IdConexionDestino), "R5", "destino");
                foreach (var s in i.ProcedimientosDe(c.IdConfiguracion))
                {
                    var ns = Procedimiento(s);
                    Arista(nc, ns, "R6", "procedimiento");
                    Arista(ns, Conexion(s.IdConexion), "R7", "se ejecuta en");
                }
                // Dependencia funcional faltante (SP-001): se dibuja para que se vea qué falta.
                if (c.EjecutaProcedure && !i.ProcedimientosDe(c.IdConfiguracion).Any(s => s.Activo))
                {
                    var nf = $"fa{c.IdConfiguracion}";
                    Nodos[nf] = new(nf, "faltante", EsquemaControl.Procedimiento, null, "Procedimiento faltante", "ejecuta_procedure = true",
                        false, Severidad.Error, 1, $"/configuracion/configuraciones/{c.IdConfiguracion}");
                    Arista(nc, nf, "R6", "falta");
                }
            }
        }
    }
}
