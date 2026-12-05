#!/usr/bin/env bash
# Configure le projet Supabase du LECTEUR (jamais celui d'un tiers).
# Prérequis : compte supabase.com + Personal Access Token.
# Écrit SUPABASE_* dans .env (Pi) et la clé publishable dans android/mobile-config.properties.
# Ne journalise jamais la clé secrète en clair au-delà de l'écriture fichier 600.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
# shellcheck source=lib/ports.sh
source "$ROOT/scripts/lib/ports.sh"

sb() {
  if command -v supabase >/dev/null 2>&1; then
    supabase "$@"
  else
    npx --yes supabase "$@"
  fi
}

echo "== Home Domotics — setup Supabase (obligatoire) =="

if [[ ! -f .env ]]; then
  cp .env.example .env
  echo "Fichier .env créé depuis .env.example"
fi

TOKEN="${SUPABASE_ACCESS_TOKEN:-}"
if [[ -z "${TOKEN}" ]]; then
  echo "Demandez à l'humain un Personal Access Token Supabase" >&2
  echo "(https://supabase.com/dashboard/account/tokens) puis :" >&2
  echo "  export SUPABASE_ACCESS_TOKEN=sbp_..." >&2
  echo "  ./scripts/setup-supabase.sh" >&2
  exit 1
fi

echo "Authentification CLI (token fourni via env, non echo)..."
if ! sb login --token "${TOKEN}" >/dev/null; then
  echo "ERREUR: token invalide ou expiré. Régénérez-le sur supabase.com/dashboard/account/tokens" >&2
  exit 1
fi

ORG_ID="${SUPABASE_ORG_ID:-}"
if [[ -z "${ORG_ID}" ]]; then
  echo ""
  echo "Organisations disponibles :"
  sb orgs list --output table || true
  echo ""
  echo "Exportez SUPABASE_ORG_ID=<id> (première colonne) puis relancez, ou créez un projet" >&2
  echo "manuellement puis fournissez SUPABASE_PROJECT_REF." >&2
  if [[ -z "${SUPABASE_PROJECT_REF:-}" ]]; then
    exit 1
  fi
fi

PROJECT_REF="${SUPABASE_PROJECT_REF:-}"
DB_PASS="${SUPABASE_DB_PASSWORD:-}"
REGION="${SUPABASE_REGION:-eu-west-3}"
PROJECT_NAME="${SUPABASE_PROJECT_NAME:-homedomotic}"

if [[ -z "${PROJECT_REF}" ]]; then
  if [[ -z "${DB_PASS}" ]]; then
    if command -v openssl >/dev/null 2>&1; then
      DB_PASS="$(openssl rand -base64 24 | tr -d '/+=' | head -c 24)"
    else
      DB_PASS="$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n' | head -c 24)"
    fi
    echo "Mot de passe DB projet généré (conservé uniquement pour link ; non écrit dans le dépôt)."
  fi
  echo "Création du projet cloud « ${PROJECT_NAME} » (région ${REGION})..."
  set +e
  CREATE_OUT="$(sb projects create "${PROJECT_NAME}" \
    --org-id "${ORG_ID}" \
    --db-password "${DB_PASS}" \
    --region "${REGION}" \
    --output json 2>&1)"
  CREATE_CODE=$?
  set -e
  if [[ "${CREATE_CODE}" -ne 0 ]]; then
    echo "${CREATE_OUT}" >&2
    echo "ERREUR: création projet impossible (quota gratuit, région, org…)." >&2
    echo "Astuce : créez le projet dans le Dashboard, puis :" >&2
    echo "  export SUPABASE_PROJECT_REF=<ref20caractères>" >&2
    echo "  ./scripts/setup-supabase.sh" >&2
    exit 1
  fi
  PROJECT_REF="$(echo "${CREATE_OUT}" | tr -d '\r' | sed -n 's/.*"id"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -1)"
  if [[ -z "${PROJECT_REF}" ]]; then
    PROJECT_REF="$(echo "${CREATE_OUT}" | tr -d '\r' | sed -n 's/.*"ref"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -1)"
  fi
  if [[ -z "${PROJECT_REF}" ]]; then
    echo "ERREUR: impossible d'extraire la ref du projet. Sortie :" >&2
    echo "${CREATE_OUT}" >&2
    exit 1
  fi
  echo "Projet créé : ${PROJECT_REF}"
  echo "Attente disponibilité du projet (peut prendre 1–2 min)..."
  sleep 45
fi

echo "Link du projet ${PROJECT_REF}..."
LINK_ARGS=(link --project-ref "${PROJECT_REF}" --yes)
if [[ -n "${DB_PASS}" ]]; then
  LINK_ARGS+=(--password "${DB_PASS}")
