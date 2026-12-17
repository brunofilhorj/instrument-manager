using System.Text.Json;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Persistência dos recálculos por política em <c>field_policy_recalculation</c>: o pedido de cada versão,
/// o cursor por instrumento que torna o recálculo retomável e a conclusão.
/// </summary>
public sealed class FieldPolicyRecalculationStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    /// <summary>
    /// Pede o recálculo da versão, se ela é mais nova que todas já pedidas. A base de comparação é a do recálculo
    /// em andamento (que passa a <c>Superseded</c>), senão a última política aplicada por inteiro, senão o padrão
    /// do código, com que o Master resolvia antes do Registry. Devolve se a versão foi pedida agora.
    /// </summary>
    public async Task<bool> RequestAsync(int version, FieldPolicySet policy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await LockAsync(connection, transaction, cancellationToken);
        if (await HasVersionFromAsync(connection, transaction, version, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return false;
        }

        var baseline = await BaselineAsync(connection, transaction, cancellationToken);
        await SupersedeRunningAsync(connection, transaction, cancellationToken);
        await InsertAsync(connection, transaction, version, policy, baseline, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>O recálculo em andamento, com os alvos já calculados entre a base e a política dele.</summary>
    public async Task<FieldPolicyRecalculation?> RunningAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT policy_version, policy::text, baseline::text, last_instrument_id
            FROM field_policy_recalculation
            WHERE status = 'Running'
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        var policy = Parse(reader.GetString(1));
        var baseline = Parse(reader.GetString(2));
        return new FieldPolicyRecalculation(
            reader.GetInt32(0),
            policy,
            FieldPolicyDiff.Between(baseline, policy),
            reader.IsDBNull(3) ? null : reader.GetGuid(3));
    }

    /// <summary>
    /// Os próximos instrumentos, depois do cursor, das classes do recálculo que têm claim em algum caminho
    /// afetado. A ordem é a do <c>instrument_id</c>, para retomar de onde parou.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> NextInstrumentsAsync(
        FieldPolicyRecalculation recalculation,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recalculation);
        var allPaths = recalculation.Targets.Where(target => target.AllPaths).Select(target => target.Kind.ToString()).ToArray();
        var somePaths = recalculation.Targets
            .Where(target => !target.AllPaths)
            .SelectMany(target => target.Paths.Select(path => (Kind: target.Kind.ToString(), Path: path)))
            .ToArray();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT i.instrument_id
            FROM instrument i
            WHERE i.instrument_id > @after
              AND EXISTS (
                  SELECT 1
                  FROM claim c
                  WHERE c.instrument_id = i.instrument_id
                    AND (i.kind = ANY(@all_path_kinds)
                         OR (i.kind, c.path) IN (SELECT * FROM unnest(@kinds, @paths) AS target(kind, path))))
            ORDER BY i.instrument_id
            LIMIT @limit
            """,
            connection);
        command.Parameters.AddWithValue("after", recalculation.LastInstrumentId ?? Guid.Empty);
        command.Parameters.Add(new NpgsqlParameter("all_path_kinds", allPaths));
        command.Parameters.Add(new NpgsqlParameter("kinds", somePaths.Select(target => target.Kind).ToArray()));
        command.Parameters.Add(new NpgsqlParameter("paths", somePaths.Select(target => target.Path).ToArray()));
        command.Parameters.AddWithValue("limit", limit);

        var instruments = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            instruments.Add(reader.GetGuid(0));

        return instruments;
    }

    /// <summary>Grava o último instrumento recalculado: a retomada começa depois dele.</summary>
    public async Task AdvanceAsync(int version, Guid lastInstrumentId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE field_policy_recalculation
            SET last_instrument_id = @last_instrument_id
            WHERE policy_version = @version AND status = 'Running'
            """,
            connection);
        command.Parameters.AddWithValue("version", version);
        command.Parameters.AddWithValue("last_instrument_id", lastInstrumentId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task CompleteAsync(int version, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE field_policy_recalculation
            SET status = 'Completed', finished_at = @finished_at
            WHERE policy_version = @version AND status = 'Running'
            """,
            connection);
        command.Parameters.AddWithValue("version", version);
        command.Parameters.AddWithValue("finished_at", time.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // Réplicas do Master pedem a mesma versão ao mesmo tempo: o pedido é serializado.
    private static async Task LockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "LOCK TABLE field_policy_recalculation IN SHARE ROW EXCLUSIVE MODE",
            connection,
            transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // Uma réplica que subiu atrás das outras não pode rebaixar o recálculo para uma versão já superada.
    private static async Task<bool> HasVersionFromAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int version,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM field_policy_recalculation WHERE policy_version >= @version)",
            connection,
            transaction);
        command.Parameters.AddWithValue("version", version);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private static async Task<string> BaselineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT baseline_json
            FROM (
                SELECT baseline::text AS baseline_json, 0 AS preference, policy_version
                FROM field_policy_recalculation
                WHERE status = 'Running'
                UNION ALL
                SELECT policy::text, 1, policy_version
                FROM field_policy_recalculation
                WHERE status = 'Completed'
            ) AS candidates
            ORDER BY preference, policy_version DESC
            LIMIT 1
            """,
            connection,
            transaction);
        return await command.ExecuteScalarAsync(cancellationToken) as string
            ?? Serialize(RegistryItems.FieldPolicySet.CodeDefault);
    }

    private async Task SupersedeRunningAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE field_policy_recalculation SET status = 'Superseded', finished_at = @finished_at WHERE status = 'Running'",
            connection,
            transaction);
        command.Parameters.AddWithValue("finished_at", time.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int version,
        FieldPolicySet policy,
        string baseline,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO field_policy_recalculation (policy_version, policy, baseline, status, requested_at)
            VALUES (@version, @policy, @baseline, 'Running', @requested_at)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("version", version);
        command.Parameters.Add(new NpgsqlParameter("policy", NpgsqlDbType.Jsonb) { Value = Serialize(policy) });
        command.Parameters.Add(new NpgsqlParameter("baseline", NpgsqlDbType.Jsonb) { Value = baseline });
        command.Parameters.AddWithValue("requested_at", time.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string Serialize(FieldPolicySet policy) => JsonSerializer.Serialize(policy, RegistryContent.Options);

    private static FieldPolicySet Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return RegistryContent.Parse<FieldPolicySet>(document.RootElement);
    }
}
