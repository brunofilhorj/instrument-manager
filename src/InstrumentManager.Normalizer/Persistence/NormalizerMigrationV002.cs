namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Inbox de <c>instrument.candidate</c> entre o Normalizer e o Master
/// (ADR "Candidate por inbox no PostgreSQL na Fase 0"). O Normalizer grava; o Master lê e marca.
/// </summary>
public static class NormalizerMigrationV002
{
    public const int Version = 2;

    public const string Name = "candidate_inbox";

    public static string Up { get; } =
        """
        CREATE TABLE candidate_inbox (
            event_id text PRIMARY KEY,
            correlation_id text NULL,
            subject text NOT NULL,
            envelope jsonb NOT NULL,
            enqueued_at timestamptz NOT NULL,
            processed_at timestamptz NULL,
            CONSTRAINT ck_candidate_inbox_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_candidate_inbox_subject CHECK (length(btrim(subject)) > 0)
        );

        -- O Master só varre o que falta aplicar.
        CREATE INDEX ix_candidate_inbox_pending
            ON candidate_inbox (enqueued_at)
            WHERE processed_at IS NULL;

        -- A limpeza por retenção só varre o que já foi aplicado.
        CREATE INDEX ix_candidate_inbox_processed
            ON candidate_inbox (processed_at)
            WHERE processed_at IS NOT NULL;
        """;
}
