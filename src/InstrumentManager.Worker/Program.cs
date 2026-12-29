using InstrumentManager.Hosting;
using InstrumentManager.Telemetry;
using InstrumentManager.Worker;

if (await WorkerCommands.TryExecuteAsync(args) is { } exitCode)
{
    Environment.ExitCode = exitCode;
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddWorkerModules(builder.Configuration, builder.Environment);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "worker");

var app = builder.Build();
app.MapInstrumentManagerHealth();
app.Run();

/// <summary>
/// Interno de propósito: o projeto de testes já enxerga o <c>Program</c> público da Query API.
/// </summary>
internal partial class Program;
