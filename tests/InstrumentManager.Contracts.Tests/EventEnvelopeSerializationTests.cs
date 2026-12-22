using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Contracts.Tests;

public class EventEnvelopeSerializationTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public void Round_trips_instrument_updated()
    {
        using var oldTicker = JsonDocument.Parse("\"ENBR3\"");
        using var newTicker = JsonDocument.Parse("\"ENBR3F\"");
        var occurredAt = new DateTimeOffset(2026, 12, 7, 3, 0, 0, TimeSpan.Zero);
        var recordedAt = new DateTimeOffset(2026, 12, 7, 3, 0, 1, TimeSpan.Zero);
        var envelope = new EventEnvelope<InstrumentUpdated>(
            "evt-updated",
            EventTypes.InstrumentUpdated,
            1,
            "019b0000-0000-7000-8000-000000000001",
            occurredAt,
            "batch-1",
            null,
            new InstrumentUpdated(
                "019b0000-0000-7000-8000-000000000001",
                4,
                recordedAt,
                [
                    new FieldChange(
                        "identifiers.TICKER",
                        oldTicker.RootElement.Clone(),
                        newTicker.RootElement.Clone(),
                        ResolutionOutcome.Resolved,
                        "inoa"),
                    new FieldChange(
                        "status",
                        null,
                        null,
                        ResolutionOutcome.Held,
                        "inoa"),
                ]));

        var back = RoundTrip(envelope);

        Assert.Equal(envelope.EventId, back.EventId);
        Assert.Equal(EventTypes.InstrumentUpdated, back.Type);
        Assert.Equal(1, back.SchemaVersion);
        Assert.Equal(envelope.Subject, back.Subject);
        Assert.Equal(occurredAt, back.OccurredAt);
        Assert.Equal("batch-1", back.CorrelationId);
        Assert.Null(back.CausationId);
        Assert.Equal(4, back.Data.Version);
        Assert.Equal(recordedAt, back.Data.RecordedAt);
        Assert.Equal(2, back.Data.Changes.Count);
        Assert.Equal("ENBR3", back.Data.Changes[0].Old?.GetString());
        Assert.Equal("ENBR3F", back.Data.Changes[0].New?.GetString());
        Assert.Equal(ResolutionOutcome.Resolved, back.Data.Changes[0].Outcome);
        Assert.Equal("inoa", back.Data.Changes[0].WinningSourceId);
        Assert.Null(back.Data.Changes[1].Old);
        Assert.Null(back.Data.Changes[1].New);
        Assert.Equal(ResolutionOutcome.Held, back.Data.Changes[1].Outcome);
    }

    [Fact]
    public void Round_trips_raw_received_with_payload_and_claim_check()
    {
        var payload = new byte[] { 1, 2, 3, 255 };
        var withPayload = new EventEnvelope<RawReceived>(
            "evt-raw",
            EventTypes.RawReceived,
            1,
            "inoa:batch-9",
            new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero),
            "batch-9",
            "evt-prev",
            new RawReceived("inoa", "batch-9", "json", "abc", payload, null));

        var back = RoundTrip(withPayload);
        Assert.Equal(payload, back.Data.Payload);
        Assert.Null(back.Data.ClaimCheckUri);
        Assert.Equal("evt-prev", back.CausationId);

        var withUri = withPayload with
        {
            Data = withPayload.Data with { Payload = null, ClaimCheckUri = "s3://landing/batch-9" },
        };
        var stored = RoundTrip(withUri);
        Assert.Null(stored.Data.Payload);
        Assert.Equal("s3://landing/batch-9", stored.Data.ClaimCheckUri);
    }

    [Fact]
    public void Round_trips_raw_stored()
    {
        var envelope = new EventEnvelope<RawStored>(
            "evt-stored",
            EventTypes.RawStored,
            1,
            "inoa:batch-9",
            new DateTimeOffset(2026, 12, 7, 12, 1, 0, TimeSpan.Zero),
            "batch-9",
            "evt-raw",
            new RawStored("inoa", "batch-9", "s3://landing/batch-9", "abc", 4096, "json"));

        var back = RoundTrip(envelope);

        Assert.Equal("s3://landing/batch-9", back.Data.ObjectUri);
        Assert.Equal(4096, back.Data.Size);
        Assert.Equal("json", back.Data.Format);
    }

    [Fact]
    public void Round_trips_instrument_candidate()
    {
        using var isin = JsonDocument.Parse("\"BRENERACNOR1\"");
        var observedAt = new DateTimeOffset(2026, 12, 6, 15, 30, 0, TimeSpan.Zero);
        var envelope = new EventEnvelope<InstrumentCandidate>(
            "evt-candidate",
            EventTypes.InstrumentCandidate,
            1,
            "TICKER:ENBR3",
            observedAt,
            "batch-2",
            null,
            new InstrumentCandidate(
                null,
                "inoa",
                observedAt,
                0.97,
                [
                    new CandidateClaim(
                        "identifiers.ISIN",
                        isin.RootElement.Clone(),
                        new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
                        0.9),
                ],
                [
                    new CandidateIdentifier("TICKER", "ENBR3", "inoa"),
                    new CandidateIdentifier("ISIN", "BRENERACNOR1", null),
                ]));

        var back = RoundTrip(envelope);

        Assert.Null(back.Data.InstrumentId);
        Assert.Equal(0.97, back.Data.MatchScore);
        Assert.Equal(observedAt, back.Data.ObservedAt);
        Assert.Equal("BRENERACNOR1", back.Data.Claims[0].Value.GetString());
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), back.Data.Claims[0].ValidFrom);
        Assert.Equal(0.9, back.Data.Claims[0].Confidence);
        Assert.Equal("ENBR3", back.Data.Identifiers[0].IdValue);
        Assert.Null(back.Data.Identifiers[1].SourceSystem);
    }

    [Fact]
    public void Round_trips_instrument_created_register()
    {
        using var register = JsonDocument.Parse("""{"identifiers":{"TICKER":"ENBR3"},"kind":"Equity"}""");
        var envelope = new EventEnvelope<InstrumentCreated>(
            "evt-created",
            EventTypes.InstrumentCreated,
            1,
            "019b0000-0000-7000-8000-000000000001",
            new DateTimeOffset(2026, 12, 7, 3, 0, 0, TimeSpan.Zero),
            "batch-1",
            "evt-candidate",
            new InstrumentCreated(
                "019b0000-0000-7000-8000-000000000001",
                1,
                register.RootElement.Clone()));

        var back = RoundTrip(envelope);

        Assert.Equal(1, back.Data.Version);
        Assert.Equal("ENBR3", back.Data.Register.GetProperty("identifiers").GetProperty("TICKER").GetString());
        Assert.Equal("Equity", back.Data.Register.GetProperty("kind").GetString());
    }

    [Fact]
    public void Round_trips_status_changed_date_only()
    {
        var envelope = new EventEnvelope<InstrumentStatusChanged>(
            "evt-status",
            EventTypes.InstrumentStatusChanged,
            1,
            "019b0000-0000-7000-8000-000000000001",
            new DateTimeOffset(2026, 12, 7, 3, 0, 0, TimeSpan.Zero),
            null,
            null,
            new InstrumentStatusChanged(
                "019b0000-0000-7000-8000-000000000001",
                "Pending",
                "Active",
                new DateOnly(2026, 12, 7)));

        var json = JsonSerializer.Serialize(envelope, Json);
        var back = JsonSerializer.Deserialize<EventEnvelope<InstrumentStatusChanged>>(json, Json);

        Assert.NotNull(back);
        Assert.Contains("\"ValidFrom\":\"2026-12-07\"", json, StringComparison.Ordinal);
        Assert.Equal("Pending", back.Data.From);
        Assert.Equal("Active", back.Data.To);
        Assert.Equal(new DateOnly(2026, 12, 7), back.Data.ValidFrom);
        Assert.Null(back.CorrelationId);
    }

    [Fact]
    public void Round_trips_dq_conflict_and_resolution()
    {
        using var left = JsonDocument.Parse("100.5");
        using var right = JsonDocument.Parse("100.5001");
        var conflict = new EventEnvelope<DqConflictDetected>(
            "evt-dq",
            EventTypes.DqConflictDetected,
            1,
            "019b0000-0000-7000-8000-000000000002",
            new DateTimeOffset(2026, 12, 7, 4, 0, 0, TimeSpan.Zero),
            "batch-3",
            null,
            new DqConflictDetected(
                "019b0000-0000-7000-8000-000000000002",
                "fixedIncome.fixedRate",
                [
                    new DisputedClaim("claim-a", "inoa", left.RootElement.Clone()),
                    new DisputedClaim("claim-b", "manual", right.RootElement.Clone()),
                ],
                "tolerance",
                DqCategory.Field));

        var back = RoundTrip(conflict);
        Assert.Equal(2, back.Data.Claims.Count);
        Assert.Equal(100.5m, back.Data.Claims[0].Value.GetDecimal());
        Assert.Equal("manual", back.Data.Claims[1].SourceId);
        Assert.Equal("tolerance", back.Data.Reason);
        Assert.Equal(DqCategory.Field, back.Data.Category);
        Assert.Null(back.Data.Criticality);
        Assert.Null(back.Data.InstrumentKind);

        var resolved = new EventEnvelope<DqResolved>(
            "evt-dq-ok",
            EventTypes.DqResolved,
            1,
            conflict.Subject,
            conflict.OccurredAt,
            conflict.CorrelationId,
            conflict.EventId,
            new DqResolved(conflict.Subject, "fixedIncome.fixedRate", "accept", "claim-a", "ops", DqCategory.Field));

        var done = RoundTrip(resolved);
        Assert.Equal("accept", done.Data.Decision);
        Assert.Equal("claim-a", done.Data.WinningClaimId);
        Assert.Equal("ops", done.Data.DecidedBy);
        Assert.Equal(conflict.EventId, done.CausationId);
        Assert.Equal(DqCategory.Field, done.Data.Category);
        Assert.Null(done.Data.Value);
        Assert.Null(done.Data.ValidTo);
    }

    [Fact]
    public void Conflict_json_without_category_is_rejected()
    {
        const string json =
            """{"InstrumentId":"instr-1","Path":"name","Claims":[],"Reason":"divergência"}""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DqConflictDetected>(json, Json));
    }

    [Fact]
    public void Resolution_json_without_category_is_rejected()
    {
        const string json =
            """{"InstrumentId":"instr-1","Path":"name","Decision":"accept","WinningClaimId":"claim-a","DecidedBy":"ops"}""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DqResolved>(json, Json));
    }

    private static T RoundTrip<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, Json);
        var back = JsonSerializer.Deserialize<T>(json, Json);
        Assert.NotNull(back);
        Assert.Equal(json, JsonSerializer.Serialize(back, Json));
        return back;
    }
}
