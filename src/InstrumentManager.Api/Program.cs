using InstrumentManager.Admin.Api.Endpoints;
using InstrumentManager.Api;
using InstrumentManager.ApiDocs;
using InstrumentManager.Auth;
using InstrumentManager.Hosting;
using InstrumentManager.Master.Provenance;
using InstrumentManager.Quality.Endpoints;
using InstrumentManager.Query.Api.Instruments;
using InstrumentManager.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddApiModules(builder.Configuration, builder.Environment);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "api");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapInstrumentManagerApiDocs();
app.MapInstrumentManagerHealth();

app.UseHttpsRedirection();
app.UseInstrumentManagerAuth();
app.MapInstrumentManagerAuth();
app.MapInstrumentEndpoints();
app.MapProvenanceEndpoints();
app.MapIssueEndpoints();
app.MapShadowReportEndpoints();
app.MapNotificationEndpoints();
app.MapRegistryEndpoints();
app.MapEventEndpoints();

app.Run();

/// <summary>
/// Interno de propósito: o projeto de testes já enxerga o <c>Program</c> público da Query API.
/// </summary>
internal partial class Program;
