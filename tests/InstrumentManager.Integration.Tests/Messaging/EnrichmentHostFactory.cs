using InstrumentManager.Domain.Registry;
using InstrumentManager.Enrichment;
using InstrumentManager.Enrichment.Pipeline;
using InstrumentManager.Messaging;
using InstrumentManager.Registry.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>The Enrichment host as in the compose, with the types and policies the test registers.</summary>
internal sealed class EnrichmentHostFactory(string connectionString, KafkaOptions kafka)
    : WebApplicationFactory<EnrichmentPipeline>
{
    public FixedCollection<EnrichmentType> Types { get; } = new(type => type.Name);

    public FixedCollection<EnrichmentPolicy> Policies { get; } = new(policy => policy.Type);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{EnrichmentHostExtensions.ConnectionStringName}", connectionString);
        builder.UseSetting($"{EnrichmentHostExtensions.KafkaSection}:Enabled", "true");
        builder.UseSetting($"{EnrichmentHostExtensions.KafkaSection}:BootstrapServers", kafka.BootstrapServers);
        builder.UseSetting($"{EnrichmentHostExtensions.KafkaSection}:SchemaRegistryUrl", kafka.SchemaRegistryUrl);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IRegistryCollection<EnrichmentType>>(Types);
            services.AddSingleton<IRegistryCollection<EnrichmentPolicy>>(Policies);
        });
    }
}
