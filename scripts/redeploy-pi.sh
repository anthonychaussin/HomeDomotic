#!/usr/bin/env bash
# Redeploy rapide vers un Pi déjà installé (usage mainteneur).
# Ne contient aucune IP / hostname personnel — passer PI_HOST.
set -euo pipefail
HOST="${PI_HOST:?Définir PI_HOST=user@ip-ou-hostname}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
rsync -az --delete \
  --exclude .git --exclude .env --exclude data --exclude android/mobile-config.properties \
  --exclude .local --exclude node_modules \
  "$ROOT/" "${HOST}:HomeDomotic/"
ssh "$HOST" 'cd HomeDomotic && docker compose -f compose.prod.yaml up -d --build'
echo "Done. Ouvrir http://<ip-du-pi>:\${WEB_PORT}/ (voir .env sur le Pi)."
