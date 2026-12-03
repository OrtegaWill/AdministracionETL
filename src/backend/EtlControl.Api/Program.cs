using System.Text.Json.Serialization;
using EtlControl.Api.Endpoints;
using EtlControl.Api.Infra;
using EtlControl.Application;
using EtlControl.Application.Ajustes;
using EtlControl.Application.Comun;
using EtlControl.Infrastructure;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration).WriteTo.Console());

var raiz = builder.Environment.ContentRootPath;
var dirConfig = Path.GetFullPath(builder.Configuration["Rutas:Config"] ?? "config", raiz);
var dirLogs = Path.GetFullPath(builder.Configuration["Rutas:Logs"] ?? "logs", raiz);
var conexionInicial = builder.Configuration.GetSection("ConexionBd").Get<ConexionBd>()
    ?? new ConexionBd("localhost", 5432, "etl_control", "postgres", "postgres");

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OperadorHttp>();
builder.Services.AddScoped<IOperadorActual>(sp => sp.GetRequiredService<OperadorHttp>());
builder.Services.AddSingleton<IOperadorAccessor>(sp => new OperadorHttp(sp.GetRequiredService<IHttpContextAccessor>()));
builder.Services.AddInfraestructura(dirConfig, dirLogs, conexionInicial);
builder.Services.AddAplicacion();
builder.Services.AddSingleton(builder.Configuration.GetSection("Exploracion").Get<EtlControl.Application.Exploracion.OpcionesExploracion>()
    ?? new EtlControl.Application.Exploracion.OpcionesExploracion());

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.NumberHandling = JsonNumberHandling.AllowReadingFromString;
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ManejadorErrores>();
builder.Services.AddOpenApi();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origenes").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseCors();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

// La compilación de Angular se publica en wwwroot (mismo origen, sin CORS).
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapCatalogos();
app.MapOperacion();
app.MapInteligencia();
app.MapExploracion();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
