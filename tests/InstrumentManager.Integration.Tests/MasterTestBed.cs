using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Master;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Prepara instrumentos como o Normalizer deixaria (linha + aliases) e aplica candidatos pelo Master real,
/// para que a projeção de leitura saia do mesmo caminho da produção. Sem política informada, vale a semente.
/// </summary>
internal sealed class MasterTestBed(string connectionString, IRegistryConfig<FieldPolicySet>? policy = null)
{
    public const string Inoa = "inoa";

    public async Task EnsureSchemaAsync()
    {
        await IdentitySchema.ApplyAsync(connectionString);
        await MasterSchema.ApplyAsync(connectionString);
    }

    public async Task<Guid> NewInstrumentAsync(
        InstrumentKind kind,
        string name,
        params (IdentifierType Type, string Value)[] aliases)
    {
        await EnsureSchemaAsync();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        var instrumentId = Guid.CreateVersion7();
        await using (var instrument = new NpgsqlCommand(
            """
            INSERT INTO instrument (instrument_id, kind, subtype, status, name, currency)
            VALUES (@instrument_id, @kind, NULL, 'Active', @name, 'BRL')
            """,
            connection))
        {
            instrument.Parameters.AddWithValue("instrument_id", instrumentId);
            instrument.Parameters.AddWithValue("kind", kind.ToString());
            instrument.Parameters.AddWithValue("name", name);
            await instrument.ExecuteNonQueryAsync();
        }

        foreach (var (type, value) in aliases)
            await InsertAliasAsync(connection, instrumentId, type, value);

        return instrumentId;
    }

    public Task<Guid> NewInstrumentAsync(InstrumentClaimSet sample) =>
        NewInstrumentAsync(
            sample.Kind,
            NameOf(sample),
            sample.Identifiers.Select(identifier => (identifier.Type, identifier.Value)).ToArray());

    /// <summary>Aplica um candidate como o Normalizer publicou, com o relógio no instante observado.</summary>
    public async Task<CandidateApplyResult> ApplyAsync(EventEnvelope<InstrumentCandidate> candidate)
    {
        await EnsureSchemaAsync();
        return await ApplyAsync(candidate.Data.ObservedAt, candidate);
    }

    public Task<CandidateApplyResult> ApplyAsync(Guid instrumentId, InstrumentClaimSet sample) =>
        ApplyAsync(
            instrumentId,
            sample.ObservedAt,
            Inoa,
            sample.Claims
                .Select(claim => new CandidateClaim(claim.Path, claim.Value.Clone(), claim.ValidFrom, claim.Confidence))
                .ToArray());

    public Task<CandidateApplyResult> ApplyAsync(
        Guid instrumentId,
        DateTimeOffset observedAt,
        string sourceId,
        IReadOnlyList<CandidateClaim> claims) =>
        ApplyAsync(observedAt, Candidate(instrumentId, observedAt, sourceId, claims));

    public Task<CandidateApplyResult> ApplyAsync(
        Guid instrumentId,
        DateTimeOffset observedAt,
        params (string Path, object Value)[] claims) =>
        ApplyAsync(instrumentId, observedAt, Inoa, Claims(claims));

    public static IReadOnlyList<CandidateClaim> Claims(params (string Path, object Value)[] claims) =>
        claims.Select(claim => new CandidateClaim(claim.Path, JsonSerializer.SerializeToElement(claim.Value), null, null)).ToArray();

    private static string NameOf(InstrumentClaimSet sample) =>
        sample.Claims.Single(claim => claim.Path == "name").Value.GetString()
        ?? throw new InvalidOperationException("Amostra sem nome.");

    private async Task<CandidateApplyResult> ApplyAsync(DateTimeOffset now, EventEnvelope<InstrumentCandidate> candidate)
    {
        // Um data source por aplicação: o pool é desta chamada e fecha com ela.
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var applier = new CandidateApplier(
            dataSource,
            new SurvivorshipEngine(),
            policy ?? RegistryConfigs.SeedFieldPolicy,
            new InstrumentReadProjector(),
            new InstrumentStateReader(),
            new FixedTime(now));
        return await applier.ApplyAsync(candidate, CancellationToken.None);
    }

    /// <summary>Runs <c>reproject --batch</c> with the profile the test gives to the source.</summary>
    public async Task<ReprojectResult> ReplayAsync(string batchId, string storagePath, IRegistryConfig<SourceProfile> profile)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Master"] = connectionString,
                ["Master:StoragePath"] = storagePath,
            })
            .Build();
        var reprojector = ReprojectCommand.Create(
            configuration, policy ?? RegistryConfigs.SeedFieldPolicy, new FixedSourceProfiles(profile));
        return await reprojector.ReplayBatchAsync(batchId, null, CancellationToken.None);
    }

    private static async Task InsertAliasAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        IdentifierType type,
        string value)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument_aliases (alias_id, instrument_id, id_type, id_value, source_system)
            VALUES (@alias_id, @instrument_id, @id_type, @id_value, @source_system)
            """,
            connection);
        command.Parameters.AddWithValue("alias_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("id_type", type.ToString());
        command.Parameters.AddWithValue("id_value", value);
        command.Parameters.AddWithValue("source_system", Inoa);
        await command.ExecuteNonQueryAsync();
    }

    private static EventEnvelope<InstrumentCandidate> Candidate(
        Guid instrumentId,
        DateTimeOffset observedAt,
        string sourceId,
        IReadOnlyList<CandidateClaim> claims) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.InstrumentCandidate,
            1,
            instrumentId.ToString(),
            observedAt,
            "batch-test-bed",
            null,
            new InstrumentCandidate(instrumentId.ToString(), sourceId, observedAt, 1, claims, []));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
