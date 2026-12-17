using InstrumentManager.Registry.Client;
using Microsoft.Extensions.Configuration;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>
/// T-14 da Fase 1: a seção do host liga o Registry; sem <c>BaseAddress</c>, ele fica desligado.
/// </summary>
public sealed class RegistryClientOptionsTests
{
    private const string Section = "Host:Registry";

    [Fact]
    public void Without_base_address_the_registry_is_off()
    {
        Assert.Null(RegistryClientOptions.From(SectionWith([])));
    }

    [Fact]
    public void Base_address_and_local_copy_turn_it_on_with_the_default_timings()
    {
        var options = RegistryClientOptions.From(SectionWith(new()
        {
            ["BaseAddress"] = "http://admin-api:8080/",
            ["LocalCopyDirectory"] = "/var/lib/im/registry",
        }));

        Assert.NotNull(options);
        Assert.Equal(new Uri("http://admin-api:8080/"), options.BaseAddress);
        Assert.Equal("/var/lib/im/registry", options.LocalCopyDirectory);
        Assert.Equal(TimeSpan.FromSeconds(5), options.RequestTimeout);
        Assert.Equal(TimeSpan.FromMinutes(1), options.RetryInterval);
    }

    [Fact]
    public void Configured_timings_and_group_prefix_override_the_defaults()
    {
        var options = RegistryClientOptions.From(SectionWith(new()
        {
            ["BaseAddress"] = "http://admin-api:8080/",
            ["LocalCopyDirectory"] = "/var/lib/im/registry",
            ["RequestTimeout"] = "00:00:02",
            ["RetryInterval"] = "00:05:00",
            ["ConsumerGroupPrefix"] = "im.master.registry",
        }));

        Assert.NotNull(options);
        Assert.Equal(TimeSpan.FromSeconds(2), options.RequestTimeout);
        Assert.Equal(TimeSpan.FromMinutes(5), options.RetryInterval);
        Assert.Equal("im.master.registry", options.ConsumerGroupPrefix);
    }

    [Theory]
    [InlineData("admin-api", "/var/lib/im/registry", null)]
    [InlineData("http://admin-api:8080/", null, null)]
    [InlineData("http://admin-api:8080/", "/var/lib/im/registry", "cinco")]
    [InlineData("http://admin-api:8080/", "/var/lib/im/registry", "00:00:00")]
    public void Invalid_settings_fail_fast(string baseAddress, string? localCopyDirectory, string? retryInterval)
    {
        var section = SectionWith(new()
        {
            ["BaseAddress"] = baseAddress,
            ["LocalCopyDirectory"] = localCopyDirectory,
            ["RetryInterval"] = retryInterval,
        });

        Assert.Throws<InvalidOperationException>(() => RegistryClientOptions.From(section));
    }

    private static IConfigurationSection SectionWith(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => $"{Section}:{setting.Key}", setting => setting.Value))
            .Build()
            .GetSection(Section);
}
