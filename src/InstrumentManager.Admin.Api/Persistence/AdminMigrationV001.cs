namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// Schema do Registry: itens (tipo e chave), versões com conteúdo, status, autor, aprovador e vigência,
/// e a trilha de auditoria, ordenada pela identidade (várias linhas da mesma transação têm o mesmo instante). O banco garante o quatro olhos (aprovador diferente do autor) e uma única
/// versão Active por item, mesmo que alguém escreva por fora da API.
/// </summary>
public static class AdminMigrationV001
{
    public const int Version = 1;

    public const string Name = "registry";

    public static string Journal { get; } =
        """
        CREATE TABLE IF NOT EXISTS admin_schema_migrations (
            version integer PRIMARY KEY,
            name text NOT NULL,
            applied_at timestamptz NOT NULL DEFAULT now()
        );
        """;

    public static string Up { get; } =
        """
        CREATE TABLE registry_item (
            item_id uuid PRIMARY KEY,
            kind text NOT NULL,
            key text NOT NULL,
            created_at timestamptz NOT NULL,
            CONSTRAINT uq_registry_item_kind_key UNIQUE (kind, key),
            CONSTRAINT ck_registry_item_kind CHECK (
                kind IN ('SourceProfile', 'FieldPolicySet', 'CurationSla', 'RetentionPolicy')),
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
        """;
}
