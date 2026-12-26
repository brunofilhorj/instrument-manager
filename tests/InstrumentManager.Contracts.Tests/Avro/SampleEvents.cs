using System.Text.Json;

namespace InstrumentManager.Contracts.Tests.Avro;

/// <summary>
/// Um envelope de cada evento com schema Avro, montado com valores do sample do CDB (<c>samples/inoa/cdb-cdbr260086u.json</c>).
/// </summary>
internal static class SampleEvents
{
    private const string InstrumentId = "019b0000-0000-7000-8000-000000000001";
    private static readonly DateTimeOffset OccurredAt = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> All() =>
    [
        [Envelope(EventTypes.InstrumentCandidate, Candidate())],
        [Envelope(EventTypes.InstrumentCreated, new InstrumentCreated(InstrumentId, 1, Cdb.Clone()))],
        [Envelope(EventTypes.InstrumentUpdated, Updated())],
        [Envelope(EventTypes.InstrumentStatusChanged, new InstrumentStatusChanged(InstrumentId, "Active", "Matured", new DateOnly(2028, 1, 3)))],
        [Envelope(EventTypes.InstrumentState, State())],
        [Envelope(EventTypes.DqConflictDetected, Conflict())],
        [Envelope(EventTypes.DqResolved, new DqResolved(
            InstrumentId,
            "fixedIncome.indexPercentage",
            "InformValue",
            "",
            "curator",
            DqCategory.Field,
            "issue-1",
            Json("0.12"),
            new DateOnly(2027, 1, 3),
            null,
            "item-1",
            "Fora do preço de mercado.",
            "quarantine-1"))],
        [Envelope(
            EventTypes.DqConflictCleared,
            new DqConflictCleared("parceiro:analysis:A-1", "pendingReference", DqCategory.PendingReference, "O instrumento apareceu."))],
        [Envelope(
            EventTypes.DqShadowDivergenceDetected,
            new DqShadowDivergenceDetected(
                InstrumentId,
                "name",
                "nelogica",
                Json("\"Inoa name\""),
                Json("\"Nelogica name\""),
                "Overruled"))],
        [Envelope(EventTypes.SourceRegistered, new SourceRegistered("inoa", 2, Json("""{"sourceId":"inoa","canCreateInstruments":true}""")))],
        [Envelope(EventTypes.PolicyChanged, new PolicyChanged("RetentionPolicy", "default", 2, Json("""{"candidateInboxDays":7}""")))],
        [Envelope(EventTypes.IngestBatchNormalized, new IngestBatchNormalized(
            "inoa",
            "hash:cdb-cdbr260086u.json",
            "inoa.json",
            0,
            3,
            [new SkippedItems(IngestSkipReasons.ScopeOff, "CDB", 1, ["TICKER:CDBR260086U"])]))],
        [Envelope(EventTypes.EnrichmentSubmitted, new EnrichmentSubmission(
            "parceiro",
            "analysis",
            1,
            "A-1",
            EnrichmentOperation.Upsert,
            [
                new EnrichmentReference("main", [new EnrichmentIdentifier("TICKER", "ENBR3", "BVMF"), new EnrichmentIdentifier("ISIN", "BRENBRACNOR2")], true),
                new EnrichmentReference("peer", [new EnrichmentIdentifier("TICKER", "ENBR3F")], false),
            ],
            OccurredAt,
            Json("""{"score":10.50}""")))],
        [Envelope(EventTypes.EnrichmentReceived, new EnrichmentReceived(
            "parceiro",
            "analysis",
            1,
            "A-1",
            EnrichmentOperation.Close,
            "Shadow",
            [new ResolvedReference("main", true, InstrumentId, "Equity"), new ResolvedReference("peer", false, null, null)],
            OccurredAt,
            Json("null")))],
        [Envelope(EventTypes.EnrichmentApplied, new EnrichmentApplied(
            "item-1", "parceiro", "analysis", 1, "A-1", EnrichmentOperation.Upsert, [InstrumentId], 3, OccurredAt, ["score: acima do usual"], "curator"))],
        [Envelope(EventTypes.EnrichmentRejected, new EnrichmentRejected(
            "item-2", "parceiro", "analysis", 1, "A-1", EnrichmentOperation.Upsert, [], OccurredAt, ["/score: ausente"]))],
    ];

    public static JsonElement Cdb { get; } = LoadCdb();

    private static object Envelope<T>(string type, T data) =>
        new EventEnvelope<T>("evt-" + type, type, 1, InstrumentId, OccurredAt, "batch-cdb", null, data);

    private static InstrumentCandidate Candidate() =>
        new(
            null,
            "inoa",
            OccurredAt,
            1.0,
            [
                new CandidateClaim("fixedIncome.index", Cdb.GetProperty("indexName").Clone(), null, null),
                new CandidateClaim("fixedIncome.indexPercentage", Cdb.GetProperty("interestRateAsIndexPercentage").Clone(), OccurredAt, 0.9),
                new CandidateClaim("fixedIncome.nominalValue", Cdb.GetProperty("nominalValue").Clone(), null, null),
            ],
            [new CandidateIdentifier("CETIP_CODE", Cdb.GetProperty("codeInClearing").GetString()!, "inoa")]);

    private static InstrumentUpdated Updated() =>
        new(
            InstrumentId,
            2,
            OccurredAt.AddSeconds(1),
            [
                new FieldChange("fixedIncome.indexPercentage", Json("103"), Cdb.GetProperty("interestRateAsIndexPercentage").Clone(), ResolutionOutcome.Resolved, "inoa"),
                new FieldChange("fixedIncome.rate", null, null, ResolutionOutcome.Held, "inoa"),
            ]);

    private static InstrumentState State() =>
        new(
            InstrumentId,
            "CDB",
            "Active",
            2,
            false,
            ["fixedIncome.rate"],
            [
                new InstrumentStateField("fixedIncome.index", Cdb.GetProperty("indexName").Clone()),
                new InstrumentStateField("fixedIncome.indexPercentage", Cdb.GetProperty("interestRateAsIndexPercentage").Clone()),
            ],
            [new InstrumentStateAlias("CETIP_CODE", Cdb.GetProperty("codeInClearing").GetString()!, "inoa")]);

    private static DqConflictDetected Conflict() =>
        new(
            InstrumentId,
            "fixedIncome.indexPercentage",
            [
                new DisputedClaim("claim-1", "inoa", Cdb.GetProperty("interestRateAsIndexPercentage").Clone()),
                new DisputedClaim("claim-2", "manual", Json("104")),
            ],
            "Divergência acima da tolerância.",
            DqCategory.Field,
            Criticality.Critical,
            "CDB",
            "CDBR260086U",
            "item-1",
            CanCreateInstrument: true,
            Incoming: Json("""{"name":"PETROBRAS PN"}"""),
            QuarantineId: "quarantine-1");

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static JsonElement LoadCdb()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "samples", "inoa", "cdb-cdbr260086u.json");
            if (File.Exists(path))
                return Json(File.ReadAllText(path));
        }

        throw new FileNotFoundException("Sample do CDB não encontrado.");
    }
}
