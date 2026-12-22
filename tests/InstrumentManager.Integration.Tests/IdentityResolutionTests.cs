using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class IdentityResolutionTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string _connectionString = string.Empty;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact(Skip = "Sample ENBR3 (lote padrão) ainda não está em samples/inoa. O par com ENBR3F fica para T-35.")]
    public void Enbr_pair_uses_the_inoa_samples()
    {
    }

    [Fact]
    public async Task Two_lines_with_the_same_isin_share_one_security()
    {
        await using var resolver = await ResolverAsync();
        var standard = await resolver.ResolveAsync(Line("ENBR3", "A", "BRENBRACNOR2", "standard"));
        var fractional = await resolver.ResolveAsync(Line("ENBR3F", "B", "BRENBRACNOR2", "fractional"));

        var standardId = Assert.IsType<IdentityDecision.Resolved>(standard);
        var fractionalId = Assert.IsType<IdentityDecision.Resolved>(fractional);
        Assert.NotEqual(standardId.InstrumentId, fractionalId.InstrumentId);

        await using var connection = await OpenAsync();
        var standardSecurity = await SecurityIdAsync(connection, standardId.InstrumentId);
        var fractionalSecurity = await SecurityIdAsync(connection, fractionalId.InstrumentId);
        Assert.Equal(standardSecurity, fractionalSecurity);
        Assert.Equal(1, await CountAsync(connection, "SELECT COUNT(*) FROM security WHERE isin = 'BRENBRACNOR2'"));

        var again = Assert.IsType<IdentityDecision.Resolved>(await resolver.ResolveAsync(
            Line("ENBR3F", "B", "BRENBRACNOR2", "fractional")));
        Assert.Equal(fractionalId.InstrumentId, again.InstrumentId);
        Assert.False(again.Created);
    }

    [Fact]
    public async Task Cdb_sample_resolves_by_cetip_and_reingestion_does_not_duplicate()
    {
        var cetip = SampleText("cdb-cdbr260086u.json", "cetipCode");
        Assert.Equal("CDBR260086U", cetip);

        await using var resolver = await ResolverAsync();
        var first = Assert.IsType<IdentityDecision.Resolved>(await resolver.ResolveAsync(Cdb(cetip)));
        var second = Assert.IsType<IdentityDecision.Resolved>(await resolver.ResolveAsync(Cdb(cetip)));

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(first.InstrumentId, second.InstrumentId);

        await using var connection = await OpenAsync();
        Assert.Equal(1, await CountAsync(
            connection,
            """
            SELECT COUNT(*)
            FROM instrument_aliases
            WHERE id_type = 'CETIP_CODE' AND id_value = 'CDBR260086U' AND valid_to IS NULL
            """));
        Assert.Equal(first.InstrumentId, await OwnerAsync(connection, IdentifierType.CETIP_CODE, cetip));
    }

    [Fact]
    public async Task Conflicting_identifiers_are_quarantined_and_nothing_is_merged()
    {
        await using var resolver = await ResolverAsync();
        var cetip = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Cdb("CDB-QUARENTENA")));
        var b3 = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Line("OUTRO3", "SEC-QUARENTENA", null, null)));

        var clash = Assert.IsType<IdentityDecision.Quarantined>(await resolver.ResolveAsync(new IdentityRequest(
            InstrumentKind.Equity,
            "Conflito",
            "BRL",
            null,
            null,
            null,
            null,
            null,
            [
                Id(IdentifierType.CETIP_CODE, "CDB-QUARENTENA"),
                Id(IdentifierType.B3_SECURITY_ID, "SEC-QUARENTENA"),
            ])));

        Assert.Contains(cetip.InstrumentId, clash.InstrumentIds);
        Assert.Contains(b3.InstrumentId, clash.InstrumentIds);

        await using var connection = await OpenAsync();
        Assert.Equal(cetip.InstrumentId, await OwnerAsync(connection, IdentifierType.CETIP_CODE, "CDB-QUARENTENA"));
        Assert.Equal(b3.InstrumentId, await OwnerAsync(connection, IdentifierType.B3_SECURITY_ID, "SEC-QUARENTENA"));
        Assert.Equal(1, await CountAsync(
            connection,
            "SELECT COUNT(*) FROM quarantine WHERE quarantine_id = @id",
            ("id", clash.QuarantineId)));

        var conflict = await ConflictAsync(connection);
        Assert.Equal(DqCategory.Identity, conflict.Category);
        Assert.Equal(DqConflictDetected.IdentityPath, conflict.Path);
        Assert.Equal(nameof(InstrumentKind.Equity), conflict.InstrumentKind);
        Assert.Null(conflict.Criticality);
        Assert.Contains(conflict.Claims, claim => claim.ClaimId == cetip.InstrumentId.ToString());
        Assert.Contains(conflict.Claims, claim => claim.ClaimId == b3.InstrumentId.ToString());
        Assert.Contains(
            new[] { cetip.InstrumentId.ToString(), b3.InstrumentId.ToString() },
            id => id == conflict.InstrumentId);
        Assert.False(string.IsNullOrWhiteSpace(conflict.InstrumentName));
        Assert.Equal(1, await OutboxSchemaVersionAsync(connection));
    }

    [Fact]
    public async Task Quarantine_without_an_instrument_uses_the_quarantine_id_as_the_event_key()
    {
        await using var resolver = await ResolverAsync();
        var quarantineId = await resolver.QuarantineAsync(RegistryDefaults.InoaProfile, "indexador desconhecido");

        await using var connection = await OpenAsync();
        var conflict = await ConflictAsync(connection);
        Assert.Equal(quarantineId.ToString(), conflict.InstrumentId);
        Assert.Equal(DqCategory.Identity, conflict.Category);
        Assert.Equal(DqConflictDetected.IdentityPath, conflict.Path);
        Assert.Empty(conflict.Claims);
        Assert.Null(conflict.InstrumentKind);
    }

    [Fact]
    public async Task Price_source_does_not_create_an_instrument()
    {
        await using var resolver = await ResolverAsync();
        var decision = Assert.IsType<IdentityDecision.Unresolved>(await resolver.ResolveAsync(
            Line("FANTASMA3", "SEC-FANTASMA", null, null),
            RegistryDefaults.NelogicaProfile));

        await using var connection = await OpenAsync();
        Assert.Equal(0, await CountAsync(
            connection,
            "SELECT COUNT(*) FROM instrument_aliases WHERE id_value = 'SEC-FANTASMA'"));
        Assert.Equal(1, await CountAsync(
            connection,
            "SELECT COUNT(*) FROM pending_references WHERE pending_id = @id",
            ("id", decision.PendingId)));
    }

    [Fact]
    public async Task Vendor_id_matches_only_within_its_source_scope()
    {
        await using var resolver = await ResolverAsync();
        var existing = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(VendorInstrument("SHARED-ID", "INOA3"), RegistryDefaults.InoaProfile));

        var pending = Assert.IsType<IdentityDecision.Unresolved>(
            await resolver.ResolveAsync(
                VendorInstrument("SHARED-ID", "NLOG3"),
                RegistryDefaults.NelogicaProfile));

        await using var connection = await OpenAsync();
        Assert.Equal(1, await CountAsync(
            connection,
            "SELECT count(*) FROM instrument_aliases WHERE id_type = 'VENDOR_ID' AND id_value = 'SHARED-ID' AND source_system = 'inoa'"));
        Assert.Equal(0, await CountAsync(
            connection,
            "SELECT count(*) FROM instrument_aliases WHERE id_type = 'VENDOR_ID' AND id_value = 'SHARED-ID' AND source_system = 'nelogica'"));
        Assert.Equal(1, await CountAsync(
            connection,
            "SELECT count(*) FROM pending_references WHERE pending_id = @id",
            ("id", pending.PendingId)));
        Assert.NotEqual(Guid.Empty, existing.InstrumentId);
    }

    [Fact]
    public async Task Source_without_alias_types_only_adds_codes_when_it_creates_instruments()
    {
        await using var resolver = await ResolverAsync();
        var instrument = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Line("ALIA3", "SEC-ALIAS", null, null)));

        await resolver.ResolveAsync(WithInternalCode("ALIA3", "NEL-1"), RegistryDefaults.NelogicaProfile);
        Assert.Empty(await AliasesAsync(instrument.InstrumentId, "INTERNAL_CODE"));

        await resolver.ResolveAsync(WithInternalCode("ALIA3", "INO-1"), RegistryDefaults.InoaProfile);
        Assert.Equal(["inoa:INO-1"], await AliasesAsync(instrument.InstrumentId, "INTERNAL_CODE"));
    }

    [Fact]
    public async Task Source_with_alias_types_only_adds_the_allowed_types()
    {
        await using var resolver = await ResolverAsync();
        var instrument = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Line("ALIB3", "SEC-ALIAS-B", null, null)));
        var source = new SourceProfile("parceiro", canCreateInstruments: false, targets: [], aliasTypes: [IdentifierType.INTERNAL_CODE]);
        var ignored = new List<string>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (metric, meterListener) =>
        {
            if (metric.Name == "normalizer.aliases.ignored")
                meterListener.EnableMeasurementEvents(metric);
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            var values = tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value?.ToString());
            if (values["source.id"] == "parceiro")
                ignored.Add(values["alias.type"]!);
        });
        listener.Start();

        var linked = Assert.IsType<IdentityDecision.Resolved>(await resolver.ResolveAsync(
            WithInternalCode("ALIB3", "PAR-1", new NormalizedIdentifier(IdentifierType.VENDOR_ID, "VEN-1", null, null, null, null)),
            source));

        Assert.Equal(instrument.InstrumentId, linked.InstrumentId);
        Assert.Equal(["parceiro:PAR-1"], await AliasesAsync(instrument.InstrumentId, "INTERNAL_CODE"));
        Assert.Empty(await AliasesAsync(instrument.InstrumentId, "VENDOR_ID", "parceiro"));
        Assert.Equal(["VENDOR_ID"], ignored);
    }

    private static IdentityRequest WithInternalCode(string ticker, string code, params NormalizedIdentifier[] others) => new(
        InstrumentKind.Equity,
        ticker,
        "BRL",
        null,
        null,
        null,
        null,
        null,
        [
            new(IdentifierType.TICKER, ticker, null, null, null, null),
            new(IdentifierType.INTERNAL_CODE, code, null, null, null, null),
            .. others,
        ]);

    private async Task<IReadOnlyList<string>> AliasesAsync(Guid instrumentId, string type, string? source = null)
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT source_system || ':' || id_value FROM instrument_aliases
            WHERE instrument_id = @id AND id_type = @type AND (@source::text IS NULL OR source_system = @source)
            ORDER BY 1
            """,
            connection);
        command.Parameters.AddWithValue("id", instrumentId);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("source", (object?)source ?? DBNull.Value);
        var aliases = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            aliases.Add(reader.GetString(0));
        return aliases;
    }

    private async Task<ResolverScope> ResolverAsync()
    {
        await IdentitySchema.ApplyAsync(_connectionString);
        var dataSource = NpgsqlDataSource.Create(_connectionString);
        return new ResolverScope(new IdentityResolver(dataSource, new InMemoryAliasCache(), TimeProvider.System), dataSource);
    }

    private sealed class ResolverScope(IdentityResolver resolver, NpgsqlDataSource dataSource) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => dataSource.DisposeAsync();

        public Task<IdentityDecision> ResolveAsync(IdentityRequest request, CancellationToken cancellationToken = default) =>
            resolver.ResolveAsync(request, RegistryDefaults.InoaProfile, cancellationToken);

        public Task<IdentityDecision> ResolveAsync(
            IdentityRequest request,
            SourceProfile source,
            CancellationToken cancellationToken = default) =>
            resolver.ResolveAsync(request, source, cancellationToken);

        public Task<Guid> QuarantineAsync(SourceProfile source, string reason) =>
            resolver.QuarantineAsync(source, reason);
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static IdentityRequest Cdb(string cetip) => new(
        InstrumentKind.CDB,
        cetip,
        "BRL",
        "CDB",
        null,
        null,
        null,
        null,
        [Id(IdentifierType.CETIP_CODE, cetip)]);

    private static IdentityRequest VendorInstrument(string vendorId, string ticker) => new(
        InstrumentKind.Equity,
        ticker,
        "BRL",
        null,
        null,
        null,
        null,
        null,
        [
            new NormalizedIdentifier(IdentifierType.VENDOR_ID, vendorId, null, null, null, null),
            Id(IdentifierType.TICKER, ticker),
        ]);

    private static IdentityRequest Line(string ticker, string securityId, string? isin, string? segment)
    {
        var identifiers = new List<NormalizedIdentifier>
        {
            Id(IdentifierType.B3_SECURITY_ID, securityId),
            Id(IdentifierType.TICKER, ticker),
        };
        if (isin is not null)
            identifiers.Add(Id(IdentifierType.ISIN, isin));

        return new IdentityRequest(
            InstrumentKind.Equity,
            ticker,
            "BRL",
            null,
            isin,
            isin is null ? null : "ON",
            null,
            segment,
            identifiers);
    }

    private static NormalizedIdentifier Id(IdentifierType type, string value) =>
        new(type, value, "inoa", null, null, null);

    private static async Task<Guid> SecurityIdAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT security_id FROM instrument WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        var scalar = await command.ExecuteScalarAsync();
        return Assert.IsType<Guid>(scalar);
    }

    private static async Task<Guid> OwnerAsync(NpgsqlConnection connection, IdentifierType type, string value)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT instrument_id
            FROM instrument_aliases
            WHERE id_type = @id_type AND id_value = @id_value AND valid_to IS NULL
            """,
            connection);
        command.Parameters.AddWithValue("id_type", type.ToString());
        command.Parameters.AddWithValue("id_value", value);
        var scalar = await command.ExecuteScalarAsync();
        return Assert.IsType<Guid>(scalar);
    }

    private static async Task<DqConflictDetected> ConflictAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            "SELECT payload::text FROM normalizer_outbox WHERE type = @type",
            connection);
        command.Parameters.AddWithValue("type", EventTypes.DqConflictDetected);
        var payload = (string)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Conflito de identidade ausente."));
        return JsonSerializer.Deserialize<DqConflictDetected>(payload)
            ?? throw new InvalidOperationException("Payload de conflito vazio.");
    }

    private static async Task<int> OutboxSchemaVersionAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            "SELECT schema_version FROM normalizer_outbox WHERE type = @type",
            connection);
        command.Parameters.AddWithValue("type", EventTypes.DqConflictDetected);
        return (int)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Conflito ausente."));
    }

    private static async Task<long> CountAsync(
        NpgsqlConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        var scalar = await command.ExecuteScalarAsync();
        return Convert.ToInt64(scalar);
    }

    private static string SampleText(string fileName, string propertyName)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(SamplePath(fileName)));
        var root = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement[0]
            : document.RootElement;
        return root.GetProperty(propertyName).GetString()
            ?? throw new InvalidOperationException($"{fileName} não traz {propertyName}.");
    }

    private static string SamplePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }
}
