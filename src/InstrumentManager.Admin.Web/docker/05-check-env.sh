#!/bin/sh
# Falha na subida, e não no primeiro login, quando falta configuração.
set -eu

require() {
  eval "value=\${$1:-}"
  if [ -z "$value" ]; then
    echo "Admin.Web: $1 is required." >&2
    exit 1
  fi
}

require QUALITY_URL
require ADMIN_URL
require QUERY_URL
require MASTER_URL
case "$AUTH_MODE" in
  local) ;;
  oidc)
    require OIDC_AUTHORITY
    require OIDC_CLIENT_ID
    ;;
  *)
    echo "Admin.Web: AUTH_MODE must be 'local' or 'oidc'." >&2
    exit 1
    ;;
esac
