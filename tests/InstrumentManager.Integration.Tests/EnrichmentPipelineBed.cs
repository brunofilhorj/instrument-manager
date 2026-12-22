using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Enrichment.Handlers;
using InstrumentManager.Enrichment.Outbox;
using InstrumentManager.Enrichment.Persistence;
using InstrumentManager.Enrichment.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sdk.Enrichers;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>The enrichment pipeline over an isolated database, without Kafka.</summary>
public abstract class EnrichmentPipelineBed(PostgresFixture postgres) : IAsyncLifetime
{
    protected const string Source = "synthetic";
    protected const string TypeName = "demo";
    protected static readonly DateTimeOffset Observed = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FixedCollection<EnrichmentType> _types = new(type => type.Name);
    private readonly FixedCollection<EnrichmentPolicy> _policies = new(policy => policy.Type);
    private readonly RecordingPublisher _published = new();

    protected string ConnectionString { get; private set; } = null!;

    protected NpgsqlDataSource DataSource { get; private set; } = null!;

    private protected IRegistryCollection<EnrichmentType> Types => _types;

    protected ManualTime Clock { get; } = new(new DateTimeOffset(2026, 9, 2, 0, 0, 0, TimeSpan.Zero));

    private protected EnrichmentPipeline Pipeline { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        ConnectionString = await postgres.CreateIsolatedDatabaseAsync();
        DataSource = NpgsqlDataSource.Create(ConnectionString);
        await EnrichmentSchema.ApplyAsync(DataSource);
        RegisterType(TypeName, EnrichmentShape.State);
        Build();
        await StartAsync();
    }

    public virtual async Task DisposeAsync() => await DataSource.DisposeAsync();

    /// <summary>What a test class needs besides the pipeline.</summary>
    protected virtual Task StartAsync() => Task.CompletedTask;

    protected void Build(params IEnrichmentHandler[] handlers) =>
        Pipeline = new EnrichmentPipeline(
            DataSource, _types, _policies, new EnrichmentHandlers(handlers), Clock, NullLogger<EnrichmentPipeline>.Instance);

    /// <summary>The schema asks for a number in <c>value</c>.</summary>
    protected void RegisterType(
        string name, EnrichmentShape shape, params string[] audiences) =>
        RegisterType(new EnrichmentType(
            name,
            1,
            JsonSerializer.SerializeToElement(new
            {
                type = "object",
                required = new[] { "value" },
                properties = new { value = new { type = "number" } },
            }),
            shape,
            EnrichmentDestination.Facet,
            Criticality.Critical,
            audiences.Length == 0 ? ["internal"] : audiences));

    protected void RegisterType(EnrichmentType type) => _types.Set(type);

    protected void Policy(ApprovalMode approval, ApprovalMode closeApproval = ApprovalMode.Automatic, string type = TypeName) =>
        _policies.Set(new EnrichmentPolicy(type, [new EnrichmentRule([], [], approval, closeApproval)]), version: 7);

    protected static EnrichmentReceived Item(
        decimal value,
        int minutes = 0,
        string key = "item-1",
        SourceMode mode = SourceMode.Active,
        EnrichmentOperation operation = EnrichmentOperation.Upsert,
        string type = TypeName,
        params string[] instruments) =>
        new(
            Source,
            type,
            1,
            key,
            operation,
            mode.ToString(),
            (instruments.Length == 0 ? ["instr-1"] : instruments)
                .Select((id, index) => new ResolvedReference($"ref-{index}", true, id, "Equity"))
                .ToArray(),
            Observed.AddMinutes(minutes),
            operation is EnrichmentOperation.Close
                ? JsonSerializer.SerializeToElement<object?>(null)
                : JsonSerializer.SerializeToElement(new { value }));

    /// <returns>The id of the event, to deliver it again.</returns>
    protected async Task<string> ReceiveAsync(EnrichmentReceived item, string? eventId = null)
    {
        eventId ??= Guid.CreateVersion7().ToString();
        await Pipeline.ReceiveAsync(
            new EventEnvelope<EnrichmentReceived>(
                eventId, EventTypes.EnrichmentReceived, 1, item.ItemKey, Clock.GetUtcNow(), "batch-1", null, item),
            CancellationToken.None);
        return eventId;
    }

    /// <summary>What left the outbox since the last call.</summary>
    private protected async Task<IReadOnlyList<OutboxMessage>> PublishedAsync()
    {
        _published.Messages.Clear();
        await new OutboxDispatcher(DataSource, _published, Clock).DrainAsync(CancellationToken.None);
        return _published.Messages.ToArray();
    }

    private protected static T DataOf<T>(OutboxMessage message)
    {
        Assert.Equal(typeof(T), EventSchemas.ForEventType(message.Type).DataType);
        return message.Payload.Deserialize<T>()!;
    }

    /// <summary>States of the items of a key, in the order they arrived.</summary>
    protected async Task<string[]> StatesAsync(string key = "item-1") =>
        await ScalarAsync<string[]>(
            $"SELECT COALESCE(array_agg(state ORDER BY item_id), '{{}}') FROM enrichment_item WHERE item_key = '{key}'");

    /// <summary>The value the Query API would read, or null.</summary>
    protected Task<decimal?> ReadAsync(string instrument = "instr-1") =>
        ScalarAsync<decimal?>($"SELECT (payload->>'value')::numeric FROM enrichment_read WHERE instrument_id = '{instrument}'");

    protected async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = DataSource.CreateCommand(sql);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }

    private sealed class RecordingPublisher : IOutboxPublisher
    {
        public List<OutboxMessage> Messages { get; } = [];

        public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>A negative value is suspect.</summary>
    protected sealed class SuspectNegatives(string type = TypeName) : IEnrichmentHandler
    {
        public string Type => type;

        public ValidationResult Validate(EnrichmentItem item, EnrichmentContext context) =>
            item.Operation is EnrichmentOperation.Upsert && item.Payload.GetProperty("value").GetDecimal() < 0
                ? ValidationResult.Suspect("valor negativo")
                : ValidationResult.Valid;

        public Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction transaction, CancellationToken cancellationToken) =>
            transaction.StoreFacetAsync(item, cancellationToken);
    }
}
