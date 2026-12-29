using InstrumentManager.Hosting;
using Microsoft.Extensions.Configuration;

namespace InstrumentManager.Integration.Tests;

public sealed class SharedSettingsTests
{
    [Fact]
    public void Shared_value_reaches_every_module_and_wins()
    {
        var configuration = With(new()
        {
            ["ConnectionStrings:InstrumentManager"] = "Host=db",
            ["Shared:Kafka:BootstrapServers"] = "shared:9092",
            ["Shared:S3:Bucket"] = "",
            ["Master:Kafka:BootstrapServers"] = "own:9092",
            ["Master:S3:Bucket"] = "own-bucket",
        });

        configuration.AddSharedSettings("Landing", "Master");

        Assert.Equal("Host=db", configuration.GetConnectionString("Landing"));
        Assert.Equal("Host=db", configuration.GetConnectionString("Master"));
        Assert.Equal("shared:9092", configuration["Landing:Kafka:BootstrapServers"]);
        Assert.Equal("shared:9092", configuration["Master:Kafka:BootstrapServers"]);
        Assert.Equal("own-bucket", configuration["Master:S3:Bucket"]);
    }

    [Fact]
    public void Missing_connection_string_stops_the_application()
    {
        var error = Assert.Throws<InvalidOperationException>(() => With([]).AddSharedSettings("Master"));

        Assert.Contains(SharedSettings.ConnectionStringName, error.Message, StringComparison.Ordinal);
    }

    private static ConfigurationManager With(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(settings);
        return configuration;
    }
}
