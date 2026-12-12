namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Schema de escrita do Master: claims imutáveis, histórico resolvido e outbox.
/// <c>instrument</c> e <c>security</c> já nascem na migração de identidade e são as linhas de escrita.
/// </summary>
public static class MasterMigrationV001
{
    public const int Version = 1;

    public const string Name = "master_write";

    public static string Journal { get; } =
        """
        CREATE TABLE IF NOT EXISTS master_schema_migrations (
            version integer PRIMARY KEY,
            name text NOT NULL,
            applied_at timestamptz NOT NULL DEFAULT now()
        );
        """;

    public static string Up { get; } =
        """
        CREATE TABLE claim (
            claim_id uuid PRIMARY KEY,
            instrument_id uuid NOT NULL REFERENCES instrument (instrument_id),
            path text NOT NULL,
            value jsonb NOT NULL,
            source_id text NOT NULL,
            observed_at timestamptz NOT NULL,
            recorded_at timestamptz NOT NULL,
            confidence double precision NOT NULL,
            valid_from date NULL,
            valid_to date NULL,
            revoked boolean NOT NULL DEFAULT false,
            upstream_origin text NULL,
            CONSTRAINT ck_claim_path CHECK (length(btrim(path)) > 0),
            CONSTRAINT ck_claim_source CHECK (length(btrim(source_id)) > 0),
            CONSTRAINT ck_claim_period CHECK (
                valid_to IS NULL OR valid_from IS NULL OR valid_to >= valid_from),
            CONSTRAINT ck_claim_upstream CHECK (
                upstream_origin IS NULL OR length(btrim(upstream_origin)) > 0)
        );

        CREATE INDEX ix_claim_instrument_path
            ON claim (instrument_id, path);

        -- Claim nunca é sobrescrito. Correção entra como linha nova.
        CREATE FUNCTION reject_claim_mutation()
        RETURNS trigger
        LANGUAGE plpgsql
        AS $$
        BEGIN
            RAISE EXCEPTION 'claim is append-only';
        END;
        $$;

        CREATE TRIGGER trg_claim_append_only
            BEFORE UPDATE OR DELETE ON claim
            FOR EACH ROW
            EXECUTE FUNCTION reject_claim_mutation();

        CREATE TABLE resolved_field (
            instrument_id uuid NOT NULL REFERENCES instrument (instrument_id),
            path text NOT NULL,
            value jsonb NOT NULL,
            winning_claim_id uuid NOT NULL REFERENCES claim (claim_id),
            valid_from date NOT NULL,
            valid_to date NULL,
            recorded_at timestamptz NOT NULL,
            PRIMARY KEY (instrument_id, path, valid_from, recorded_at),
            CONSTRAINT ck_resolved_field_path CHECK (length(btrim(path)) > 0),
            CONSTRAINT ck_resolved_field_period CHECK (valid_to IS NULL OR valid_to >= valid_from)
        );

        -- Um valor vigente por caminho. O histórico fechado permanece nas linhas com valid_to.
        CREATE UNIQUE INDEX ux_resolved_field_open
            ON resolved_field (instrument_id, path)
            WHERE valid_to IS NULL;

        CREATE TABLE outbox (
            event_id text PRIMARY KEY,
            type text NOT NULL,
            schema_version integer NOT NULL,
            subject text NOT NULL,
            occurred_at timestamptz NOT NULL,
            correlation_id text NULL,
            causation_id text NULL,
            payload jsonb NOT NULL,
            published_at timestamptz NULL,
            CONSTRAINT ck_outbox_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_outbox_type CHECK (length(btrim(type)) > 0),
            CONSTRAINT ck_outbox_schema_version CHECK (schema_version > 0),
            CONSTRAINT ck_outbox_subject CHECK (length(btrim(subject)) > 0),
            CONSTRAINT ck_outbox_payload CHECK (jsonb_typeof(payload) = 'object')
        );

        CREATE INDEX ix_outbox_unpublished
            ON outbox (occurred_at)
            WHERE published_at IS NULL;
        """;
}
