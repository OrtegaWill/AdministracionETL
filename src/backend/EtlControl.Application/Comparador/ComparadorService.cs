using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Application.Diagnostico;
using EtlControl.Application.Replicacion;
using EtlControl.Domain.Dependencias;
using EtlControl.Domain.Errores;
using EtlControl.Domain.Replicacion;

namespace EtlControl.Application.Comparador;

/// <summary>Una fila de la comparación. Estado: IGUAL, DIFERENTE, SOLO_A, SOLO_B.</summary>
public record FilaComparacion(string Seccion, string Campo, string? A, string? B, string Estado);

public record ResultadoComparacion(string Tabla, long IdA, long IdB, string ClaveA, string ClaveB, int Diferencias, IReadOnlyList<FilaComparacion> Filas);

/// <summary>
/// Comparador genérico (Mejoras.md). Usa la declaración de columnas del motor de replicación, así que
/// comparar una tabla nueva no requiere código. Las FK se muestran como la clave del registro al que apuntan,
/// y los hijos se emparejan por su llave natural (propiedad por nombre, correo por dirección y tipo,
/// configuración por clave de entidad, procedimiento por orden).
/// </summary>
public class ComparadorService(IControlDb db, IReglasStore reglas)
{
    public async Task<ResultadoComparacion> CompararAsync(string tabla, long idA, long idB, CancellationToken ct)
    {
        var i = await Instantanea.CargarAsync(db, reglas, ct);
        var filas = new List<FilaComparacion>();
        string claveA, claveB;
        switch (tabla)
        {
            case "configuracion":
            {
                var a = i.Configuracion(idA) ?? throw new NoEncontradoException(EsquemaControl.Configuracion, idA);
                var b = i.Configuracion(idB) ?? throw new NoEncontradoException(EsquemaControl.Configuracion, idB);
                (claveA, claveB) = (a.ClaveEntidad, b.ClaveEntidad);
                Campos(i, EsquemaControl.Configuracion, "Configuración", a, b, filas);
                Hijos(i, EsquemaControl.Propiedad, "Propiedades de origen", i.PropiedadesDe(a.IdConexionOrigen), i.PropiedadesDe(b.IdConexionOrigen), p => p.NombrePropiedad.ToLowerInvariant(), filas, soloValor: "valor_propiedad");
                Hijos(i, EsquemaControl.Propiedad, "Propiedades de destino", i.PropiedadesDe(a.IdConexionDestino), i.PropiedadesDe(b.IdConexionDestino), p => p.NombrePropiedad.ToLowerInvariant(), filas, soloValor: "valor_propiedad");
                Hijos(i, EsquemaControl.Procedimiento, "Procedimientos", i.ProcedimientosDe(a.IdConfiguracion), i.ProcedimientosDe(b.IdConfiguracion), p => $"Orden {p.OrdenEjecucion}", filas);
                break;
            }
            case "conexion":
            {
                var a = i.Conexion(idA) ?? throw new NoEncontradoException(EsquemaControl.Conexion, idA);
                var b = i.Conexion(idB) ?? throw new NoEncontradoException(EsquemaControl.Conexion, idB);
                (claveA, claveB) = (a.ClaveConexion, b.ClaveConexion);
                Campos(i, EsquemaControl.Conexion, "Conexión", a, b, filas);
                Hijos(i, EsquemaControl.Propiedad, "Propiedades", i.PropiedadesDe(a.IdConexion), i.PropiedadesDe(b.IdConexion), p => p.NombrePropiedad.ToLowerInvariant(), filas, soloValor: "valor_propiedad");
                break;
            }
            case "proceso":
            {
                var a = i.Proceso(idA) ?? throw new NoEncontradoException(EsquemaControl.Proceso, idA);
                var b = i.Proceso(idB) ?? throw new NoEncontradoException(EsquemaControl.Proceso, idB);
                (claveA, claveB) = (a.ClaveProceso, b.ClaveProceso);
                Campos(i, EsquemaControl.Proceso, "Proceso", a, b, filas);
                Hijos(i, EsquemaControl.Correo, "Destinatarios", i.CorreosDe(a.IdProceso), i.CorreosDe(b.IdProceso), c => $"{c.Tipo} {c.Correo.ToLowerInvariant()}", filas, soloValor: "activo");
                Hijos(i, EsquemaControl.Configuracion, "Configuraciones", i.ConfiguracionesDe(a.IdProceso), i.ConfiguracionesDe(b.IdProceso), c => c.ClaveEntidad, filas);
                break;
            }
            default:
                throw new ReglaException("TABLA_NO_COMPARABLE", "Se comparan configuracion, conexion o proceso.");
        }
        return new(tabla, idA, idB, claveA, claveB, filas.Count(f => f.Estado != "IGUAL"), filas);
    }

