# Home Domotics — installation clé en main

Pilotez vos objets **Zigbee** depuis un **Raspberry Pi** : interface web locale, découverte automatique, commandes limitées aux capacités Zigbee2MQTT, et **relais distant via votre projet Supabase** (obligatoire).

> **Dépôt** : [`anthonychaussin/HomeDomotic`](https://github.com/anthonychaussin/HomeDomotic) (public).  
> **Images Docker** : `ghcr.io/anthonychaussin/homedomotic-{server,web}` (publiques, tag `vX.Y.Z` via CI). Avant la première release, `compose.prod.yaml` peut encore **builder localement** (`pull_policy: missing`).  
> **Licence** : [MIT](LICENSE) — Copyright (c) 2026 Anthony Cyndora.

Source de vérité installation : **ce README**. Pour un agent IA : [`AGENTS.md`](AGENTS.md) (référence ce guide, ne le duplique pas).  
Technique / historique : [`docs/developpement.md`](docs/developpement.md). Compatibilité : [`docs/compatibilite-zigbee.md`](docs/compatibilite-zigbee.md). Android : [`deploy/ANDROID.md`](deploy/ANDROID.md).

---

## Ce qui est validé / ce qui ne l’est pas

| Catégorie | Statut |
| --- | --- |
| Tests unitaires .NET, scripts d’install (clé absente, ports), smoke Docker isolé (Z2M simulé), bascule `WEB_PORT` | **Validé** (machine de développement) |
| Builds d’images **linux/amd64** et **linux/arm64** (buildx / QEMU) | **Validé** en émulation |
| Migrations Supabase sur pile **locale** (`supabase start` / `db reset`) | **Simulation** — pas un projet cloud neuf |
| Raspberry Pi ARM64 réel + coordinateur USB réel + appairage | **Non validé** (pas de matériel de test disponible) |
| Push git / publication GHCR / déploiement | **Non fait** tant que le dépôt cible n’est pas confirmé et poussé |

---

## Ce que vous obtiendrez

1. Raspberry Pi OS 64 bits + Docker  
2. Home Domotics + PostgreSQL local + Mosquitto + Zigbee2MQTT  
3. **Votre** projet Supabase (Auth, RLS, files distantes)  
4. Interface web sur `http://<ip-du-pi>:<WEB_PORT>`  
5. Ouverture **volontaire** de l’appairage Zigbee → premier appareil  

La **découverte** lit l’inventaire Zigbee2MQTT ; elle **n’active jamais** l’appairage et **n’envoie aucune commande** physique.

### Usages Supabase dans le produit

| Composant | Rôle | Clé |
| --- | --- | --- |
| Serveur Pi (`RemoteCommandWorker`) | Relais : sync appareils/config/faits, traite `commands` / simulations / scénarios distants | **Secret** (`SUPABASE_SECRET_KEY`) dans `.env` uniquement |
| Android | Auth + RLS hors LAN | **Publishable** dans `mobile-config.properties` |
| Web React | API locale du Pi uniquement | **Aucune** clé Supabase |

---

## Matériel

- Raspberry Pi 4 (ou 5) 64 bits  
- Carte microSD neuve  
- Coordinateur Zigbee USB (`ember` ou `zstack`) + rallonge USB  
- Compte [supabase.com](https://supabase.com) (projet **neuf**, jamais celui d’un tiers)

---

## 1. Sur votre ordinateur — carte SD

1. [Raspberry Pi Imager](https://www.raspberrypi.com/software/) → **Raspberry Pi OS (64-bit)**  
2. SSH, utilisateur/mot de passe, Wi-Fi, fuseau  
3. Graver, démarrer, noter l’IP

---

## 2. Sur le Pi — Docker

```bash
sudo apt update && sudo apt upgrade -y
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker "$USER"
# reconnexion SSH
docker --version && docker compose version
```

---

## 3. Récupérer le package

```bash
git clone https://github.com/anthonychaussin/HomeDomotic.git
cd HomeDomotic
chmod +x scripts/*.sh
```

---

## 4. Accès à distance (optionnel)

Sans cette étape, l'interface web et l'app Android fonctionnent sur le Wi-Fi du foyer. Pour y accéder de l'extérieur, au choix :

- **votre propre VPS**, sans quota ni copie des données : [`deploy/relay/README.md`](deploy/relay/README.md) ;
- **Supabase**, décrit ci-dessous.

1. Créez un compte supabase.com et un **Personal Access Token** :  
   https://supabase.com/dashboard/account/tokens  
2. Sur le Pi (ou machine d’install) :

```bash
export SUPABASE_ACCESS_TOKEN=sbp_...     # jamais dans .env versionné / logs
export SUPABASE_ORG_ID=...               # `npx supabase orgs list`
# Option A — laisser le script créer le projet :
export SUPABASE_REGION=eu-west-3
export SUPABASE_PROJECT_NAME=homedomotic
# Option B — projet déjà créé dans le Dashboard :
# export SUPABASE_PROJECT_REF=abcdefghijklmnopqrts

./scripts/setup-supabase.sh
```

Le script : login CLI → create/link → `db push --remote` des migrations → écrit  
`SUPABASE_URL` + `SUPABASE_SECRET_KEY` dans `.env` (chmod 600) et  
`SUPABASE_URL` + `SUPABASE_PUBLISHABLE_KEY` dans `android/mobile-config.properties`.

3. Dashboard Auth (hors migrations) :  
   - Site URL ≈ `http://<ip-du-pi>:<WEB_PORT>`  
   - Redirect : `fr.homedomotic.mobile://auth`  
   - Provider Email  
4. Créez un utilisateur Auth, notez son UUID, puis :

```bash
export OWNER_USER_ID=<uuid-utilisateur>
export HOME_NAME='Maison'
./scripts/setup-supabase-home.sh   # écrit SUPABASE_HOME_ID
```

Migrations versionnées : `supabase/migrations/`. Config locale Auth : `supabase/config.jsonc`.

---

## 5. Coordinateur Zigbee

```bash
ls -l /dev/serial/by-id/
export ZIGBEE_DEVICE="/dev/serial/by-id/VOTRE_CLE"
```

Toujours `/dev/serial/by-id/...`. Jamais inventer un périphérique.

---

## 6. Install lecteur + démarrage

```bash
./scripts/install-reader.sh
# détecte ports libres (WEB_PORT / HTTPS_PORT), vérifie Zigbee + Supabase dans .env

docker compose -f compose.prod.yaml up -d --build
docker compose -f compose.prod.yaml ps
```

Images : `ghcr.io/anthonychaussin/homedomotic-server:${IMAGE_TAG}` et `…-web` (défaut `v0.1.0`).  
Si le tag n’existe pas encore sur GHCR, le **build local** prend le relais.

---

## 7. Premier accès

1. Lire `WEB_PORT` dans `.env`  
2. Ouvrir `http://<ip-du-pi>:<WEB_PORT>`  
3. Saisir `LOCAL_API_KEY`  
4. Autoriser l’association Zigbee depuis l’UI → appairer un appareil  

Ports LAN : `WEB_PORT`, `HTTPS_PORT`. **Non exposés** : 1883, 5432, 8081, UI Z2M.

---

## Dépannage

| Problème | Piste |
| --- | --- |
| Token Supabase invalide | Régénérer le PAT ; `export SUPABASE_ACCESS_TOKEN=...` (pas dans le dépôt) |
| Quota projets gratuits | Dashboard → supprimer un vieux projet ou plan supérieur ; ou créer le projet à la main + `SUPABASE_PROJECT_REF` |
| Région / create échoue | Changer `SUPABASE_REGION` (ex. `eu-west-1`) ou créer via Dashboard |
| Mot de passe DB link | Dashboard → Settings → Database → `SUPABASE_DB_PASSWORD` |
| Projet gratuit en pause | Dashboard → **Restore** après inactivité |
| Clé USB introuvable | `ls -l /dev/serial/by-id/` ; rallonge |
| Port déjà utilisé | `ss -ltnp 'sport = :8080'` ; `WEB_PORT=8888` dans `.env` ; relancer compose |
| Interface inaccessible | Pare-feu ; `WEB_PORT` ; `docker compose -f compose.prod.yaml ps` |

---

## Sauvegarde / restauration

```bash
docker compose -f compose.prod.yaml stop
tar czf homedomotic-backup-$(date +%F).tgz data/zigbee2mqtt .env android/mobile-config.properties
# + volumes Docker postgres_data / server_data / mqtt_data
```

Inclure aussi : ref projet Supabase, `SUPABASE_HOME_ID`, et (hors archive) un export Dashboard si vous devez recréer le cloud.  
**Ne jamais** committer `.env` ni `mobile-config.properties`.

```bash
# Arrêt (conserve données)
docker compose -f compose.prod.yaml down
# Suppression EXPLICITE des données locales — irréversible (accord humain requis)
docker compose -f compose.prod.yaml down -v
```

---

## Architecture

```text
Zigbee ↔ USB ↔ Zigbee2MQTT ↔ Mosquitto ↔ API ASP.NET ↔ PostgreSQL local
                                         ├─ nginx (WEB_PORT sur le LAN)
                                         └─ Relais Supabase (secret côté Pi)
Android ──LAN── HTTPS:HTTPS_PORT ──► API
       ──WAN── Auth + RLS (clé publishable)
```

---

## Licence

Distribué sous licence **MIT**. Voir [`LICENSE`](LICENSE). Copyright (c) 2026 Anthony Cyndora.
