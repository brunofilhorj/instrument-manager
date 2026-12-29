#!/usr/bin/env bash
# Uso: <conteúdo JSON> | ./scripts/registry-propose.sh <tipo> <chave> "<motivo>"
#   ex: jq '...' src/InstrumentManager.Contracts/Policy/field-policy.v1.json | ./scripts/registry-propose.sh FieldPolicySet default "Motivo"
# Só para o compose local. Propõe uma versão do Registry como `admin` (emissor local da Admin.Api) e a envia para
# aprovação. Quem aprova é outra pessoa: entre como `approver` em Aprovações na Admin.Web. O conteúdo vem da entrada
# padrão, no formato do tipo (para FieldPolicySet, `{ "document": <field-policy.v1.json> }`).
# Outra Admin.Api: ADMIN_API (padrão http://localhost:5181). Precisa de curl e jq.
set -euo pipefail

kind="${1:-}"
key="${2:-}"
reason="${3:-}"
case "$kind" in
  SourceProfile | FieldPolicySet | CurationSla | RetentionPolicy | EnrichmentType | EnrichmentPolicy) ;;
  *) echo "Uso: <conteúdo JSON> | $0 <SourceProfile|FieldPolicySet|CurationSla|RetentionPolicy|EnrichmentType|EnrichmentPolicy> <chave> \"<motivo>\"" >&2; exit 1 ;;
esac
[ -n "$key" ] && [ -n "$reason" ] || { echo "Informe a chave e o motivo." >&2; exit 1; }

admin_api="${ADMIN_API:-http://localhost:5181}"
token="$(curl -fsS -X POST "$admin_api/local/token" -H "Content-Type: application/json" -d '{"user":"admin"}' | jq -r .access_token)"
body="$(jq -c --arg reason "$reason" '{reason: $reason, content: .}')"

version="$(curl -sS --fail-with-body -X POST "$admin_api/registry/items/$kind/$key/versions" \
  -H "Authorization: Bearer $token" -H "Content-Type: application/json" -d "$body" | jq -r .versionId)"
curl -sS --fail-with-body -o /dev/null -X POST "$admin_api/registry/versions/$version/submit" \
  -H "Authorization: Bearer $token"

echo "$kind/$key: versão $version aguardando aprovação. Entre como approver em http://localhost:5195/approvals."
