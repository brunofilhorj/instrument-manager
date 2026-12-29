using Amazon;
using Amazon.S3;
using Microsoft.Extensions.Configuration;

namespace InstrumentManager.Landing.Storage;

/// <summary>
/// Cria o armazenamento bruto conforme <c>&lt;Host&gt;:RawStorage</c>: <c>Disk</c> (padrão), com
/// <c>StoragePath</c>, ou <c>S3</c>, com <c>S3:Bucket</c>. Landing, Normalizer e Master usam a mesma regra
/// e precisam apontar para o mesmo lugar.
/// </summary>
public static class RawStorageFactory
{
    public static IRawStorage Create(IConfiguration configuration, string host)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        return KindOf(configuration, host) == RawStorageKind.S3
            ? CreateS3(configuration, host)
            : new LocalDiskRawStorage(Required(configuration, $"{host}:StoragePath"));
    }

    private static RawStorageKind KindOf(IConfiguration configuration, string host)
    {
        var configured = configuration[$"{host}:RawStorage"];
        if (string.IsNullOrWhiteSpace(configured))
            return RawStorageKind.Disk;

        return Enum.TryParse<RawStorageKind>(configured, ignoreCase: true, out var kind) && Enum.IsDefined(kind)
            ? kind
            : throw new InvalidOperationException($"{host}:RawStorage '{configured}' inválido. Use Disk ou S3.");
    }

    /// <summary>
    /// Credencial nunca vem da configuração do host: é a cadeia padrão do SDK (no EKS, a role do pod).
    /// </summary>
    private static S3RawStorage CreateS3(IConfiguration configuration, string host)
    {
        var bucket = Required(configuration, $"{host}:S3:Bucket");
        var region = configuration[$"{host}:S3:Region"];
        var serviceUrl = configuration[$"{host}:S3:ServiceUrl"];

        var config = new AmazonS3Config();
        if (!string.IsNullOrWhiteSpace(serviceUrl))
        {
            // Endpoint próprio é o S3 local, que não resolve o bucket como subdomínio.
            config.ServiceURL = serviceUrl;
            config.ForcePathStyle = true;
            if (!string.IsNullOrWhiteSpace(region))
                config.AuthenticationRegion = region;
        }
        else if (!string.IsNullOrWhiteSpace(region))
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        return new S3RawStorage(new AmazonS3Client(config), bucket);
    }

    private static string Required(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"{key} ausente.")
            : value;
    }
}
