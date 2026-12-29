using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Landing;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Integration.Tests.Storage;

/// <summary>
/// Landing, Normalizer e <c>reproject</c> no mesmo bucket, escolhido só por configuração e sem pasta compartilhada.
/// </summary>
[Collection(S3Collection.Name)]
public sealed class S3HostsTests(S3Fixture s3, PostgresFixture postgres)
{
    private const string BatchId = "batch-s3-cdbr260086u";

    [Fact]
    public async Task Payload_landed_in_s3_is_normalized_and_reprojected()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var bucket = await s3.CreateBucketAsync();
        await LandingSchema.ApplyAsync(connectionString);
        await IdentitySchema.ApplyAsync(connectionString);
        await NormalizerSchema.ApplyAsync(connectionString);

        using var landing = LandingHost(connectionString, bucket);
        var stored = await landing.Services.GetRequiredService<LandingProcessor>()
            .StoreAsync(Received(File.ReadAllBytes(InoaSamples.PathOf("cdb-cdbr260086u.json"))), CancellationToken.None);
        Assert.Equal($"s3://{bucket}/{stored.Data.Hash}", stored.Data.ObjectUri);

        using var normalizer = NormalizerHost(connectionString, bucket);
        Assert.Equal(1, await normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None));
        Assert.True(normalizer.Services.GetRequiredService<CandidateChannel>().TryRead(out _));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(Settings("Master", connectionString, bucket))
            .Build();
        var reprojector = ReprojectCommand.Create(
            configuration,
            await ReprojectCommand.LoadFieldPolicyAsync(configuration, CancellationToken.None),
            await ReprojectCommand.LoadSourceProfilesAsync(configuration, CancellationToken.None));
        var replayed = await reprojector.ReplayBatchAsync(BatchId, null, CancellationToken.None);
        Assert.Single(replayed.InstrumentIds);
    }

    private IHost LandingHost(string connectionString, string bucket)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(Settings("Landing", connectionString, bucket));
        builder.Services.AddLanding(builder.Configuration);
        return builder.Build();
    }

    private IHost NormalizerHost(string connectionString, string bucket)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Local" });
        builder.Configuration.AddInMemoryCollection(Settings("Normalizer", connectionString, bucket));
        builder.Configuration["Normalizer:CandidateTransport"] = "Memory";
        builder.Services.AddNormalizer(builder.Configuration, builder.Environment.EnvironmentName);
        return builder.Build();
    }

    private Dictionary<string, string?> Settings(string host, string connectionString, string bucket) =>
        new(s3.HostSettings(host, bucket)) { [$"ConnectionStrings:{host}"] = connectionString };

    private static EventEnvelope<RawReceived> Received(byte[] payload) => new(
        Guid.CreateVersion7().ToString(),
        EventTypes.RawReceived,
        1,
        $"{KnownSources.Inoa}:{BatchId}",
        DateTimeOffset.UtcNow,
        BatchId,
        null,
        new RawReceived(KnownSources.Inoa, BatchId, InoaFormats.Json, ContentHash.Sha256Hex(payload), payload, null));
}
