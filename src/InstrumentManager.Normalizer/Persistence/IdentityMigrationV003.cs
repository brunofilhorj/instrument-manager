namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Outbox do conflito de identidade. O prefixo existe porque o Normalizer e o Master usam o mesmo banco
/// e a migração do Master cria <c>outbox</c> sem <c>IF NOT EXISTS</c>.
/// </summary>
public static class IdentityMigrationV003
{
    public const int Version = 3;

    public const string Name = "normalizer_outbox";

    public static string Up { get; } =
        """
        CREATE TABLE normalizer_outbox (
            event_id text PRIMARY KEY,
            type text NOT NULL,
            schema_version integer NOT NULL,
            subject text NOT NULL,
            occurred_at timestamptz NOT NULL,
            correlation_id text NULL,
            causation_id text NULL,
            payload jsonb NOT NULL,
            published_at timestamptz NULL,
            CONSTRAINT ck_normalizer_outbox_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_normalizer_outbox_type CHECK (length(btrim(type)) > 0),
            CONSTRAINT ck_normalizer_outbox_schema_version CHECK (schema_version > 0),
            CONSTRAINT ck_normalizer_outbox_subject CHECK (length(btrim(subject)) > 0),
            CONSTRAINT ck_normalizer_outbox_payload CHECK (jsonb_typeof(payload) = 'object')
        );

        CREATE INDEX ix_normalizer_outbox_unpublished
            ON normalizer_outbox (occurred_at)
            WHERE published_at IS NULL;
        """;
}
