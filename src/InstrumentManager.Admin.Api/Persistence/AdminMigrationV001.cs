namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// Schema do Registry: itens (tipo e chave), versões com conteúdo, status, autor, aprovador e vigência,
/// e a trilha de auditoria, ordenada pela identidade (várias linhas da mesma transação têm o mesmo instante). O banco garante o quatro olhos (aprovador diferente do autor) e uma única
/// versão Active por item, mesmo que alguém escreva por fora da API. Inclui a outbox própria, com o prefixo
/// <c>admin_</c> para não colidir com a do Master no mesmo banco, e o diário de eventos lido pela tela Eventos.
/// </summary>
public static class AdminMigrationV001
{
    public const int Version = 1;

    public const string Name = "registry";

    public static string Up { get; } =
        """
        CREATE TABLE registry_item (
            item_id uuid PRIMARY KEY,
            kind text NOT NULL,
            key text NOT NULL,
            created_at timestamptz NOT NULL,
            CONSTRAINT uq_registry_item_kind_key UNIQUE (kind, key),
            CONSTRAINT ck_registry_item_kind CHECK (
                kind IN (
                    'SourceProfile', 'FieldPolicySet', 'CurationSla', 'RetentionPolicy',
                    'EnrichmentType', 'EnrichmentPolicy')),
            CONSTRAINT ck_registry_item_key CHECK (length(btrim(key)) > 0)
        );

        CREATE TABLE registry_version (
            version_id uuid PRIMARY KEY,
            item_id uuid NOT NULL REFERENCES registry_item (item_id),
            version integer NOT NULL,
            content jsonb NOT NULL,
            status text NOT NULL,
            author text NOT NULL,
            reason text NOT NULL,
            approver text NULL,
            review_reason text NULL,
            effective_from timestamptz NULL,
            created_at timestamptz NOT NULL,
            reviewed_at timestamptz NULL,
            activated_at timestamptz NULL,
            superseded_at timestamptz NULL,
            CONSTRAINT uq_registry_version_item_version UNIQUE (item_id, version),
            CONSTRAINT ck_registry_version_number CHECK (version > 0),
            CONSTRAINT ck_registry_version_status CHECK (
                status IN ('Draft', 'PendingApproval', 'Approved', 'Active', 'Superseded', 'Rejected')),
            CONSTRAINT ck_registry_version_author CHECK (length(btrim(author)) > 0),
            CONSTRAINT ck_registry_version_reason CHECK (length(btrim(reason)) > 0),
            CONSTRAINT ck_registry_version_approver CHECK (
                approver IS NULL OR length(btrim(approver)) > 0),
            CONSTRAINT ck_registry_version_four_eyes CHECK (
                approver IS NULL OR lower(btrim(approver)) <> lower(btrim(author))),
            CONSTRAINT ck_registry_version_reviewed CHECK (
                status NOT IN ('Approved', 'Rejected') OR approver IS NOT NULL)
        );

        CREATE UNIQUE INDEX ux_registry_version_single_active
            ON registry_version (item_id)
            WHERE status = 'Active';

        CREATE TABLE registry_audit (
            audit_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            item_id uuid NOT NULL REFERENCES registry_item (item_id),
            version_id uuid NOT NULL REFERENCES registry_version (version_id),
            action text NOT NULL,
            actor text NOT NULL,
            from_status text NULL,
            to_status text NOT NULL,
            reason text NULL,
            recorded_at timestamptz NOT NULL,
            CONSTRAINT ck_registry_audit_actor CHECK (length(btrim(actor)) > 0)
        );

        CREATE INDEX ix_registry_audit_item ON registry_audit (item_id, audit_id);

        CREATE INDEX ix_registry_audit_recorded ON registry_audit (recorded_at DESC, audit_id DESC);

        -- A ativação de uma versão grava o evento na mesma transação; o OutboxDispatcher publica depois.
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

        -- Cada envelope consumido dos tópicos im.* vira uma linha, deduplicada pelo event_id.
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
        """;
}
