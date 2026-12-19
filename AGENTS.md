# Instructions pour les agents IA

**Source de vérité installation lecteur** : [`README.md`](README.md). Ce fichier guide un agent pour installer le projet de bout en bout **sans contredire** le README. Les `AGENTS.md` des sous-dossiers précisent les règles locales de code.

## Carte du projet (rappel)

- `src/HomeDomotic.{Domain,Application,Infrastructure,Server}` — clean architecture  
- `web/` — SPA React (nginx)  
- `android/` — app Kotlin (Auth Supabase publishable + LAN HTTPS)  
- `supabase/migrations/` — schéma distant + RLS  
- `compose.prod.yaml` — package lecteur (images `ghcr.io/anthonychaussin/...`)  
- `scripts/` — install, Zigbee, Supabase, smoke sim  

## Installer pour un utilisateur (ordre exact)

1. **Prérequis machine** : Docker + Compose ; accès SSH au Pi ou shell local ; `curl` ; réseau.  
2. **Demander à l’humain** (ne pas inventer) :  
   - Accès à distance souhaité ? Aucun, VPS (`deploy/relay/README.md`) ou Supabase (optionnel)  
   - Si Supabase : Personal Access Token + org id (ou projet déjà créé → `SUPABASE_PROJECT_REF`)  
   - Chemin USB coordinateur : sortie réelle de `ls -l /dev/serial/by-id/`  
   - Acceptation du port web proposé si 8080 est pris  
   - UUID utilisateur Auth après inscription (pour le foyer)  
3. Cloner le dépôt public `anthonychaussin/HomeDomotic`.  
4. `chmod +x scripts/*.sh`  
5. Si Supabase est choisi : `./scripts/setup-supabase.sh` puis Auth Dashboard (URLs) puis `./scripts/setup-supabase-home.sh`  
6. `export ZIGBEE_DEVICE=...` puis `./scripts/install-reader.sh`  
7. `docker compose -f compose.prod.yaml up -d --build`  
8. Vérifier `http://<ip>:<WEB_PORT>` + `LOCAL_API_KEY` + `/api/status` (`mqttConnected`, `cloudEnabled`)  

Détails commandes / dépannage : **README.md**.

## Ce que l’agent ne doit JAMAIS faire

- Deviner un périphérique série (`/dev/ttyUSB0` au hasard)  
- Ouvrir l’appairage Zigbee / `permit_join` sans demande explicite de l’humain  
- Exposer MQTT, Postgres, API `:8081` ou l’UI Z2M sur le LAN/Internet  
- Mettre `SUPABASE_SECRET_KEY`, `service_role`, `LOCAL_API_KEY`, token PAT dans web, APK, dépôt, logs, tickets  
- Utiliser le projet Supabase / l’organisation / les credentials d’Anthony ou d’un tiers  
- Appeler des outils MCP Supabase pour « configurer le lecteur »  
- `docker compose down -v`, supprimer des volumes, ou effacer `data/zigbee2mqtt` sans **accord explicite**  
- `git push`, publier des images, ou déployer sans instruction claire  
- Toucher à un volet Profalux sans avoir lu [`PROFALUX_ASSOCIATION.md`](PROFALUX_ASSOCIATION.md) ; proposer un appui sur `R` ou un reset long du moteur (perte d'association)  

## Vérifications après chaque étape

| Étape | Critère |
| --- | --- |
| Docker | `docker compose version` OK |
| Supabase setup (si choisi) | `.env` a URL+SECRET ; `mobile-config.properties` a publishable seulement ; `chmod 600` |
| Home (si Supabase) | `SUPABASE_HOME_ID` UUID dans `.env` |
| Zigbee | `verify-zigbee-adapter.sh` exit 0 |
| Ports | `WEB_PORT`/`HTTPS_PORT` écrits ; URL affichée |
| Compose | `ps` healthy ; pas de publish 1883/5432/8081 |
| Web | HTTP 200 + API avec `X-Local-Key` ; sans clé ≠ 200 |
| Cloud flag | `/api/status` → `cloudEnabled: true` si Supabase est configuré, sinon `false` |

## Critères de réussite

- Stack up, web accessible sur le `WEB_PORT` retenu  
- MQTT connecté, inventaire Zigbee visible après découverte (sans commande set)  
- Relais Supabase actif (`cloudEnabled`) seulement s'il a été choisi  
- Aucun secret privilégié hors `.env` serveur  

## Travail code (hors install)

- Respecter Domain ← Application ← Infrastructure ← Server  
- Ne pas committer `.env`, `android/mobile-config.properties`, données coordinateur  
- Avant changement de contrat distant : aligner migration SQL, `RemoteCommandWorker`, `SupabaseApi.kt`  
- Vérifs utiles : `dotnet test HomeDomotic.slnx -p:UseAppHost=false` ; `docker compose -f compose.prod.yaml config` ; `./scripts/smoke-reader-sim.sh`  

## Validation réelle vs simulation

Présenter honnêtement : smoke/sim et `supabase start` = **simulation** ; builds ARM64 buildx = **émulation** ; Pi + dongle USB = **non validé ici** si pas de matériel.
