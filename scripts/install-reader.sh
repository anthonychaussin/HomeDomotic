#!/usr/bin/env bash
# Amorce une installation lecteur sur Raspberry Pi (ou VM de test).
# N'envoie aucune commande Zigbee et n'ouvre pas permit_join.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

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

# Générer les secrets manquants (sans écraser)
gen_secret() {
  # 32 octets hex
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -hex 24
  else
    head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n'
  fi
}

set_if_empty() {
  local key="$1"
  local val
  val="$(grep -E "^${key}=" .env | head -1 | cut -d= -f2- || true)"
  if [[ -z "${val}" ]]; then
    local secret
    secret="$(gen_secret)"
    if grep -qE "^${key}=" .env; then
      sed -i.bak "s|^${key}=.*|${key}=${secret}|" .env
    else
      echo "${key}=${secret}" >> .env
    fi
    echo "Généré ${key} (stocké dans .env)"
  fi
}

set_if_empty DB_PASSWORD
set_if_empty LOCAL_API_KEY

# Charger .env pour ZIGBEE_DEVICE
set -a
# shellcheck disable=SC1091
source .env
set +a

echo ""
echo "Périphériques série by-id :"
ls -l /dev/serial/by-id/ 2>/dev/null || echo "(aucun trouvé)"
echo ""

bash "$ROOT/scripts/verify-zigbee-adapter.sh" "${ZIGBEE_DEVICE:-}"

# Amorcer la config Zigbee2MQTT (persistante, writable)
mkdir -p data/zigbee2mqtt
if [[ ! -f data/zigbee2mqtt/configuration.yaml ]]; then
  cp deploy/zigbee2mqtt/configuration.yaml data/zigbee2mqtt/configuration.yaml
  echo "Config Zigbee2MQTT amorcée dans data/zigbee2mqtt/"
fi

# Adapter Z2M si ZIGBEE_ADAPTER est défini
if [[ -n "${ZIGBEE_ADAPTER:-}" ]]; then
  sed -i.bak "s/^  adapter:.*/  adapter: ${ZIGBEE_ADAPTER}/" data/zigbee2mqtt/configuration.yaml
  echo "Adaptateur Zigbee2MQTT = ${ZIGBEE_ADAPTER}"
fi

chmod 600 .env 2>/dev/null || true

echo ""
echo "Prêt. Démarrer la pile :"
echo "  docker compose -f compose.prod.yaml up -d --build"
echo ""
echo "Puis ouvrir http://<ip-du-pi>:8080 et saisir LOCAL_API_KEY (dans .env)."
echo "L'appairage Zigbee s'ouvre UNIQUEMENT depuis l'interface (bouton dédié)."
