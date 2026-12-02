using EtlControl.Application.Ajustes;
using EtlControl.Application.Diagnostico;
using EtlControl.Domain.Entidades;

namespace EtlControl.Integration.Tests;

// Pruebas unitarias del motor de reglas: instantánea en memoria, sin BD.
public class ReglasTests
{
    private static readonly MotorDiagnostico Motor = new(
        [new ReglaConexionActiva(), new ReglaTipoConocido(), new ReglaPropiedades()],
        [new ReglaProcesoActivo(), new ReglaDestinatarios(), new ReglaFormatoCorreo()],
        [new ReglaOrigenDefinido(), new ReglaCargaIncremental(), new ReglaPreTruncate(), new ReglaOrdenRepetido(),
         new ReglaBatchSize(), new ReglaDestinoCompartido(), new ReglaProcedimientos()]);

    private static Instantanea Base() => new()
    {
        Reglas = new ReglasTipoConexion(1,
            new() { ["POSTGRESQL"] = new("DOC", [new("host"), new("port", Formato: "entero"), new("database", ["db_name"])], ["user", "password"]) },
            ["password"]),
        Conexiones = [new() { IdConexion = 1, ClaveConexion = "CX", Nombre = "cx", TipoConexion = "POSTGRESQL", Activo = true }],
        Propiedades =
        [
            new() { IdPropiedad = 1, IdConexion = 1, NombrePropiedad = "host", ValorPropiedad = "h" },
            new() { IdPropiedad = 2, IdConexion = 1, NombrePropiedad = "port", ValorPropiedad = "5432" },
            new() { IdPropiedad = 3, IdConexion = 1, NombrePropiedad = "db_name", ValorPropiedad = "dwh" },
        ],
        Procesos = [new() { IdProceso = 1, ClaveProceso = "P", Nombre = "p", Activo = true }],
        Configuraciones =
        [
            new() { IdConfiguracion = 1, IdProceso = 1, ClaveEntidad = "A", OrdenEjecucion = 1, Activo = true, IdConexionOrigen = 1, IdConexionDestino = 1,
                    ObjetoOrigen = "t", ObjetoDestino = "d1", TipoCarga = "FULL", TipoTarea = "EXTRACCION" },
        ],
    };

    private static IEnumerable<string> NoCorrectos(IEnumerable<Domain.Diagnostico.Hallazgo> h) =>
        h.Where(x => x.Severidad is "ERROR" or "ADVERTENCIA").Select(x => $"{x.Regla}:{x.Severidad}");

    [Fact]
    public void Configuracion_completa_no_tiene_errores()
    {
        var i = Base();
        Assert.Empty(NoCorrectos(Motor.Configuracion(i, i.Configuracion(1)!)));
    }

    [Fact]
    public void Alias_documentado_se_acepta()
    {
        var i = Base();
        var h = Motor.Conexion(i, i.Conexion(1)!);
        Assert.Contains(h, x => x.Regla == "PROP-002" && x.Severidad == "CORRECTO" && x.Titulo.Contains("alias"));
    }

    [Fact]
    public void Delta_sin_expresion_y_orden_repetido_se_advierten()
    {
        var i = Base();
        i.Configuraciones[0].TipoCarga = "DELTA";
        i.Configuraciones.Add(new() { IdConfiguracion = 2, IdProceso = 1, ClaveEntidad = "B", OrdenEjecucion = 1, Activo = true, IdConexionOrigen = 1,
            IdConexionDestino = 1, ObjetoOrigen = "t2", ObjetoDestino = "d2", TipoCarga = "FULL", TipoTarea = "EXTRACCION" });
        var h = NoCorrectos(Motor.Configuracion(i, i.Configuracion(1)!)).ToList();
        Assert.Contains("CFG-010:ADVERTENCIA", h);
        Assert.Contains("CFG-013:ADVERTENCIA", h);
    }

    [Fact]
    public void Conexion_inactiva_y_propiedad_vacia_son_error()
    {
        var i = Base();
        i.Conexiones[0].Activo = false;
        i.Propiedades[0].ValorPropiedad = "";
        var h = NoCorrectos(Motor.Configuracion(i, i.Configuracion(1)!)).ToList();
        Assert.Contains("CNX-002:ERROR", h);
        Assert.Contains("PROP-003:ERROR", h);
    }

    [Fact]
    public void Ejecuta_procedure_sin_procedimientos_es_error()
    {
        var i = Base();
        i.Configuraciones[0].EjecutaProcedure = true;
        Assert.Contains("SP-001:ERROR", NoCorrectos(Motor.Configuracion(i, i.Configuracion(1)!)));
        i.Procedimientos.Add(new() { IdConfiguracionProcedure = 1, IdConfiguracion = 1, IdConexion = 1, OrdenEjecucion = 1, ObjetoEjecucion = "control.sp_x", Activo = true });
        Assert.DoesNotContain("SP-001:ERROR", NoCorrectos(Motor.Configuracion(i, i.Configuracion(1)!)));
    }

    [Fact]
    public void Proceso_con_correo_sin_destinatarios_se_advierte()
    {
        var i = Base();
        i.Procesos[0].EnviarCorreo = true;
        Assert.Contains("COR-001:ADVERTENCIA", NoCorrectos(Motor.Proceso(i, i.Proceso(1)!)));
        i.Correos.Add(new() { IdProcesoCorreo = 1, IdProceso = 1, Correo = "mal", Tipo = "TO", Activo = true });
        Assert.Contains("COR-003:ADVERTENCIA", NoCorrectos(Motor.Proceso(i, i.Proceso(1)!)));
    }

    [Fact]
    public void Conexion_inactiva_sola_es_advertencia()
    {
        var i = Base();
        i.Conexiones[0].Activo = false;
        Assert.Contains("CNX-002:ADVERTENCIA", NoCorrectos(Motor.Conexion(i, i.Conexion(1)!)));
    }
}
