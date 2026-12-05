#!/usr/bin/env bash
# Vérifie que ZIGBEE_DEVICE pointe vers un périphérique série stable existant.
# Ne choisit JAMAIS un périphérique au hasard.
set -euo pipefail

DEVICE="${1:-${ZIGBEE_DEVICE:-}}"

if [[ -z "${DEVICE}" ]]; then
  echo "ERREUR: ZIGBEE_DEVICE est vide." >&2
  echo "Branchez le coordinateur USB, puis : ls -l /dev/serial/by-id/" >&2
  echo "Copiez le chemin complet (ex. /dev/serial/by-id/usb-... ) dans .env" >&2
  exit 1
fi

if [[ "${DEVICE}" == /dev/ttyUSB* || "${DEVICE}" == /dev/ttyACM* ]]; then
  echo "ERREUR: refusez ${DEVICE} — utilisez /dev/serial/by-id/... (chemin stable)." >&2
  echo "Disponibles :" >&2
  ls -l /dev/serial/by-id/ 2>/dev/null || echo "(aucun périphérique by-id)" >&2
  exit 1
fi

if [[ ! -e "${DEVICE}" ]]; then
  echo "ERREUR: périphérique introuvable : ${DEVICE}" >&2
  echo "Disponibles :" >&2
  ls -l /dev/serial/by-id/ 2>/dev/null || echo "(aucun — vérifier le branchement USB et le pilote)" >&2
  exit 1
fi

if [[ ! -c "${DEVICE}" && ! -L "${DEVICE}" ]]; then
  echo "ERREUR: ${DEVICE} n'est pas un périphérique caractère / lien série." >&2
  exit 1
fi

echo "OK: coordinateur Zigbee = ${DEVICE}"
