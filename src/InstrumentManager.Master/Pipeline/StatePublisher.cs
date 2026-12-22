using System.Data;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Republica o <see cref="InstrumentState"/> atual de cada instrumento publicado, lido do modelo de leitura.
/// Não cria versão nem mexe em <c>resolved_field</c>: só grava na outbox, com <see cref="StateEventId"/>,
/// e a versão que já está lá não é gravada de novo.
/// </summary>
public sealed class StatePublisher(NpgsqlDataSource dataSource, InstrumentStateReader stateReader, TimeProvider time)
{
    public async Task<StatePublishResult> PublishAsync(CancellationToken cancellationToken)
    {
        var instrumentIds = await PublishedInstrumentsAsync(cancellationToken);
        var enqueued = 0;
        foreach (var instrumentId in instrumentIds)
        {
            if (await EnqueueAsync(instrumentId, cancellationToken))
                enqueued++;
        }

        return new StatePublishResult(instrumentIds.Count, enqueued);
    }

    private async Task<IReadOnlyList<Guid>> PublishedInstrumentsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT instrument_id
            FROM instrument_read
            WHERE status <> @pending
            ORDER BY instrument_id
            """);
        command.Parameters.AddWithValue("pending", nameof(InstrumentStatus.Pending));

        var instrumentIds = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            instrumentIds.Add(reader.GetGuid(0));

        return instrumentIds;
    }

    private async Task<bool> EnqueueAsync(Guid instrumentId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // O state é lido em vários SELECTs. Repeatable read garante que cabeçalho, campos e aliases vêm da mesma
        // versão, mesmo com o Master aplicando candidatos ao mesmo tempo.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var state = await stateReader.LoadAsync(connection, transaction, instrumentId, cancellationToken);
        if (state is null or { IsPending: true })
            return false;

        var inserted = await InsertAsync(connection, transaction, instrumentId, state, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    private async Task<bool> InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        InstrumentState state,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO outbox (event_id, type, schema_version, subject, occurred_at, payload, trace_parent)
            VALUES (@event_id, @type, 1, @subject, @occurred_at, @payload, @trace_parent)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("event_id", StateEventId.For(instrumentId, state.Version));
        command.Parameters.AddWithValue("type", EventTypes.InstrumentState);
        command.Parameters.AddWithValue("subject", state.InstrumentId);
        command.Parameters.AddWithValue("occurred_at", time.GetUtcNow());
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(state),
        });
        command.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }
}
