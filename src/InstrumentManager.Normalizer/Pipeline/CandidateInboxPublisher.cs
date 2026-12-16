using System.Text.Json;
using InstrumentManager.Contracts;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Publica <c>instrument.candidate</c> na tabela <c>candidate_inbox</c>, de onde o Master lê em outro processo.
/// Um EventId repetido é ignorado: a entrega é pelo menos uma vez e o Master é idempotente.
/// </summary>
public sealed class CandidateInboxPublisher(NpgsqlDataSource dataSource, TimeProvider time) : ICandidatePublisher
{
    public async Task PublishAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO candidate_inbox (event_id, correlation_id, subject, envelope, enqueued_at)
            VALUES (@event_id, @correlation_id, @subject, @envelope, @enqueued_at)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection);
        command.Parameters.AddWithValue("event_id", candidate.EventId);
        command.Parameters.AddWithValue("correlation_id", (object?)candidate.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue("subject", candidate.Subject);
        command.Parameters.Add(new NpgsqlParameter("envelope", NpgsqlDbType.Jsonb)
        {
            // Mesmas opções padrão da outbox: o Master desserializa o envelope sem configuração extra.
            Value = JsonSerializer.Serialize(candidate),
        });
        command.Parameters.AddWithValue("enqueued_at", time.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
