using InstrumentManager.Auth;
using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Notifications;
using InstrumentManager.Quality.Sla;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Quality;

/// <summary>
/// T-24: issue parada escala pelas etapas do SLA, cada uma notifica, e fonte atrasada abre issue de frescor.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class QualitySlaTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset MondayMorning = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    private string _connectionString = null!;
    private AdjustableTime _clock = null!;
    private QualityApiFactory _api = null!;
    private HttpClient _client = null!;
    private HttpClient _approver = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _clock = new AdjustableTime(MondayMorning);
        _api = new QualityApiFactory(_connectionString, _clock);
        _client = _api.CreateClient();
        _approver = _api.CreateClientFor("approver");
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _approver.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Idle_critical_issue_escalates_and_each_stage_notifies_the_expected_recipients()
    {
        var instrumentId = NewInstrument();
        await Handler.HandleAsync(
            Conflict("evt-sla", instrumentId, "fixedIncome.indexRate"),
            CancellationToken.None);
        var listed = (await GetAsync($"/issues?instrumentId={instrumentId}"))[0];
        var issueId = listed.GetProperty("issueId").GetGuid();
        Assert.Equal("CDB900SLA", listed.GetProperty("instrumentName").GetString());

        await Job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(0, (await NotificationsAsync()).GetArrayLength());
        Assert.Null((await GetAsync($"/issues/{issueId}")).GetProperty("issue").GetProperty("slaStage").GetString());

        _clock.UtcNow = MondayMorning.AddHours(2);
        await Job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(["Conflito em fixedIncome.indexRate de CDB900SLA: prazo de aviso do SLA atingido."], Subjects(await NotificationsAsync()));
        Assert.Equal(0, (await ApproverNotificationsAsync()).GetArrayLength());
        Assert.Equal("Warning", await StageAsync(issueId));

        await PostAsync($"/issues/{issueId}/assign", new { assignee = "curator" });

        _clock.UtcNow = MondayMorning.AddHours(4);
        await Job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(
            [
                "Conflito em fixedIncome.indexRate de CDB900SLA: prazo de aviso do SLA atingido.",
                "Conflito em fixedIncome.indexRate de CDB900SLA: prazo do responsável atingido; a issue precisa de dono.",
            ],
            Subjects(await NotificationsAsync()).Order());
        Assert.Equal(["Conflito em fixedIncome.indexRate de CDB900SLA: prazo do responsável atingido; a issue precisa de dono."], Subjects(await ApproverNotificationsAsync()));
        Assert.Equal("Owner", await StageAsync(issueId));

        _clock.UtcNow = MondayMorning.AddDays(1);
        await Job.RunOnceAsync(CancellationToken.None);
        await Job.RunOnceAsync(CancellationToken.None);

        var curator = Subjects(await NotificationsAsync());
        var approver = Subjects(await ApproverNotificationsAsync());
        Assert.Equal(
            [
                "Conflito em fixedIncome.indexRate de CDB900SLA: prazo de alerta do SLA atingido.",
                "Conflito em fixedIncome.indexRate de CDB900SLA: prazo de aviso do SLA atingido.",
                "Conflito em fixedIncome.indexRate de CDB900SLA: prazo do responsável atingido; a issue precisa de dono.",
            ],
            curator.Order());
        Assert.Equal(
            [
                "Conflito em fixedIncome.indexRate de CDB900SLA: prazo de alerta do SLA atingido.",
                "Conflito em fixedIncome.indexRate de CDB900SLA: prazo do responsável atingido; a issue precisa de dono.",
            ],
            approver.Order());
        Assert.Equal("Alert", await StageAsync(issueId));
        Assert.Equal(["Opened", "Escalated", "Assigned", "Escalated", "Escalated"], Actions(await GetAsync($"/issues/{issueId}")));
    }

    [Fact]
    public async Task Late_job_notifies_every_stage_skipped()
    {
        var instrumentId = NewInstrument();
        await Handler.HandleAsync(
            Conflict("evt-skip", instrumentId, "name"),
            CancellationToken.None);
        var issueId = (await GetAsync($"/issues?instrumentId={instrumentId}"))[0].GetProperty("issueId").GetGuid();

        _clock.UtcNow = MondayMorning.AddDays(1);
        await Job.RunOnceAsync(CancellationToken.None);

        Assert.Equal("Alert", await StageAsync(issueId));
        Assert.Equal(3, (await NotificationsAsync()).GetArrayLength());
        Assert.Equal(2, (await ApproverNotificationsAsync()).GetArrayLength());
    }

    [Fact]
    public async Task Source_past_the_freshness_sla_opens_one_issue()
    {
        await EnsureRawBatchesAsync();
        await InsertBatchAsync(KnownSources.Inoa, MondayMorning);

        _clock.UtcNow = MondayMorning.AddHours(26);
        await Job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(0, (await GetAsync("/issues?category=SourceFreshness")).GetArrayLength());

        _clock.UtcNow = MondayMorning.AddHours(26).AddTicks(1);
        await Job.RunOnceAsync(CancellationToken.None);
        await Job.RunOnceAsync(CancellationToken.None);

        var issues = await GetAsync("/issues?category=SourceFreshness");
        Assert.Equal(1, issues.GetArrayLength());
        Assert.Equal(KnownSources.Inoa, issues[0].GetProperty("instrumentId").GetString());
        Assert.Equal(SlaJob.FreshnessPath, issues[0].GetProperty("path").GetString());
        Assert.Equal("Open", issues[0].GetProperty("status").GetString());
        Assert.Equal(0, (await GetAsync($"/issues?category=SourceFreshness&instrumentId={KnownSources.Nelogica}")).GetArrayLength());
    }

    [Fact]
    public async Task Open_freshness_issue_follows_the_last_file()
    {
        await EnsureRawBatchesAsync();
        _clock.UtcNow = MondayMorning;
        await Job.RunOnceAsync(CancellationToken.None);
        var opened = (await GetAsync("/issues?category=SourceFreshness"))[0];

        await InsertBatchAsync(KnownSources.Inoa, MondayMorning);
        _clock.UtcNow = MondayMorning.AddHours(27);
        await Job.RunOnceAsync(CancellationToken.None);

        var issues = await GetAsync("/issues?category=SourceFreshness");
        Assert.Equal(1, issues.GetArrayLength());
        Assert.Equal(opened.GetProperty("issueId").GetString(), issues[0].GetProperty("issueId").GetString());
        Assert.StartsWith("Nenhum arquivo da fonte inoa", opened.GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("O último arquivo da fonte inoa", issues[0].GetProperty("reason").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dismissed_delay_only_comes_back_after_another_file()
    {
        await EnsureRawBatchesAsync();
        await InsertBatchAsync(KnownSources.Inoa, MondayMorning);
        await RunAtAsync(MondayMorning.AddHours(27));
        await DismissOpenFreshnessAsync();

        await RunAtAsync(MondayMorning.AddHours(50));
        Assert.Equal(0, await OpenFreshnessCountAsync());

        // Voltou a enviar na quarta e parou de novo.
        await InsertBatchAsync(KnownSources.Inoa, MondayMorning.AddHours(51));
        await RunAtAsync(MondayMorning.AddHours(52));
        Assert.Equal(0, await OpenFreshnessCountAsync());
        await RunAtAsync(MondayMorning.AddHours(78));
        Assert.Equal(1, await OpenFreshnessCountAsync());
    }

    [Fact]
    public async Task Dismissing_after_the_source_returns_does_not_hide_the_next_delay()
    {
        await EnsureRawBatchesAsync();
        await InsertBatchAsync(KnownSources.Inoa, MondayMorning);
        await RunAtAsync(MondayMorning.AddHours(27));
        await InsertBatchAsync(KnownSources.Inoa, MondayMorning.AddHours(28));
        _clock.UtcNow = MondayMorning.AddHours(29);
        await DismissOpenFreshnessAsync();

        await RunAtAsync(MondayMorning.AddHours(55));

        Assert.Equal(1, await OpenFreshnessCountAsync());
    }

    private async Task RunAtAsync(DateTimeOffset now)
    {
        _clock.UtcNow = now;
        await Job.RunOnceAsync(CancellationToken.None);
    }

    private async Task DismissOpenFreshnessAsync()
    {
        var issue = Assert.Single((await GetAsync("/issues?category=SourceFreshness")).EnumerateArray(), IsOpen);
        var id = issue.GetProperty("issueId").GetGuid();
        using var assigned = await _client.PostAsJsonAsync($"/issues/{id}/assign", new { assignee = LocalUsers.Curator });
        assigned.EnsureSuccessStatusCode();
        using var dismissed = await _client.PostAsync($"/issues/{id}/dismiss", null);
        dismissed.EnsureSuccessStatusCode();
    }

    private async Task<int> OpenFreshnessCountAsync() =>
        (await GetAsync("/issues?category=SourceFreshness")).EnumerateArray().Count(IsOpen);

    private static bool IsOpen(JsonElement issue) => issue.GetProperty("status").GetString() is "Open" or "Assigned";

    [Theory]
    [InlineData("1.02:00:00", "26 horas")]
    [InlineData("01:00:00", "1 hora")]
    [InlineData("01:30:00", "1 hora e 30 minutos")]
    [InlineData("00:45:00", "45 minutos")]
    public void Freshness_reason_uses_brasilia_time_and_spells_the_limit(string sla, string limit)
    {
        var lastFile = new DateTimeOffset(2026, 12, 26, 2, 31, 28, TimeSpan.Zero);

        Assert.Equal(
            $"O último arquivo da fonte inoa foi recebido em 25/12/2026 às 23:31 (horário de Brasília). O prazo é de até {limit} sem arquivo novo, sem contar sábado e domingo.",
            FreshnessReason.Describe("inoa", lastFile, TimeSpan.Parse(sla, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task Metrics_count_issues_by_stage_delayed_sources_lag_and_open_conflicts()
    {
        using var capture = new SlaMetricCapture();
        await EnsureRawBatchesAsync();
        await InsertBatchAsync(KnownSources.Inoa, MondayMorning);
        var instrumentId = NewInstrument();
        await Handler.HandleAsync(
            Conflict("evt-metric", instrumentId, "name"),
            CancellationToken.None);

        _clock.UtcNow = MondayMorning.AddHours(2);
        await Job.RunOnceAsync(CancellationToken.None);
        capture.Collect();

        Assert.Equal(1, capture.IssuesAt("Warning"));
        Assert.Equal(0, capture.Delayed(KnownSources.Inoa));
        Assert.Equal(TimeSpan.FromHours(2).TotalSeconds, capture.LagSeconds(KnownSources.Inoa));
        Assert.Null(capture.LagSecondsOrNull(KnownSources.Nelogica));
        Assert.Equal(1, capture.OpenConflicts("Critical"));
        Assert.Equal(0, capture.OpenConflicts("Normal"));
    }

    private DqEventHandler Handler => _api.Services.GetRequiredService<DqEventHandler>();

    private SlaJob Job => _api.Services.GetRequiredService<SlaJob>();

    private async Task EnsureRawBatchesAsync()
    {
        await LandingSchema.ApplyAsync(_connectionString);
    }

    private async Task InsertBatchAsync(string sourceId, DateTimeOffset recordedAt)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO raw_batches (
                batch_id, source_id, format, content_hash, object_uri, size_bytes, recorded_at)
            VALUES (
                @batchId, @sourceId, 'json', @hash, @uri, 1, @recordedAt)
            """,
            connection);
        command.Parameters.AddWithValue("batchId", "batch-" + Guid.CreateVersion7().ToString("n"));
        command.Parameters.AddWithValue("sourceId", sourceId);
        command.Parameters.AddWithValue("hash", new string('a', 64));
        command.Parameters.AddWithValue("uri", "file://batch");
        command.Parameters.AddWithValue("recordedAt", recordedAt);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> StageAsync(Guid issueId) =>
        (await GetAsync($"/issues/{issueId}")).GetProperty("issue").GetProperty("slaStage").GetString();

    private Task<JsonElement> NotificationsAsync() => GetAsync("/notifications");

    private async Task<JsonElement> ApproverNotificationsAsync()
    {
        using var response = await _approver.GetAsync("/notifications");
        response.EnsureSuccessStatusCode();
        return Json(await response.Content.ReadAsStringAsync());
    }

    private static EventEnvelope<object> Conflict(string eventId, string instrumentId, string path) =>
        new(
            eventId,
            EventTypes.DqConflictDetected,
            1,
            instrumentId,
            MondayMorning,
            "corr-" + eventId,
            null,
            new DqConflictDetected(
                instrumentId,
                path,
                [new DisputedClaim("a", "inoa", Json("\"110%\"")), new DisputedClaim("b", "other", Json("\"112%\""))],
                "Conflito.",
                DqCategory.Field,
                Criticality.Critical,
                "Cdb",
                "CDB900SLA"));

    private static string NewInstrument() => "inst-" + Guid.CreateVersion7().ToString("n");

    private async Task<JsonElement> PostAsync(string path, object body)
    {
        using var response = await _client.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return Json(await response.Content.ReadAsStringAsync());
    }

    private async Task<JsonElement> GetAsync(string path)
    {
        using var response = await _client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return Json(await response.Content.ReadAsStringAsync());
    }

    private static IEnumerable<string?> Actions(JsonElement detail) =>
        detail.GetProperty("events").EnumerateArray().Select(item => item.GetProperty("action").GetString());

    private static IEnumerable<string?> Subjects(JsonElement notifications) =>
        notifications.EnumerateArray().Select(item => item.GetProperty("subject").GetString());

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed class AdjustableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class SlaMetricCapture : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly Dictionary<string, long> _issues = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _delayed = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _lag = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _conflicts = new(StringComparer.Ordinal);

        public SlaMetricCapture()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == QualitySlaMetrics.MeterName)
                    listener.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            {
                if (instrument.Name == "quality.issues.sla")
                    _issues[Tag(tags, "sla.stage")] = measurement;
                if (instrument.Name == "quality.sources.delayed")
                    _delayed[Tag(tags, "source.id")] = measurement;
                if (instrument.Name == "quality.conflicts.open")
                    _conflicts[Tag(tags, "criticality")] = measurement;
            });
            _listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
            {
                if (instrument.Name == "quality.sources.lag")
                    _lag[Tag(tags, "source.id")] = measurement;
            });
            _listener.Start();
        }

        public long IssuesAt(string stage) => _issues.GetValueOrDefault(stage);

        public long Delayed(string sourceId) => _delayed.GetValueOrDefault(sourceId);

        public double LagSeconds(string sourceId) => _lag[sourceId];

        public double? LagSecondsOrNull(string sourceId) => _lag.TryGetValue(sourceId, out var lag) ? lag : null;

        public long OpenConflicts(string criticality) => _conflicts.GetValueOrDefault(criticality);

        public void Collect() => _listener.RecordObservableInstruments();

        public void Dispose() => _listener.Dispose();

        private static string Tag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string name)
        {
            foreach (var tag in tags)
            {
                if (tag.Key == name)
                    return tag.Value?.ToString() ?? "";
            }

            return "";
        }
    }
}
