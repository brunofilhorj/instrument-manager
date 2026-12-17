namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// Outbox própria do Admin.Api, na forma da outbox do Master: a ativação de uma versão grava o evento na mesma
/// transação, e o <see cref="Outbox.OutboxDispatcher"/> publica no <c>im.admin.v1</c> depois. O prefixo
/// <c>admin_</c> evita colidir com a <c>outbox</c> do Master quando os dois usam o mesmo banco (compose).
/// </summary>
public static class AdminMigrationV002
{
    public const int Version = 2;

    public const string Name = "admin_outbox";

    public static string Up { get; } =
        """
        CREATE TABLE admin_outbox (
            event_id text PRIMARY KEY,
            type text NOT NULL,
            schema_version integer NOT NULL,
            subject text NOT NULL,
            occurred_at timestamptz NOT NULL,
            correlation_id text NULL,
            causation_id text NULL,
            payload jsonb NOT NULL,
            published_at timestamptz NULL,
            CONSTRAINT ck_admin_outbox_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_admin_outbox_type CHECK (length(btrim(type)) > 0),
            CONSTRAINT ck_admin_outbox_schema_version CHECK (schema_version > 0),
            CONSTRAINT ck_admin_outbox_subject CHECK (length(btrim(subject)) > 0),
            CONSTRAINT ck_admin_outbox_payload CHECK (jsonb_typeof(payload) = 'object')
        );

        CREATE INDEX ix_admin_outbox_unpublished
            ON admin_outbox (occurred_at)
            WHERE published_at IS NULL;
        """;
}
