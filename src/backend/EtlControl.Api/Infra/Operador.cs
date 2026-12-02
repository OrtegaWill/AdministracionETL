using EtlControl.Application.Comun;
using EtlControl.Infrastructure;

namespace EtlControl.Api.Infra;

/// <summary>D1: nombre que el operador escribe en la UI (encabezado X-Operador, URL-encoded) + IP de la petición.</summary>
public class OperadorHttp(IHttpContextAccessor http) : IOperadorActual, IOperadorAccessor
{
    public string Nombre
    {
        get
        {
            var h = http.HttpContext?.Request.Headers["X-Operador"].ToString();
            if (string.IsNullOrWhiteSpace(h)) return "anónimo";
            var n = Uri.UnescapeDataString(h).Trim();
            return n.Length > 100 ? n[..100] : n;
        }
    }

    public string Ip => http.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "-";

    public IOperadorActual? Actual => http.HttpContext is null ? null : this;
}
