using System.Text.Json;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Registry;

/// <summary>
/// Registry num banco isolado, com o schema aplicado, a carga inicial feita e um relógio controlado pelo teste.
/// </summary>
internal sealed class RegistryTestBed : IAsyncDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private RegistryTestBed(NpgsqlDataSource dataSource, AdjustableTime clock)
    {
        DataSource = dataSource;
        Clock = clock;
        Store = new RegistryStore(dataSource, clock);
    }

    public NpgsqlDataSource DataSource { get; }

    public AdjustableTime Clock { get; }

    public RegistryStore Store { get; }

    public static async Task<RegistryTestBed> CreateAsync(PostgresFixture postgres)
    {
        var dataSource = NpgsqlDataSource.Create(await postgres.CreateIsolatedDatabaseAsync());
        var bed = new RegistryTestBed(dataSource, new AdjustableTime(Start));
        await AdminSchema.ApplyAsync(dataSource);
        await bed.Store.SeedAsync(RegistrySeed.FromDefaults());
        return bed;
    }

    /// <summary>Perfil do Inoa com os FIIs em Shadow: uma mudança de modo, que exige quatro olhos.</summary>
    public static RegistryProposal InoaProfileChange(string author, DateTimeOffset? effectiveFrom = null)
    {
        var profile = new SourceProfile(
            KnownSources.Inoa,
            canCreateInstruments: true,
            targets:
            [
                new SourceTarget(RegistryDefaults.PhaseKinds, pathPrefixes: [], SourceMode.Active),
                new SourceTarget([InstrumentKind.FII], pathPrefixes: [], SourceMode.Shadow),
            ]);
        return new RegistryProposal(
            RegistryItemKind.SourceProfile,
            KnownSources.Inoa,
            RegistryContentJson.Serialize(profile),
            author,
            "Observar FIIs do Inoa antes de valer.",
            effectiveFrom);
    }

    /// <summary>Perfil de uma fonte que ainda não está no Registry, Shadow nas classes da fase.</summary>
    public static RegistryProposal NewSourceProfile(string sourceId, string author)
    {
        var profile = new SourceProfile(
            sourceId,
            canCreateInstruments: false,
            targets: [new SourceTarget(RegistryDefaults.PhaseKinds, pathPrefixes: [], SourceMode.Shadow)]);
        return new RegistryProposal(
            RegistryItemKind.SourceProfile, sourceId, RegistryContentJson.Serialize(profile), author, "Fonte nova em Shadow.");
    }

    /// <summary>Retenção com a <c>candidate_inbox</c> em 14 dias: uma mudança de política.</summary>
    public static RegistryProposal RetentionChange(string author) =>
        new(
            RegistryItemKind.RetentionPolicy,
            RegistryKeys.Default,
            RegistryContentJson.Serialize(new RetentionPolicy(sources: [], DefaultRetention.KeepAll, candidateInboxDays: 14, outboxDays: RegistryDefaults.RetentionPolicy.OutboxDays)),
            author,
            "Inbox guardada por duas semanas.");

    /// <summary>Linhas da <c>admin_outbox</c> em ordem de gravação.</summary>
    public async Task<IReadOnlyList<AdminOutboxRow>> OutboxAsync()
    {
        await using var connection = await DataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT event_id, type, subject, payload::text, published_at IS NOT NULL FROM admin_outbox ORDER BY occurred_at, event_id",
            connection);
        var rows = new List<AdminOutboxRow>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            using var payload = JsonDocument.Parse(reader.GetString(3));
            rows.Add(new AdminOutboxRow(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), payload.RootElement.Clone(), reader.GetBoolean(4)));
        }

        return rows;
    }

    /// <summary>Propõe e envia para aprovação, devolvendo a versão pendente.</summary>
    public async Task<RegistryVersion> PendingAsync(RegistryProposal proposal)
    {
        var draft = Succeeded(await Store.ProposeAsync(proposal));
        return Succeeded(await Store.SubmitAsync(draft.VersionId, proposal.Author));
    }

    public async Task<RegistryVersion> ActiveInoaProfileAsync() =>
        await Store.GetActiveAsync(RegistryItemKind.SourceProfile, KnownSources.Inoa)
        ?? throw new InvalidOperationException("Perfil do Inoa sem versão Active.");

    public static RegistryVersion Succeeded(RegistryResult result)
    {
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Version!;
    }

    public ValueTask DisposeAsync() => DataSource.DisposeAsync();

    internal sealed record AdminOutboxRow(string EventId, string Type, string Subject, JsonElement Payload, bool IsPublished);

    internal sealed class AdjustableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
