using InstrumentManager.Admin.Api;
using InstrumentManager.Admin.Api.Endpoints;
using InstrumentManager.Auth;
using InstrumentManager.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAdminApi(builder.Configuration, builder.Environment);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "admin-api");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi().AllowAnonymous();

app.UseHttpsRedirection();
app.UseInstrumentManagerAuth();
app.MapInstrumentManagerAuth();
app.MapRegistryEndpoints();
app.MapEventEndpoints();

app.Run();

/// <summary>
/// Interno de propósito: o .NET gera um <c>Program</c> público por host web, e o projeto de testes de
/// integração já enxerga o da Query API. Declarar aqui evita o tipo duplicado.
/// </summary>
internal partial class Program;
