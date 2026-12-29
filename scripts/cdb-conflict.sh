#!/usr/bin/env bash
# Uso: ./scripts/cdb-conflict.sh <código CETIP>   ex: ./scripts/cdb-conflict.sh CDB126TESTE1
# Só para o compose local. Cria um CDB novo com 110% (Inoa) e 112% (fonte fictícia "outro") de CDI, o conflito do
# critério 5.8 da Fase 1: ele fica Pending e abre issue na fila da Admin.Web. Use um código que ainda não exista.
# Nenhuma fonte real além do Inoa informa a taxa, então o claim de 112% entra direto no banco, com o Master parado,
# antes de o Master resolver o candidate do Inoa.
# Outro projeto do compose: COMPOSE_PROJECT_NAME, COMPOSE_FILE e INBOX.
set -euo pipefail

code="${1:-}"
[[ "$code" =~ ^[A-Z0-9]{6,20}$ ]] || { echo "Uso: $0 <código CETIP, só maiúsculas e dígitos>" >&2; exit 1; }
cd "$(dirname "$0")/.."
inbox="${INBOX:-data/inbox/inoa}"

sql() { docker compose exec -T postgres psql -U postgres -d instrument_manager -v ON_ERROR_STOP=1 -qtA -v code="$code"; }
instrument_id() {
  sql <<<"SELECT instrument_id FROM instrument_aliases WHERE id_type = 'CETIP_CODE' AND id_value = :'code' AND valid_to IS NULL;"
}

[ -z "$(instrument_id)" ] || { echo "$code já existe. Use outro código." >&2; exit 1; }

docker compose stop worker
trap 'docker compose start worker' EXIT

mkdir -p "$inbox"
sed -e "s/CDBR260086U/$code/g" -e 's/103\.5/110/g' -e "s/3b212808c38f4369823401a183dff1b6/$code/" \
  samples/inoa/cdb-cdbr260086u.json > "$inbox/$code.json"

id=""
for _ in $(seq 30); do
  id="$(instrument_id)"
  [ -n "$id" ] && break
  sleep 1
done
[ -n "$id" ] || { echo "O Normalizer não criou $code em 30 s." >&2; exit 1; }

docker compose exec -T postgres psql -U postgres -d instrument_manager -v ON_ERROR_STOP=1 -q -v id="$id" <<'SQL'
INSERT INTO claim (claim_id, instrument_id, path, value, source_id, observed_at, recorded_at, confidence)
VALUES (gen_random_uuid(), :'id', 'fixedIncome.indexPercent', '112', 'outro', now(), now(), 1);
SQL
echo "$code em conflito: instrumento $id. Abra a fila em http://localhost:5195."
