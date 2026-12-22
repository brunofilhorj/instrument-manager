using InstrumentManager.Master;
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

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddMaster(builder.Configuration);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "master");

var host = builder.Build();
host.Run();

static IConfiguration CommandConfiguration() =>
    new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Development.json", optional: true)
        .AddEnvironmentVariables()
        .Build();
