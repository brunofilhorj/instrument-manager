using InstrumentManager.Normalizer;
using InstrumentManager.Telemetry;

if (args is ["retry", ..])
{
    Environment.ExitCode = await RetryCommand.ExecuteAsync(args[1..], CommandConfiguration(), CancellationToken.None);
    return;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddNormalizer(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "normalizer");

var host = builder.Build();
host.Run();

static IConfiguration CommandConfiguration() =>
    new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Development.json", optional: true)
        .AddEnvironmentVariables()
        .Build();
