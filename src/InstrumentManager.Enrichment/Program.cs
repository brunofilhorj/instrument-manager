using InstrumentManager.Enrichment;
using InstrumentManager.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddEnrichment(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "enrichment");

var app = builder.Build();
app.MapHealthChecks("/health");
app.Run();

/// <summary>Internal on purpose: the test project already sees the public <c>Program</c> of the Query API.</summary>
internal partial class Program;
