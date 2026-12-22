using InstrumentManager.Auth;
using InstrumentManager.Quality;
using InstrumentManager.Quality.Endpoints;
using InstrumentManager.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddQuality(builder.Configuration, builder.Environment);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "quality");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi().AllowAnonymous();

app.UseHttpsRedirection();
app.UseInstrumentManagerAuth();
app.MapInstrumentManagerAuth();
app.MapIssueEndpoints();
app.MapShadowReportEndpoints();
app.MapNotificationEndpoints();

app.Run();

/// <summary>
/// Interno de propósito: o projeto de testes já enxerga o <c>Program</c> público da Query API.
/// </summary>
internal partial class Program;
