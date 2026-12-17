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

    internal sealed class AdjustableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
