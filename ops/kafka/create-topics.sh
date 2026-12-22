#!/usr/bin/env bash
# Cria os tópicos da Fase 1 (design.md, decisão 6) e os do enriquecimento (Fase 2.1, decisão 22). Idempotente: roda a cada `docker compose up`.
set -euo pipefail

bootstrap="${KAFKA_BOOTSTRAP:-kafka:29092}"
topics_cli=/opt/kafka/bin/kafka-topics.sh

day_ms=86400000
retention_3_days=$((3 * day_ms))
retention_7_days=$((7 * day_ms))
retention_14_days=$((14 * day_ms))
retention_30_days=$((30 * day_ms))

create_topic() {
  local name="$1" config="$2"
  "$topics_cli" --bootstrap-server "$bootstrap" --create --if-not-exists \
    --topic "$name" --partitions 3 --replication-factor 1 --config "$config"
}

create_topic_with_dlq() {
  create_topic "$1" "$2"
  create_topic "$1.dlq" "retention.ms=$retention_30_days"
}

create_topic_with_dlq im.instrument.candidate.v1 "retention.ms=$retention_7_days"
create_topic_with_dlq im.instrument.events.v1 "retention.ms=$retention_14_days"
create_topic_with_dlq im.instrument.state.v1 "cleanup.policy=compact"
create_topic_with_dlq im.dq.v1 "retention.ms=$retention_30_days"
create_topic_with_dlq im.admin.v1 "cleanup.policy=compact"
create_topic_with_dlq im.ingest.v1 "retention.ms=$retention_14_days"
create_topic_with_dlq im.enrichment.inbound.v1 "retention.ms=$retention_7_days"
create_topic_with_dlq im.enrichment.received.v1 "retention.ms=$retention_3_days"
create_topic_with_dlq im.enrichment.events.v1 "retention.ms=$retention_14_days"

"$topics_cli" --bootstrap-server "$bootstrap" --list