    private static IEnumerable<ColumnaReplicable> Comparables(string tabla) =>
        PoliticasReplicacion.Tablas[tabla].Where(c => c.Politica is not (Politica.NuevoId or Politica.Auditoria));

    private static string? Valor(Instantanea i, ColumnaReplicable c, object entidad)
    {
        var v = Columnas.Leer(entidad, c.Columna);
        if (c.Politica != Politica.Relacion || v is null) return Columnas.Texto(v);
        var id = Convert.ToInt64(v);
        return c.Referencia switch
        {
            EsquemaControl.Conexion => i.Conexion(id)?.ClaveConexion,
            EsquemaControl.Proceso => i.Proceso(id)?.ClaveProceso,
            EsquemaControl.Configuracion => i.Configuracion(id)?.ClaveEntidad,
            _ => null,
        } ?? $"#{id} (no existe)";
    }

    private static string Estado(string? a, string? b) => (a ?? "") == (b ?? "") ? "IGUAL" : "DIFERENTE";

    private static void Campos(Instantanea i, string tabla, string seccion, object a, object b, List<FilaComparacion> filas)
    {
        foreach (var c in Comparables(tabla))
        {
            var va = Valor(i, c, a);
            var vb = Valor(i, c, b);
            filas.Add(new(seccion, c.Etiqueta, va, vb, Estado(va, vb)));
        }
    }

    /// <summary>Empareja hijos por llave natural. Con <paramref name="soloValor"/> muestra una fila por hijo; si no, todas sus columnas.</summary>
    private static void Hijos<T>(Instantanea i, string tabla, string seccion, IEnumerable<T> a, IEnumerable<T> b, Func<T, string> llave,
        List<FilaComparacion> filas, string? soloValor = null) where T : class
    {
        var la = a.GroupBy(llave).ToDictionary(g => g.Key, g => g.First());
        var lb = b.GroupBy(llave).ToDictionary(g => g.Key, g => g.First());
        var llaves = la.Keys.Concat(lb.Keys).Distinct().ToList();
        if (llaves.Count == 0)
        {
            filas.Add(new(seccion, "(ninguno)", null, null, "IGUAL"));
            return;
        }
        var cols = Comparables(tabla).Where(c => c.Politica != Politica.Relacion || c.Referencia == EsquemaControl.Conexion).ToList();
        foreach (var k in llaves)
        {
            la.TryGetValue(k, out var ea);
            lb.TryGetValue(k, out var eb);
            if (soloValor is not null)
            {
                var c = cols.First(x => x.Columna == soloValor);
                var va = ea is null ? null : Valor(i, c, ea);
                var vb = eb is null ? null : Valor(i, c, eb);
                filas.Add(new(seccion, k, ea is null ? null : va ?? "", eb is null ? null : vb ?? "", ea is null ? "SOLO_B" : eb is null ? "SOLO_A" : Estado(va, vb)));
                continue;
            }
            if (ea is null || eb is null)
            {
                filas.Add(new(seccion, k, ea is null ? null : "existe", eb is null ? null : "existe", ea is null ? "SOLO_B" : "SOLO_A"));
                continue;
            }
            foreach (var c in cols)
            {
                var va = Valor(i, c, ea);
                var vb = Valor(i, c, eb);
                filas.Add(new(seccion, $"{k} · {c.Etiqueta}", va, vb, Estado(va, vb)));
            }
        }
    }
}
