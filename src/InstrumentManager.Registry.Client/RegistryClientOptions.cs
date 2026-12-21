using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Onde está o Registry, onde o host guarda a última versão carregada e o ritmo das retentativas.
/// </summary>
public sealed record RegistryClientOptions
{
    /// <summary>Endereço do Admin.Api. Com um prefixo de caminho, termine com barra (<c>http://host/admin/</c>).</summary>
    public required Uri BaseAddress { get; init; }

    /// <summary>Diretório local do host para a cópia da última versão de cada item.</summary>
    public required string LocalCopyDirectory { get; init; }

    /// <summary>Limite de cada chamada ao Registry: a subida não pode esperar indefinidamente pelo Admin.Api.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Intervalo entre tentativas de voltar ao Registry enquanto algum item estiver no fallback.</summary>
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Prefixo do grupo de consumo do <c>im.admin.v1</c>. Cada instância usa um grupo próprio
    /// (<c>&lt;prefixo&gt;.&lt;uuid&gt;</c>) para receber todas as mudanças, e não só as de uma partição.
    /// </summary>
    public string ConsumerGroupPrefix { get; init; } = "registry-client";

    /// <summary>Token endpoint do Cognito ou do emissor local. Sem ele, a chamada ao Admin.Api sai sem Bearer.</summary>
    public Uri? TokenEndpoint { get; init; }

    public string? ClientId { get; init; }

    public string? ClientSecret { get; init; }

    public bool HasClientCredentials =>
        TokenEndpoint is not null
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>
    /// Lê a seção do host (por exemplo, <c>Master:Registry</c>): <c>BaseAddress</c>, <c>LocalCopyDirectory</c> e,
    /// opcionais, <c>RequestTimeout</c>, <c>RetryInterval</c> (<c>hh:mm:ss</c>) e <c>ConsumerGroupPrefix</c>.
    /// Sem <c>BaseAddress</c>, o Registry está desligado no host e o resultado é <c>null</c>.
    /// </summary>
    public static RegistryClientOptions? From(IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        if (string.IsNullOrWhiteSpace(section["BaseAddress"]))
            return null;

        var options = new RegistryClientOptions { BaseAddress = BaseAddressOf(section), LocalCopyDirectory = LocalCopyDirectoryOf(section) };
        return options with
        {
            RequestTimeout = TimeSpanOf(section, nameof(RequestTimeout)) ?? options.RequestTimeout,
            RetryInterval = TimeSpanOf(section, nameof(RetryInterval)) ?? options.RetryInterval,
            ConsumerGroupPrefix = string.IsNullOrWhiteSpace(section[nameof(ConsumerGroupPrefix)])
                ? options.ConsumerGroupPrefix
                : section[nameof(ConsumerGroupPrefix)]!,
            TokenEndpoint = TokenEndpointOf(section),
            ClientId = BlankToNull(section[nameof(ClientId)]),
            ClientSecret = BlankToNull(section[nameof(ClientSecret)]),
        };
    }

    private static Uri BaseAddressOf(IConfigurationSection section) =>
        Uri.TryCreate(section["BaseAddress"], UriKind.Absolute, out var address)
            ? address
            : throw new InvalidOperationException($"{section.Path}:BaseAddress '{section["BaseAddress"]}' inválido. Use um endereço absoluto.");

    private static string LocalCopyDirectoryOf(IConfigurationSection section) =>
        string.IsNullOrWhiteSpace(section["LocalCopyDirectory"])
            ? throw new InvalidOperationException($"{section.Path}:LocalCopyDirectory ausente.")
            : section["LocalCopyDirectory"]!;

    private static Uri? TokenEndpointOf(IConfigurationSection section)
    {
        var configured = section[nameof(TokenEndpoint)];
        if (string.IsNullOrWhiteSpace(configured))
            return null;

        return Uri.TryCreate(configured, UriKind.Absolute, out var address)
            ? address
            : throw new InvalidOperationException($"{section.Path}:TokenEndpoint '{configured}' inválido. Use um endereço absoluto.");
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static TimeSpan? TimeSpanOf(IConfigurationSection section, string name)
    {
        var configured = section[name];
        if (string.IsNullOrWhiteSpace(configured))
            return null;

        return TimeSpan.TryParse(configured, CultureInfo.InvariantCulture, out var value) && value > TimeSpan.Zero
            ? value
            : throw new InvalidOperationException($"{section.Path}:{name} '{configured}' inválido. Use hh:mm:ss maior que zero.");
    }
}
