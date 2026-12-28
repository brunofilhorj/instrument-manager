using Amazon.S3;
using Amazon.S3.Model;
using Testcontainers.LocalStack;

namespace InstrumentManager.Integration.Tests.Storage;

/// <summary>
/// Um S3 local por coleção. As credenciais de teste vão em variáveis de ambiente do processo porque os hosts
/// só aceitam a cadeia padrão do SDK. Cada teste cria o próprio bucket.
/// </summary>
public sealed class S3Fixture : IAsyncLifetime
{
    public const string Region = "sa-east-1";

    private static readonly Dictionary<string, string> TestCredentials = new()
    {
        ["AWS_ACCESS_KEY_ID"] = "test",
        ["AWS_SECRET_ACCESS_KEY"] = "test",
    };

    private readonly LocalStackContainer _container = new LocalStackBuilder("localstack/localstack:4.7")
        .WithEnvironment("SERVICES", "s3")
        .Build();

    private readonly Dictionary<string, string?> _previousEnvironment = [];

    public string ServiceUrl => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        foreach (var (name, value) in TestCredentials)
        {
            _previousEnvironment[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        await _container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
        foreach (var (name, value) in _previousEnvironment)
            Environment.SetEnvironmentVariable(name, value);
    }

    public AmazonS3Config ClientConfig() => new()
    {
        ServiceURL = ServiceUrl,
        ForcePathStyle = true,
        AuthenticationRegion = Region,
    };

    public async Task<string> CreateBucketAsync()
    {
        var bucket = "im-raw-" + Guid.CreateVersion7().ToString("n");
        using var client = new AmazonS3Client(ClientConfig());
        await client.PutBucketAsync(new PutBucketRequest { BucketName = bucket, BucketRegionName = Region });
        return bucket;
    }

    /// <summary>A configuração de um host para gravar ou ler no bucket, sem <c>StoragePath</c>.</summary>
    public Dictionary<string, string?> HostSettings(string host, string bucket) => new()
    {
        [$"{host}:RawStorage"] = "S3",
        [$"{host}:S3:Bucket"] = bucket,
        [$"{host}:S3:Region"] = Region,
        [$"{host}:S3:ServiceUrl"] = ServiceUrl,
    };
}

[CollectionDefinition(Name)]
public sealed class S3Collection : ICollectionFixture<S3Fixture>, ICollectionFixture<PostgresFixture>
{
    public const string Name = "s3";
}
