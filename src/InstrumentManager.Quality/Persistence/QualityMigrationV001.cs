namespace InstrumentManager.Quality.Persistence;

/// <summary>
/// Issues de curadoria, o histórico, o relatório Shadow, as notificações e a outbox do Quality.
/// O prefixo <c>quality_</c> nas tabelas de infra evita colidir com a <c>outbox</c> do Master no mesmo banco.
/// </summary>
public static class QualityMigrationV001
{
    public const int Version = 1;

    public const string Name = "quality";

    public static string Up { get; } =
        """
        CREATE TABLE issue (
            issue_id uuid PRIMARY KEY,
            instrument_id text NOT NULL,
            path text NOT NULL,
            category text NOT NULL,
            status text NOT NULL,
            criticality text NULL,
            instrument_kind text NULL,
            instrument_name text NULL,
            reason text NOT NULL,
            claims jsonb NOT NULL,
            assignee text NULL,
            opened_at timestamptz NOT NULL,
            updated_at timestamptz NOT NULL,
            cause_event_id text NOT NULL,
            correlation_id text NULL,
            decided_by text NULL,
            decision text NULL,
            winning_claim_id text NULL,
            decision_value jsonb NULL,
            valid_to date NULL,
            target_instrument_id text NULL,
            sla_stage text NULL,
            enrichment_item_id text NULL,
            decision_reason text NULL,
            can_create_instrument boolean NOT NULL DEFAULT false,
            -- O que a fonte mandou, em conflito de identidade, para comparar com os instrumentos de claims.
            incoming jsonb NULL,
            -- A linha em quarentena no Normalizer. Muda quando outra linha conflita com o mesmo instrumento.
            quarantine_id text NULL,
            CONSTRAINT ck_issue_instrument CHECK (length(btrim(instrument_id)) > 0),
            CONSTRAINT ck_issue_path CHECK (length(btrim(path)) > 0),
            CONSTRAINT ck_issue_category CHECK (category IN (
                'Field', 'Identity', 'SourceFreshness', 'EnrichmentApproval', 'PendingReference')),
            CONSTRAINT ck_issue_status CHECK (status IN ('Open', 'Assigned', 'Resolved', 'Dismissed')),
            CONSTRAINT ck_issue_criticality CHECK (
                criticality IS NULL OR criticality IN ('Critical', 'Normal', 'Low')),
            CONSTRAINT ck_issue_reason CHECK (length(btrim(reason)) > 0),
            CONSTRAINT ck_issue_claims CHECK (jsonb_typeof(claims) = 'array'),
            CONSTRAINT ck_issue_assignee CHECK (assignee IS NULL OR length(btrim(assignee)) > 0),
            CONSTRAINT ck_issue_cause CHECK (length(btrim(cause_event_id)) > 0),
            CONSTRAINT ck_issue_decided_by CHECK (decided_by IS NULL OR length(btrim(decided_by)) > 0),
            CONSTRAINT ck_issue_decision CHECK (
                decision IS NULL OR decision IN (
                    'ChooseClaim', 'InformValue', 'AssignInstrument', 'CreateInstrument', 'Dismiss', 'Cleared', 'Approve', 'Decline')),
            CONSTRAINT ck_issue_enrichment_item CHECK ((enrichment_item_id IS NOT NULL) = (category = 'EnrichmentApproval')),
            CONSTRAINT ck_issue_quarantine CHECK ((quarantine_id IS NOT NULL) = (category = 'Identity')),
            CONSTRAINT ck_issue_target CHECK (
                target_instrument_id IS NULL OR length(btrim(target_instrument_id)) > 0),
            CONSTRAINT ck_issue_sla_stage CHECK (
                sla_stage IS NULL OR sla_stage IN ('Warning', 'Owner', 'Alert'))
        );

        CREATE UNIQUE INDEX ux_issue_one_open
            ON issue (instrument_id, path)
            WHERE status IN ('Open', 'Assigned');

        CREATE INDEX ix_issue_status ON issue (status, opened_at);

        CREATE TABLE issue_event (
            issue_event_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            issue_id uuid NOT NULL REFERENCES issue (issue_id),
            event_id text NULL,
            action text NOT NULL,
            actor text NOT NULL,
            recorded_at timestamptz NOT NULL,
            CONSTRAINT ck_issue_event_action CHECK (
                action IN ('Opened', 'ConflictObserved', 'Assigned', 'Resolved', 'Dismissed', 'Escalated')),
            CONSTRAINT ck_issue_event_actor CHECK (length(btrim(actor)) > 0)
        );

        CREATE INDEX ix_issue_event_issue ON issue_event (issue_id, issue_event_id);

        CREATE TABLE quality_consumed_event (
            event_id text PRIMARY KEY,
            event_type text NOT NULL,
            consumed_at timestamptz NOT NULL,
            CONSTRAINT ck_quality_consumed_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_quality_consumed_event_type CHECK (length(btrim(event_type)) > 0)
        );

        CREATE TABLE shadow_report (
            shadow_report_id uuid PRIMARY KEY,
            event_id text NOT NULL,
            source_id text NOT NULL,
            instrument_id text NOT NULL,
            path text NOT NULL,
            active_value jsonb NOT NULL,
            shadow_value jsonb NOT NULL,
            outcome text NOT NULL,
            detected_at timestamptz NOT NULL,
            CONSTRAINT uq_shadow_report_event UNIQUE (event_id),
            CONSTRAINT ck_shadow_report_source CHECK (length(btrim(source_id)) > 0),
            CONSTRAINT ck_shadow_report_instrument CHECK (length(btrim(instrument_id)) > 0),
            CONSTRAINT ck_shadow_report_path CHECK (length(btrim(path)) > 0),
            CONSTRAINT ck_shadow_report_outcome CHECK (length(btrim(outcome)) > 0)
        );

        CREATE INDEX ix_shadow_report_source ON shadow_report (source_id, path, detected_at);

        CREATE TABLE notification (
            notification_id uuid PRIMARY KEY,
            recipient_user text NULL,
            recipient_role text NULL,
            subject text NOT NULL,
            issue_id uuid NULL REFERENCES issue (issue_id),
            created_at timestamptz NOT NULL,
            read_at timestamptz NULL,
            CONSTRAINT ck_notification_subject CHECK (length(btrim(subject)) > 0),
            CONSTRAINT ck_notification_recipient CHECK (
                (recipient_user IS NOT NULL AND recipient_role IS NULL AND length(btrim(recipient_user)) > 0)
                OR (recipient_role IS NOT NULL AND recipient_user IS NULL AND length(btrim(recipient_role)) > 0))
        );

        CREATE INDEX ix_notification_user ON notification (recipient_user) WHERE recipient_user IS NOT NULL;

        CREATE INDEX ix_notification_role ON notification (recipient_role) WHERE recipient_role IS NOT NULL;

        CREATE TABLE quality_outbox (
            event_id text PRIMARY KEY,
            type text NOT NULL,
            schema_version integer NOT NULL,
            subject text NOT NULL,
            occurred_at timestamptz NOT NULL,
            correlation_id text NULL,
            causation_id text NULL,
            payload jsonb NOT NULL,
            published_at timestamptz NULL,
            CONSTRAINT ck_quality_outbox_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_quality_outbox_type CHECK (length(btrim(type)) > 0),
            CONSTRAINT ck_quality_outbox_schema_version CHECK (schema_version > 0),
            CONSTRAINT ck_quality_outbox_subject CHECK (length(btrim(subject)) > 0),
            CONSTRAINT ck_quality_outbox_payload CHECK (jsonb_typeof(payload) = 'object')
        );

        CREATE INDEX ix_quality_outbox_unpublished
            ON quality_outbox (occurred_at)
            WHERE published_at IS NULL;
        """;
}
