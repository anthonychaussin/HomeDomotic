#!/usr/bin/env bash
# Détection de ports TCP en écoute — ne tue aucun processus.
# Utilisé par install-reader.sh et les tests isolés.

port_in_use() {
  local port="$1"
  [[ "$port" =~ ^[0-9]+$ ]] || return 1

  if command -v ss >/dev/null 2>&1; then
    # Syntaxe ss moderne ; fallback grep si le filtre échoue
    if ss -H -ltn "sport = :${port}" 2>/dev/null | grep -q .; then
      return 0
    fi
    if ss -ltn 2>/dev/null | awk -v p=":${port}" '
      $4 ~ p"$" { found=1; exit }
      END { exit !found }
    '; then
      return 0
    fi
    return 1
  fi

  if command -v lsof >/dev/null 2>&1; then
    lsof -nP -iTCP:"${port}" -sTCP:LISTEN >/dev/null 2>&1
    return $?
  fi

  if command -v fuser >/dev/null 2>&1; then
    fuser "${port}/tcp" >/dev/null 2>&1
    return $?
  fi

  # Bash /dev/tcp : une connexion réussie ⇒ quelque chose écoute
  if (echo -n >/dev/tcp/127.0.0.1/"${port}") >/dev/null 2>&1; then
    return 0
  fi
  return 1
}

# Affiche qui écoute (best-effort), sans rien tuer.
port_who() {
  local port="$1"
  if command -v ss >/dev/null 2>&1; then
    ss -ltnp "sport = :${port}" 2>/dev/null || ss -ltnp 2>/dev/null | grep -E ":${port}\\s" || true
  elif command -v lsof >/dev/null 2>&1; then
    lsof -nP -iTCP:"${port}" -sTCP:LISTEN 2>/dev/null || true
  else
    echo "(outil ss/lsof absent — port ${port} occupé)"
  fi
}

# Écrit ou met à jour KEY=value dans un fichier .env
env_set_key() {
  local file="$1"
  local key="$2"
  local value="$3"
  if grep -qE "^${key}=" "$file" 2>/dev/null; then
    sed -i.bak "s|^${key}=.*|${key}=${value}|" "$file"
  else
    echo "${key}=${value}" >>"$file"
  fi
}

env_get_key() {
  local file="$1"
  local key="$2"
  grep -E "^${key}=" "$file" 2>/dev/null | head -1 | cut -d= -f2- || true
}

# Choisit un port libre parmi preferred puis candidates.
# Affiche clairement le port occupé et le port retenu. N'écrit pas dans .env.
# Usage: choose_free_port <label> <preferred> <cand1> [cand2...]
# Imprime le port choisi sur stdout ; messages humains sur stderr.
choose_free_port() {
  local label="$1"
  local preferred="$2"
  shift 2
  local candidates=("$@")
  local ordered=()
  local c seen="|"

  if [[ -n "${preferred}" ]]; then
    ordered+=("${preferred}")
    seen="${seen}${preferred}|"
  fi
  for c in "${candidates[@]}"; do
    if [[ "${seen}" != *"|${c}|"* ]]; then
      ordered+=("${c}")
      seen="${seen}${c}|"
    fi
  done

  for c in "${ordered[@]}"; do
    if ! port_in_use "${c}"; then
      if [[ -n "${preferred}" && "${c}" != "${preferred}" ]]; then
        echo "ATTENTION: port ${label} ${preferred} déjà occupé :" >&2
        port_who "${preferred}" >&2
        echo "→ port ${label} libre choisi : ${c}" >&2
      else
        echo "OK: port ${label} ${c} disponible." >&2
      fi
      echo "${c}"
      return 0
    fi
  done

  echo "ERREUR: aucun port libre pour ${label} (essayé: ${ordered[*]})." >&2
  echo "Libérez un port ou définissez-en un manuellement dans .env." >&2
  return 1
}
