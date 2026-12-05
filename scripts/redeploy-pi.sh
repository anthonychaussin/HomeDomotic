#!/usr/bin/env bash
# Sync selected trees to the Pi and rebuild server+web (profile pi).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
HOST="${PI_HOST:-loky@192.168.1.110}"
REMOTE="${PI_DIR:-~/HomeDomotic}"
ARCHIVE="/tmp/homedomotic-redeploy.tgz"

echo "Packing…"
tar -C "$ROOT" -czf "$ARCHIVE" \
  --exclude=bin --exclude=obj --exclude=node_modules --exclude=dist \
  --exclude=android/app/build --exclude=.git \
  src web compose.yaml mosquitto.conf scripts shared

echo "Uploading to $HOST…"
scp "$ARCHIVE" "$HOST:/tmp/homedomotic-redeploy.tgz"

echo "Extract + build on Pi…"
ssh "$HOST" "set -e; cd $REMOTE; tar -xzf /tmp/homedomotic-redeploy.tgz; sudo docker compose --profile pi up -d --build server web"

echo "Done. Open http://192.168.1.110:8080/"
