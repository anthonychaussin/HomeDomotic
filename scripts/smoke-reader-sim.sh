#!/usr/bin/env bash
# Test isolé SANS clé Zigbee réelle : Mosquitto + simulateur bridge/devices + API.
# Ne démarre PAS Zigbee2MQTT ni ne publie de commandes set / permit_join.
# Projet Compose dédié (homedomotic-sim) — n'utilise jamais l'install de prod/dev ni le Pi.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
COMPOSE=(docker compose -p homedomotic-sim -f compose.sim.yaml)

echo "== Smoke simulation découverte (pas d'appairage réel) =="

# Secrets de test générés à l’exécution (jamais de littéral versionné détectable par les scanners)
gen_test_secret() {
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -hex 16
  else
    head -c 16 /dev/urandom | od -An -tx1 | tr -d ' \n'
  fi
}
export DB_PASSWORD="${DB_PASSWORD:-$(gen_test_secret)}"
export LOCAL_API_KEY="${LOCAL_API_KEY:-$(gen_test_secret)}"
export IMAGE_TAG="${IMAGE_TAG:-sim}"
export WEB_PORT="${WEB_PORT:-18080}"
BASE="http://127.0.0.1:${WEB_PORT}"

cleanup_full() {
  echo "== Nettoyage complet du projet de test =="
  "${COMPOSE[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
}

# Toujours partir d'un état propre (volumes dédiés sim uniquement)
"${COMPOSE[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
"${COMPOSE[@]}" up -d --build db mqtt server web z2m-sim

echo "Attente API (premier accès web avec LOCAL_API_KEY) sur ${BASE}..."
for i in $(seq 1 90); do
  if curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" "${BASE}/api/status" >/dev/null 2>&1; then
    break
  fi
  sleep 2
  if [[ "$i" -eq 90 ]]; then
    echo "ERREUR: API inaccessible" >&2
    "${COMPOSE[@]}" logs --tail=120
    cleanup_full
    exit 1
  fi
done

# Sans clé → refus
HTTP_NOKEY="$(curl -sS -o /dev/null -w '%{http_code}' "${BASE}/api/status" || true)"
if [[ "${HTTP_NOKEY}" == "200" ]]; then
  echo "ERREUR: /api/status accessible sans LOCAL_API_KEY" >&2
  cleanup_full
  exit 1
fi

STATUS="$(curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" "${BASE}/api/status")"
echo "status: ${STATUS}"
echo "${STATUS}" | grep -q '"mqttConnected":true' || {
  echo "ERREUR: MQTT non connecté" >&2
  "${COMPOSE[@]}" logs --tail=80 server mqtt
  cleanup_full
  exit 1
}

# Page web (HTML)
WEB_CODE="$(curl -sS -o /tmp/hom45-sim-index.html -w '%{http_code}' "${BASE}/" || true)"
if [[ "${WEB_CODE}" != "200" ]]; then
  echo "ERREUR: page web HTTP ${WEB_CODE}" >&2
  cleanup_full
  exit 1
fi
grep -qiE 'html|Home|script' /tmp/hom45-sim-index.html || {
  echo "ERREUR: réponse web inattendue" >&2
  cleanup_full
  exit 1
}

echo "Attente découverte MQTT (messages Z2M simulés)..."
FOUND=0
for i in $(seq 1 30); do
  DEVICES="$(curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" "${BASE}/api/devices" || true)"
  # Fixtures tests : ieee_address 0xaabbccddeeff… ou ids IEEE exposés par l'API
  if echo "${DEVICES}" | grep -qE '0xaabbccddeeff|0x00158d00000000aa|"id"'; then
    FOUND=1
    break
  fi
  sleep 2
done

if [[ "${FOUND}" -ne 1 ]]; then
  echo "ERREUR: aucun appareil découvert après simulation" >&2
  echo "devices: ${DEVICES:-<vide>}" >&2
  "${COMPOSE[@]}" logs --tail=120 server z2m-sim
  cleanup_full
  exit 1
fi
echo "devices (extrait): $(echo "${DEVICES}" | head -c 400)..."

DEVICE_COUNT_BEFORE="$(echo "${DEVICES}" | grep -oE '"id"' | wc -l | tr -d ' ')"

# Aucune commande set / permit_join pendant la découverte
SIM_LOGS="$("${COMPOSE[@]}" logs z2m-sim 2>/dev/null || true)"
if echo "${SIM_LOGS}" | grep -qi 'FORBIDDEN_SET'; then
  echo "ERREUR: commande set ou permit_join détectée pendant la découverte" >&2
  echo "${SIM_LOGS}" | grep -i 'FORBIDDEN_SET' >&2 || true
  cleanup_full
  exit 1
fi
if echo "${SIM_LOGS}" | grep -qi 'permit_join'; then
  echo "ERREUR: permit_join détecté pendant la découverte" >&2
  cleanup_full
  exit 1
fi

echo "OK: découverte simulée sans commande physique ni permit_join."

# Persistance après redémarrage (down puis up, SANS -v)
echo "== Persistance : down puis up (sans -v) =="
"${COMPOSE[@]}" down
"${COMPOSE[@]}" up -d db mqtt server web z2m-sim

for i in $(seq 1 60); do
  if curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" "${BASE}/api/status" >/dev/null 2>&1; then
    break
  fi
  sleep 2
  if [[ "$i" -eq 60 ]]; then
    echo "ERREUR: API inaccessible après redémarrage" >&2
    "${COMPOSE[@]}" logs --tail=80
    cleanup_full
    exit 1
  fi
done

# Laisser le sim republier + le serveur se reconnecter
sleep 8
DEVICES_AFTER="$(curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" "${BASE}/api/devices")"
DEVICE_COUNT_AFTER="$(echo "${DEVICES_AFTER}" | grep -oE '"id"' | wc -l | tr -d ' ')"
echo "appareils avant=${DEVICE_COUNT_BEFORE} après=${DEVICE_COUNT_AFTER}"
if [[ "${DEVICE_COUNT_AFTER}" -lt 1 ]]; then
  echo "ERREUR: inventaire vide après redémarrage (persistance cassée)" >&2
  echo "${DEVICES_AFTER}" >&2
  cleanup_full
  exit 1
fi

echo "OK: inventaire présent après redémarrage."

cleanup_full
echo "OK: smoke simulation terminé — projet de test nettoyé."
