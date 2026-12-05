#!/usr/bin/env bash
# Amorce une installation lecteur sur Raspberry Pi (ou VM de test).
# N'envoie aucune commande Zigbee et n'ouvre pas permit_join.
# Supabase est OBLIGATOIRE (voir scripts/setup-supabase.sh).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
# shellcheck source=lib/ports.sh
source "$ROOT/scripts/lib/ports.sh"

echo "== Home Domotics — installation lecteur =="

if ! command -v docker >/dev/null 2>&1; then
  echo "ERREUR: Docker n'est pas installé. Suivez la section Docker du README." >&2
  exit 1
fi
if ! docker compose version >/dev/null 2>&1; then
  echo "ERREUR: le plugin Docker Compose est requis." >&2
  exit 1
fi

if [[ ! -f .env ]]; then
  cp .env.example .env
  echo "Fichier .env créé depuis .env.example"
fi

gen_secret() {
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -hex 24
  else
    head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n'
  fi
}

set_if_empty() {
  local key="$1"
  local val
  val="$(env_get_key .env "${key}")"
  if [[ -z "${val}" ]]; then
    env_set_key .env "${key}" "$(gen_secret)"
    echo "Généré ${key} (stocké dans .env)"
  fi
}

set_if_empty DB_PASSWORD
set_if_empty LOCAL_API_KEY

if [[ -z "$(env_get_key .env WEB_PORT)" ]]; then
  legacy="$(env_get_key .env HTTP_PORT)"
  if [[ -n "${legacy}" ]]; then
    env_set_key .env WEB_PORT "${legacy}"
  fi
fi

WEB_PREFERRED="$(env_get_key .env WEB_PORT)"
WEB_PREFERRED="${WEB_PREFERRED:-8080}"
HTTPS_PREFERRED="$(env_get_key .env HTTPS_PORT)"
HTTPS_PREFERRED="${HTTPS_PREFERRED:-8443}"

echo ""
echo "== Ports publiés sur le LAN =="
WEB_PORT="$(choose_free_port web "${WEB_PREFERRED}" 8080 8081 8888 9080 18080 28080)"
HTTPS_PORT="$(choose_free_port https "${HTTPS_PREFERRED}" 8443 8444 9443 18443 28443)"
env_set_key .env WEB_PORT "${WEB_PORT}"
env_set_key .env HTTPS_PORT "${HTTPS_PORT}"
env_set_key .env HTTP_PORT "${WEB_PORT}"

echo ""
echo "== Contrôle exposition (compose.prod.yaml) =="
if grep -E '^\s+-\s+"[^"]*(1883|5432)(:|/)' compose.prod.yaml >/dev/null 2>&1; then
  echo "ERREUR: MQTT (1883) ou PostgreSQL (5432) semblent publiés sur l’hôte." >&2
  exit 1
fi
if grep -E '^\s+-\s+"[^"]*:8081"' compose.prod.yaml >/dev/null 2>&1; then
  echo "ERREUR: le port API interne 8081 ne doit pas être publié sur l’hôte." >&2
  exit 1
fi
echo "OK: seuls WEB_PORT et HTTPS_PORT sont destinés au LAN."

echo ""
echo "== Supabase (obligatoire) =="
need_supabase=0
for key in SUPABASE_URL SUPABASE_SECRET_KEY SUPABASE_HOME_ID; do
  if [[ -z "$(env_get_key .env "${key}")" ]]; then
    need_supabase=1
    echo "Manquant : ${key}"
  fi
done
if [[ "${need_supabase}" -eq 1 ]]; then
  echo ""
  echo "Configurez d'abord votre projet Supabase NEUF :"
  echo "  export SUPABASE_ACCESS_TOKEN=sbp_..."
  echo "  export SUPABASE_ORG_ID=..."
  echo "  ./scripts/setup-supabase.sh"
  echo "  # puis après création utilisateur Auth :"
  echo "  export OWNER_USER_ID=<uuid>"
  echo "  ./scripts/setup-supabase-home.sh"
  echo "Puis relancez ./scripts/install-reader.sh"
  exit 1
fi
echo "OK: SUPABASE_URL / SECRET_KEY / HOME_ID présents dans .env"

set -a
# shellcheck disable=SC1091
source .env
set +a

echo ""
echo "Périphériques série by-id :"
ls -l /dev/serial/by-id/ 2>/dev/null || echo "(aucun trouvé)"
echo ""

bash "$ROOT/scripts/verify-zigbee-adapter.sh" "${ZIGBEE_DEVICE:-}"

mkdir -p data/zigbee2mqtt
if [[ ! -f data/zigbee2mqtt/configuration.yaml ]]; then
  cp deploy/zigbee2mqtt/configuration.yaml data/zigbee2mqtt/configuration.yaml
  echo "Config Zigbee2MQTT amorcée dans data/zigbee2mqtt/"
fi

if [[ -n "${ZIGBEE_ADAPTER:-}" ]]; then
  sed -i.bak "s/^  adapter:.*/  adapter: ${ZIGBEE_ADAPTER}/" data/zigbee2mqtt/configuration.yaml
  echo "Adaptateur Zigbee2MQTT = ${ZIGBEE_ADAPTER}"
fi

# Tag images GHCR par défaut
if [[ -z "$(env_get_key .env IMAGE_TAG)" ]]; then
  env_set_key .env IMAGE_TAG "v0.1.0"
fi

chmod 600 .env 2>/dev/null || true

HOST_HINT="$(hostname -I 2>/dev/null | awk '{print $1}')"
HOST_HINT="${HOST_HINT:-<ip-du-pi>}"

echo ""
echo "Prêt. Démarrer la pile (images GHCR si dispo, sinon build local) :"
echo "  docker compose -f compose.prod.yaml up -d --build"
echo ""
echo "URL web :             http://${HOST_HINT}:${WEB_PORT}"
echo "HTTPS Android (LAN) : https://${HOST_HINT}:${HTTPS_PORT}"
echo "Saisir LOCAL_API_KEY (dans .env)."
echo "L'appairage Zigbee s'ouvre UNIQUEMENT depuis l'interface (bouton dédié)."
