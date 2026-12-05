#!/usr/bin/env bash
# Test isolé : occuper un port, vérifier détection + bascule WEB_PORT, sans toucher prod/Pi.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
# shellcheck source=lib/ports.sh
source "$ROOT/scripts/lib/ports.sh"

COMPOSE=(docker compose -p homedomotic-sim -f compose.sim.yaml)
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

PREFERRED=18080
FALLBACK_CANDIDATES=(18080 18081 18888 19080)
OCCUPY_PID=""
TMP_ENV=""

cleanup() {
  if [[ -n "${OCCUPY_PID}" ]] && kill -0 "${OCCUPY_PID}" 2>/dev/null; then
    kill "${OCCUPY_PID}" 2>/dev/null || true
    wait "${OCCUPY_PID}" 2>/dev/null || true
  fi
  "${COMPOSE[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
  [[ -n "${TMP_ENV}" && -f "${TMP_ENV}" ]] && rm -f "${TMP_ENV}" "${TMP_ENV}.bak" 2>/dev/null || true
}
trap cleanup EXIT

echo "== Test bascule de port (projet sim isolé) =="

# 1) Contrôle compose.prod : pas d’exposition interne
if grep -E '^\s+-\s+"[^"]*(1883|5432)(:|/)' compose.prod.yaml >/dev/null 2>&1; then
  echo "ERREUR: MQTT/Postgres publiés dans compose.prod.yaml" >&2
  exit 1
fi
if grep -E '^\s+-\s+"[^"]*:8081"' compose.prod.yaml >/dev/null 2>&1; then
  echo "ERREUR: API 8081 publiée sur l’hôte" >&2
  exit 1
fi
echo "OK: compose.prod.yaml n’expose pas 1883/5432/8081."

# 2) Occupier PREFERRED sans rien tuer d’autre
occupy_port() {
  local port="$1"
  # Conteneur dédié au test (projet sim) — réserve le port hôte sans tuer d’autres services
  docker rm -f homedomotic-sim-occupy >/dev/null 2>&1 || true
  docker run -d --rm --name homedomotic-sim-occupy \
    --label homedomotic.sim=occupy \
    -p "127.0.0.1:${port}:80" \
    nginx:1.27-alpine >/dev/null
  OCCUPY_PID="docker:homedomotic-sim-occupy"
  sleep 2
}

release_occupy() {
  if [[ "${OCCUPY_PID}" == docker:* ]]; then
    docker rm -f "${OCCUPY_PID#docker:}" >/dev/null 2>&1 || true
    OCCUPY_PID=""
  elif [[ -n "${OCCUPY_PID}" ]]; then
    kill "${OCCUPY_PID}" 2>/dev/null || true
    wait "${OCCUPY_PID}" 2>/dev/null || true
    OCCUPY_PID=""
  fi
}

# Libérer PREFERRED s’il était déjà pris par un reste de test
if port_in_use "${PREFERRED}"; then
  echo "Note: ${PREFERRED} déjà occupé avant le test — on force un occupant contrôlé après libération best-effort."
fi

occupy_port "${PREFERRED}"
if ! port_in_use "${PREFERRED}"; then
  echo "ERREUR: impossible d’occuper ${PREFERRED} pour le test" >&2
  exit 1
fi
echo "OK: port ${PREFERRED} occupé (pid/outil de test)."

CHOSEN="$(choose_free_port web "${PREFERRED}" "${FALLBACK_CANDIDATES[@]}")"
if [[ "${CHOSEN}" == "${PREFERRED}" ]]; then
  echo "ERREUR: le port occupé ${PREFERRED} a été choisi" >&2
  exit 1
fi
if port_in_use "${CHOSEN}"; then
  echo "ERREUR: le port choisi ${CHOSEN} est encore occupé" >&2
  exit 1
fi
echo "OK: bascule ${PREFERRED} → ${CHOSEN}"

# 3) Écriture .env comme install-reader
TMP_ENV="$(mktemp)"
cp .env.example "${TMP_ENV}"
env_set_key "${TMP_ENV}" WEB_PORT "${CHOSEN}"
env_set_key "${TMP_ENV}" HTTPS_PORT 18443
got="$(env_get_key "${TMP_ENV}" WEB_PORT)"
[[ "${got}" == "${CHOSEN}" ]] || { echo "ERREUR: WEB_PORT non écrit (${got})" >&2; exit 1; }
echo "OK: WEB_PORT=${CHOSEN} écrit dans .env de test."

# 4) Démarrer compose.sim sur le port basculé (toujours isolé)
"${COMPOSE[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
export WEB_PORT="${CHOSEN}"
"${COMPOSE[@]}" up -d --build db mqtt server web z2m-sim

echo "Attente API sur 127.0.0.1:${WEB_PORT}..."
ok=0
for i in $(seq 1 90); do
  if curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" "http://127.0.0.1:${WEB_PORT}/api/status" >/dev/null 2>&1; then
    ok=1
    break
  fi
  sleep 2
done
if [[ "${ok}" -ne 1 ]]; then
  echo "ERREUR: API inaccessible sur le port basculé ${WEB_PORT}" >&2
  "${COMPOSE[@]}" logs --tail=80
  exit 1
fi

# Le port préféré occupé ne doit pas répondre comme notre stack (ou pas du tout HomeDomotic)
# (on vérifie surtout que le service répond sur CHOSEN)
STATUS="$(curl -fsS -H "X-Local-Key: ${LOCAL_API_KEY}" "http://127.0.0.1:${WEB_PORT}/api/status")"
echo "status: ${STATUS}"
echo "${STATUS}" | grep -q '"mqttConnected":true' || {
  echo "ERREUR: MQTT non connecté sur port basculé" >&2
  exit 1
}

echo "OK: stack sim joignable sur http://127.0.0.1:${WEB_PORT}"
release_occupy
echo "OK: test bascule de port terminé."
