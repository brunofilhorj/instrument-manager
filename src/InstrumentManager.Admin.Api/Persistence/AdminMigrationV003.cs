namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// Diário de eventos (decisão 25 do design da Fase 1): cada envelope consumido dos tópicos <c>im.*</c> vira uma
/// linha, deduplicada pelo <c>event_id</c>. A tela Eventos lê esta tabela junto com a <c>registry_audit</c>.
/// </summary>
public static class AdminMigrationV003
{
    public const int Version = 3;

    public const string Name = "admin_event_log";

    public static string Up { get; } =
        """
        CREATE TABLE admin_event_log (
            event_id text PRIMARY KEY,
            topic text NOT NULL,
            type text NOT NULL,
            subject text NOT NULL,
            occurred_at timestamptz NOT NULL,
            correlation_id text NULL,
            causation_id text NULL,
            payload jsonb NOT NULL,
            recorded_at timestamptz NOT NULL,
            CONSTRAINT ck_admin_event_log_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_admin_event_log_type CHECK (length(btrim(type)) > 0)
        );

        -- A tela lê da mais recente para a mais antiga; a limpeza por retenção também varre por data.
        CREATE INDEX ix_admin_event_log_occurred ON admin_event_log (occurred_at DESC, event_id DESC);

        CREATE INDEX ix_registry_audit_recorded ON registry_audit (recorded_at DESC, audit_id DESC);
        """;
}