fi
if ! sb "${LINK_ARGS[@]}"; then
  echo "ERREUR: link échoué. Vérifiez le mot de passe DB du projet (Dashboard → Settings → Database)." >&2
  echo "Puis : export SUPABASE_DB_PASSWORD=... && ./scripts/setup-supabase.sh" >&2
  exit 1
fi

echo "Application des migrations (db push --remote)..."
if [[ -n "${DB_PASS}" ]]; then
  sb db push --remote --password "${DB_PASS}" --yes
else
  sb db push --remote --yes
fi

SUPABASE_URL="https://${PROJECT_REF}.supabase.co"
echo "Récupération des clés API..."
KEYS_JSON="$(sb projects api-keys --remote="${PROJECT_REF}" --reveal --output json 2>/dev/null || sb projects api-keys --reveal --output json)"

# Extraire publishable/anon et secret/service_role sans tout afficher
PUBLISHABLE="$(echo "${KEYS_JSON}" | tr -d '\r' | sed -n 's/.*"api_key"[[:space:]]*:[[:space:]]*"\(sb_publishable_[^"]*\)".*/\1/p' | head -1)"
if [[ -z "${PUBLISHABLE}" ]]; then
  PUBLISHABLE="$(echo "${KEYS_JSON}" | tr -d '\r' | sed -n 's/.*"api_key"[[:space:]]*:[[:space:]]*"\(eyJ[^"]*\)".*/\1/p' | head -1)"
fi
SECRET="$(echo "${KEYS_JSON}" | tr -d '\r' | sed -n 's/.*"api_key"[[:space:]]*:[[:space:]]*"\(sb_secret_[^"]*\)".*/\1/p' | head -1)"
if [[ -z "${SECRET}" ]]; then
  # Ancien format service_role JWT — prendre la clé dont le name contient service
  SECRET="$(echo "${KEYS_JSON}" | tr -d '\r' | awk '
    BEGIN{RS="}"; FS=","}
    tolower($0) ~ /service_role|secret/ {
      if (match($0, /"api_key"[[:space:]]*:[[:space:]]*"[^"]+"/)) {
        s=substr($0, RSTART, RLENGTH);
        gsub(/.*"api_key"[[:space:]]*:[[:space:]]*"/, "", s);
        gsub(/".*/, "", s);
        print s; exit
      }
    }')"
fi

if [[ -z "${PUBLISHABLE}" || -z "${SECRET}" ]]; then
  echo "ERREUR: clés API introuvables. Vérifiez les permissions du token (api_gateway_keys_read + secret)." >&2
  exit 1
fi

env_set_key .env SUPABASE_URL "${SUPABASE_URL}"
env_set_key .env SUPABASE_SECRET_KEY "${SECRET}"
env_set_key .env SUPABASE_PROJECT_REF "${PROJECT_REF}"
# HOME_ID reste à créer après le premier utilisateur Auth
chmod 600 .env 2>/dev/null || true

# Clé publishable UNIQUEMENT côté Android (jamais la secret)
mkdir -p android
cat > android/mobile-config.properties <<EOF
SUPABASE_URL=${SUPABASE_URL}
SUPABASE_PUBLISHABLE_KEY=${PUBLISHABLE}
EOF
chmod 600 android/mobile-config.properties 2>/dev/null || true

echo ""
echo "OK: Supabase lié. Écrit dans .env (Pi) : SUPABASE_URL + SUPABASE_SECRET_KEY (secret, 600)."
echo "OK: android/mobile-config.properties = URL + clé publishable uniquement."
echo ""
echo "== Réglages Auth à faire dans le Dashboard (hors migrations) =="
echo "1. Authentication → URL Configuration :"
echo "   - Site URL : http://<ip-du-pi>:\${WEB_PORT}  (ou votre URL locale)"
echo "   - Redirect URLs : fr.homedomotic.mobile://auth"
echo "2. Providers : Email activé."
echo "3. Confirm email : selon votre choix (local/dev souvent désactivé)."
echo ""
echo "== Créer le foyer (SUPABASE_HOME_ID) =="
echo "1. Créez un utilisateur (Auth Dashboard ou inscription Android)."
echo "2. Notez son UUID (Authentication → Users)."
echo "3. Puis :"
echo "   export HOME_NAME='Maison' OWNER_USER_ID=<uuid>"
echo "   ./scripts/setup-supabase-home.sh"
echo ""
echo "Projet gratuit en pause après inactivité : Dashboard → Restore avant usage distant."
