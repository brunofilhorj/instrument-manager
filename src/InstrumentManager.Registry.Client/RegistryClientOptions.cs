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
}
