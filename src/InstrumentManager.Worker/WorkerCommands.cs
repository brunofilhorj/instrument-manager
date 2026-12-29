using InstrumentManager.Hosting;
using InstrumentManager.Master;
using InstrumentManager.Normalizer;

namespace InstrumentManager.Worker;

/// <summary>Os comandos de operação dos módulos, com a mesma configuração do processo.</summary>
internal static class WorkerCommands
{
    /// <summary>O código de saída, ou <c>null</c> se os argumentos não são de um comando.</summary>
    public static async Task<int?> TryExecuteAsync(string[] args) => args switch
    {
        ["retry", ..] => await RetryCommand.ExecuteAsync(args[1..], Configuration(), CancellationToken.None),
        ["reproject", ..] => await ReprojectCommand.ExecuteAsync(args[1..], Configuration(), CancellationToken.None),
        ["dlq", ..] => await DeadLetterCommand.ExecuteAsync(args[1..], Configuration(), CancellationToken.None),
        ["publish-state", ..] => await PublishStateCommand.ExecuteAsync(args[1..], Configuration(), CancellationToken.None),
        _ => null,
    };

    private static ConfigurationManager Configuration()
    {
        var configuration = new ConfigurationManager();
        configuration
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables();
        configuration.AddSharedSettings(WorkerModules.Names);
        return configuration;
    }
}
