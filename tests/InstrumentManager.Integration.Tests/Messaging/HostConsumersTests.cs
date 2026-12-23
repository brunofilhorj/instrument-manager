using InstrumentManager.Enrichment;
using InstrumentManager.Master;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer;
using InstrumentManager.Quality;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Com Kafka e Registry ligados, os hosts leem o <c>im.dq.v1</c> e o <c>im.admin.v1</c>. Só a montagem: nada é iniciado.
/// </summary>
public sealed class HostConsumersTests
{
    [Fact]
    public void Quality_consumes_quality_and_registry_events() =>
        AssertBothConsumers("Quality", builder => builder.Services.AddQuality(builder.Configuration, builder.Environment));

    [Fact]
    public void Master_consumes_quality_and_registry_events() =>
        AssertBothConsumers("Master", builder => builder.Services.AddMaster(builder.Configuration));

    [Fact]
    public void Normalizer_consumes_quality_and_registry_events() =>
        AssertBothConsumers("Normalizer", builder => builder.Services.AddNormalizer(builder.Configuration));

    [Fact]
    public void Enrichment_consumes_quality_and_registry_events() =>
        AssertBothConsumers("Enrichment", builder => builder.Services.AddEnrichment(builder.Configuration, "Local"));

    private static void AssertBothConsumers(string section, Action<HostApplicationBuilder> register)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Local" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{section}"] = "Host=localhost;Database=unused",
            [$"{section}:StoragePath"] = Path.GetTempPath(),
            [$"{section}:CandidateTransport"] = "Kafka",
            [$"{section}:Kafka:Enabled"] = "true",
            [$"{section}:Kafka:BootstrapServers"] = "localhost:9",
            [$"{section}:Registry:BaseAddress"] = "http://127.0.0.1:9/",
            [$"{section}:Registry:LocalCopyDirectory"] = Path.GetTempPath(),
        });
        register(builder);
        using var host = builder.Build();

        Assert.Equal(2, host.Services.GetServices<IHostedService>().OfType<KafkaConsumerHost<object>>().Count());
    }
}
