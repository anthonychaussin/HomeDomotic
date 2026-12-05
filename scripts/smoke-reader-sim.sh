#!/usr/bin/env bash
# Test isolé SANS clé Zigbee réelle : Mosquitto + simulateur bridge/devices + API.
# Ne démarre PAS Zigbee2MQTT ni ne publie de commandes set.
# Prérequis : Docker. N'utilise pas l'installation de production du lecteur.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
COMPOSE=(docker compose -f compose.sim.yaml)

echo "== Smoke simulation découverte (pas d'appairage réel) =="

export DB_PASSWORD="${DB_PASSWORD:-sim_test_db_password_change}"
export LOCAL_API_KEY="${LOCAL_API_KEY:-sim_test_local_key_16chars}"
export IMAGE_TAG="${IMAGE_TAG:-sim}"

"${COMPOSE[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
"${COMPOSE[@]}" up -d --build db mqtt server web z2m-sim

echo "Attente API..."
for i in $(seq 1 60); do
  if curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" http://127.0.0.1:18080/api/status >/dev/null 2>&1; then
    break
  fi
  sleep 2
  if [[ "$i" -eq 60 ]]; then
    echo "ERREUR: API inaccessible" >&2
    "${COMPOSE[@]}" logs --tail=80
    exit 1
  fi
done

STATUS="$(curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" http://127.0.0.1:18080/api/status)"
echo "status: ${STATUS}"
echo "${STATUS}" | grep -q '"mqttConnected":true' || {
  echo "ERREUR: MQTT non connecté" >&2
  exit 1
}

# Laisser le simulateur publier bridge/devices
sleep 5

DEVICES="$(curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" http://127.0.0.1:18080/api/devices)"
echo "devices: ${DEVICES}"

# Au moins un appareil simulé attendu
echo "${DEVICES}" | grep -q '0xhom45sim' || echo "${DEVICES}" | grep -qi 'sample_\|friendly\|ieee' || {
  # L'API renvoie un tableau ; chercher un id connu du fixture
  if ! echo "${DEVICES}" | grep -qE '"id"|"name"'; then
    echo "ERREUR: aucun appareil découvert après simulation" >&2
    "${COMPOSE[@]}" logs --tail=100 server z2m-sim
    exit 1
  fi
}

# Vérifier qu'aucune commande set n'a été publiée par la découverte
if docker compose -f compose.sim.yaml logs z2m-sim 2>/dev/null | grep -qi 'FORBIDDEN_SET'; then
  echo "ERREUR: une commande set a été détectée pendant la découverte" >&2
  exit 1
fi

echo "OK: découverte simulée sans commande physique."
echo "Arrêt : docker compose -f compose.sim.yaml down -v"
