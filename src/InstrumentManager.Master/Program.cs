using InstrumentManager.Master;

if (args.Length > 0 && string.Equals(args[0], "reproject", StringComparison.Ordinal))
{
    var configuration = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Development.json", optional: true)
        .AddEnvironmentVariables()
        .Build();
    Environment.ExitCode = await ReprojectCommand.ExecuteAsync(args[1..], configuration, CancellationToken.None);
    return;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddMaster(builder.Configuration);

var host = builder.Build();
host.Run();
