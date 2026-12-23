namespace InstrumentManager.Enrichment.Persistence;

/// <summary>Items with their state and history, what the Query API reads, and the outbox.</summary>
public static class EnrichmentMigrationV001
{
    public const int Version = 1;

    public const string Name = "enrichment";

    public static string Up { get; } =
        """
        CREATE TABLE enrichment_item (
            item_id uuid PRIMARY KEY,
            source_id text NOT NULL,
            type text NOT NULL,
            item_key text NOT NULL,
            schema_version integer NOT NULL,
            operation text NOT NULL,
            mode text NOT NULL,
            item_references jsonb NOT NULL,
            payload jsonb NULL,
            content_hash text NOT NULL,
            observed_at timestamptz NOT NULL,
            state text NOT NULL,
            validity text NOT NULL,
            -- What an Active source would get. Only differs from the state in Shadow.
            expected_action text NOT NULL,
            reasons text[] NOT NULL,
            approval text NOT NULL,
            policy_version integer NULL,
            -- Grows with each item applied to the key.
            version bigint NULL,
            decided_by text NULL,
            decided_at timestamptz NULL,
            batch_id text NULL,
            cause_event_id text NOT NULL,
            trace_parent text NULL,
            received_at timestamptz NOT NULL,
            updated_at timestamptz NOT NULL,
            CONSTRAINT ck_enrichment_item_key CHECK (
                length(btrim(source_id)) > 0 AND length(btrim(type)) > 0 AND length(btrim(item_key)) > 0),
            CONSTRAINT ck_enrichment_item_operation CHECK (operation IN ('Upsert', 'Close')),
            CONSTRAINT ck_enrichment_item_mode CHECK (mode IN ('Active', 'Shadow')),
            CONSTRAINT ck_enrichment_item_references CHECK (jsonb_typeof(item_references) = 'array'),
            CONSTRAINT ck_enrichment_item_state CHECK (state IN (
                'Received', 'PendingApproval', 'Applied', 'Rejected', 'Declined', 'Superseded', 'ShadowRecorded')),
            CONSTRAINT ck_enrichment_item_validity CHECK (validity IN ('Valid', 'Suspect', 'Invalid')),
            CONSTRAINT ck_enrichment_item_version CHECK ((version IS NOT NULL) = (state = 'Applied'))
        );

        CREATE INDEX ix_enrichment_item_key
            ON enrichment_item (source_id, type, item_key, state, observed_at DESC);

        -- Only one item of a key waits for approval at a time.
        CREATE UNIQUE INDEX ux_enrichment_item_pending
            ON enrichment_item (source_id, type, item_key)
            WHERE state = 'PendingApproval';

        CREATE UNIQUE INDEX ux_enrichment_item_version
            ON enrichment_item (source_id, type, item_key, version)
            WHERE version IS NOT NULL;

        -- Current content of each source, one row per instrument of the item. Read by the Query API.
        CREATE TABLE enrichment_read (
            instrument_id text NOT NULL,
            type text NOT NULL,
            source_id text NOT NULL,
            item_key text NOT NULL,
            item_id uuid NOT NULL,
            schema_version integer NOT NULL,
            payload jsonb NOT NULL,
            observed_at timestamptz NOT NULL,
            version bigint NOT NULL,
            updated_at timestamptz NOT NULL,
            PRIMARY KEY (instrument_id, type, source_id, item_key)
        );

        CREATE INDEX ix_enrichment_read_item ON enrichment_read (source_id, type, item_key);

        CREATE TABLE enrichment_consumed_event (
            event_id text PRIMARY KEY,
            consumed_at timestamptz NOT NULL,
            CONSTRAINT ck_enrichment_consumed_event_id CHECK (length(btrim(event_id)) > 0)
        );

        CREATE TABLE enrichment_outbox (
            sequence bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            event_id text NOT NULL UNIQUE,
            type text NOT NULL,
            schema_version integer NOT NULL,
            subject text NOT NULL,
            occurred_at timestamptz NOT NULL,
            correlation_id text NULL,
            causation_id text NULL,
            payload jsonb NOT NULL,
            trace_parent text NULL,
            published_at timestamptz NULL,
            CONSTRAINT ck_enrichment_outbox_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_enrichment_outbox_subject CHECK (length(btrim(subject)) > 0),
            CONSTRAINT ck_enrichment_outbox_payload CHECK (jsonb_typeof(payload) = 'object')
        );

        CREATE INDEX ix_enrichment_outbox_unpublished
            ON enrichment_outbox (sequence)
            WHERE published_at IS NULL;
        """;
}
