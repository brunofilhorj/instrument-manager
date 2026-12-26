using InstrumentManager.Auth;
using InstrumentManager.Master;
using InstrumentManager.Master.Provenance;
using InstrumentManager.Telemetry;

if (args is ["reproject", ..])
{
    Environment.ExitCode = await ReprojectCommand.ExecuteAsync(args[1..], CommandConfiguration(), CancellationToken.None);
    return;
}

if (args is ["dlq", ..])
{
    Environment.ExitCode = await DeadLetterCommand.ExecuteAsync(args[1..], CommandConfiguration(), CancellationToken.None);
    return;
}

if (args is ["publish-state", ..])
{
    Environment.ExitCode = await PublishStateCommand.ExecuteAsync(args[1..], CommandConfiguration(), CancellationToken.None);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMaster(builder.Configuration);
builder.Services.AddMasterApi(builder.Configuration, builder.Environment);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "master");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi().AllowAnonymous();

app.UseHttpsRedirection();
app.UseInstrumentManagerAuth();
app.MapInstrumentManagerAuth();
app.MapProvenanceEndpoints();

app.Run();

static IConfiguration CommandConfiguration() =>
    new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Development.json", optional: true)
        .AddEnvironmentVariables()
        .Build();

/// <summary>
/// Interno de propósito: o projeto de testes já enxerga o <c>Program</c> público da Query API.
/// </summary>
internal partial class Program;
