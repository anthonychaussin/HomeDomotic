#!/usr/bin/env bash
# Crée public.homes pour le propriétaire Auth et écrit SUPABASE_HOME_ID dans .env.
# Utilise la clé secrète déjà dans .env — ne l'affiche jamais.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
# shellcheck source=lib/ports.sh
source "$ROOT/scripts/lib/ports.sh"

if [[ ! -f .env ]]; then
  echo "ERREUR: .env absent. Lancez d'abord ./scripts/setup-supabase.sh" >&2
  exit 1
fi

set -a
# shellcheck disable=SC1091
source .env
set +a

URL="${SUPABASE_URL:?SUPABASE_URL manquant dans .env}"
SECRET="${SUPABASE_SECRET_KEY:?SUPABASE_SECRET_KEY manquant dans .env}"
OWNER="${OWNER_USER_ID:-}"
NAME="${HOME_NAME:-Maison}"

if [[ -z "${OWNER}" ]]; then
  echo "ERREUR: exportez OWNER_USER_ID=<uuid Auth> (Dashboard → Authentication → Users)." >&2
  exit 1
fi

# JSON minimal sans dépendre de python
SAFE_NAME="${NAME//\\/\\\\}"
SAFE_NAME="${SAFE_NAME//\"/\\\"}"
PAYLOAD="{\"name\":\"${SAFE_NAME}\",\"owner_user_id\":\"${OWNER}\"}"

RESP="$(curl -fsS -X POST "${URL}/rest/v1/homes?select=id" \
  -H "apikey: ${SECRET}" \
  -H "Authorization: Bearer ${SECRET}" \
  -H "Content-Type: application/json" \
  -H "Prefer: return=representation" \
  -d "${PAYLOAD}")"

HOME_ID="$(echo "${RESP}" | grep -oE '[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}' | head -1 || true)"

if [[ -z "${HOME_ID}" ]]; then
  echo "ERREUR: création foyer échouée. Réponse API (tronquée) :" >&2
  echo "${RESP}" | head -c 400 >&2
  echo >&2
  exit 1
fi

env_set_key .env SUPABASE_HOME_ID "${HOME_ID}"
chmod 600 .env 2>/dev/null || true
echo "OK: SUPABASE_HOME_ID=${HOME_ID} écrit dans .env"
echo "Redémarrez le serveur : docker compose -f compose.prod.yaml up -d server"
