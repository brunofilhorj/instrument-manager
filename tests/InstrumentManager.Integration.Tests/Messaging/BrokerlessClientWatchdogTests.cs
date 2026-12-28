using Confluent.Kafka;
using InstrumentManager.Messaging;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>Quando o vigia age, sem broker nem espera real.</summary>
public sealed class BrokerlessClientWatchdogTests
{
    private const string Learned = """{"brokers":{"kafka:9092/1":{"source":"learned","state":"DOWN"}}}""";
    private const string Configured = """{"brokers":{"kafka:9092/bootstrap":{"source":"configured","state":"TRY_CONNECT"}}}""";
    private const string OnlyCoordinator = """{"brokers":{"GroupCoordinator":{"source":"logical","state":"INIT"}}}""";
    private const string Bootstrap = "kafka:9092";

    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
    private readonly RecordingClient _client = new();
    private readonly BrokerlessClientWatchdog _watchdog;

    public BrokerlessClientWatchdogTests() =>
        _watchdog = new BrokerlessClientWatchdog(
            new KafkaOptions { BootstrapServers = Bootstrap }, "group:topic", NullLogger.Instance, _time);

    [Fact]
    public void Client_without_brokers_gets_the_bootstrap_back_after_the_grace_period()
    {
        _watchdog.Inspect(_client, OnlyCoordinator);
        _time.Advance(BrokerlessClientWatchdog.DefaultGracePeriod - TimeSpan.FromSeconds(1));
        _watchdog.Inspect(_client, OnlyCoordinator);
        Assert.Empty(_client.Added);

        _time.Advance(TimeSpan.FromSeconds(1));
        _watchdog.Inspect(_client, OnlyCoordinator);

        Assert.Equal(Bootstrap, Assert.Single(_client.Added));
    }

    [Theory]
    [InlineData(Learned)]
    [InlineData(Configured)]
    public void Disconnected_client_that_still_knows_a_broker_is_left_alone(string statistics)
    {
        _watchdog.Inspect(_client, statistics);
        _time.Advance(TimeSpan.FromHours(1));
        _watchdog.Inspect(_client, statistics);

        Assert.Empty(_client.Added);
    }

    [Fact]
    public void Client_that_recovers_by_itself_restarts_the_grace_period()
    {
        _watchdog.Inspect(_client, OnlyCoordinator);
        _time.Advance(TimeSpan.FromSeconds(20));
        _watchdog.Inspect(_client, Learned);
        _watchdog.Inspect(_client, OnlyCoordinator);
        _time.Advance(TimeSpan.FromSeconds(20));
        _watchdog.Inspect(_client, OnlyCoordinator);

        Assert.Empty(_client.Added);
    }

    private sealed class RecordingClient : IClient
    {
        public List<string> Added { get; } = [];

        public Handle Handle => throw new NotSupportedException();

        public string Name => "recording";

        public int AddBrokers(string brokers)
        {
            Added.Add(brokers);
            return 1;
        }

        public void SetSaslCredentials(string username, string password) => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}
