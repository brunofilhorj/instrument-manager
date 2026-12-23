#!/usr/bin/env bash
# Uso: ./scripts/enrichment-send.sh <item.json> [<item.json> ...]   ex: ./scripts/enrichment-send.sh samples/synthetic/note-buy.json
# Só para o compose local. Publica itens de enriquecimento no im.enrichment.inbound.v1, como faria qualquer fonte: em
# Avro, com o contrato enrichment.submitted. Cada arquivo tem um item no formato canônico (enrichment.v1+json).
# Outro projeto do compose: COMPOSE_PROJECT_NAME e COMPOSE_FILE. Precisa de jq.
set -euo pipefail

[ $# -gt 0 ] || { echo "Uso: $0 <item.json> [<item.json> ...]" >&2; exit 1; }
for file in "$@"; do [ -f "$file" ] || { echo "Arquivo não encontrado: $file" >&2; exit 1; }; done
topic=im.enrichment.inbound.v1
schema="$(jq -c . "$(dirname "$0")/../src/InstrumentManager.Contracts/Schemas/enrichment.submitted/v1.avsc")"

# O envelope em Avro JSON: campo opcional leva o tipo, instante vai em microssegundos e o conteúdo, em texto.
envelope='
  "\(.sourceId):\(.type):\(.itemKey)" as $key
  | {
      eventId: $id, type: "enrichment.submitted", schemaVersion: 1, subject: $key,
      occurredAt: (now * 1000000 | floor), correlationId: null, causationId: null,
      data: (. + {
        observedAt: (.observedAt | fromdateiso8601 * 1000000),
        payload: (.payload | tojson),
        references: [.references[] | .identifiers |= map(. + { venue: (if .venue then { string: .venue } else null end) })]
      })
    }
  | "\($key)\t\(tojson)"'

for file in "$@"; do
  jq -r --arg id "$(uuidgen)" "$envelope" "$file"
done | docker compose exec -T -e SCHEMA_REGISTRY_LOG4J_LOGGERS=org.apache.kafka=ERROR,io.confluent=ERROR schema-registry \
  kafka-avro-console-producer --bootstrap-server kafka:29092 --topic "$topic" \
  --property schema.registry.url=http://localhost:8081 --property value.schema="$schema" \
  --property parse.key=true --property key.serializer=org.apache.kafka.common.serialization.StringSerializer > /dev/null
echo "$# item(ns) no $topic."
