# Home Domotics — installation clé en main

Pilotez vos objets **Zigbee** depuis un **Raspberry Pi** : interface web locale, découverte automatique, commandes limitées aux capacités déclarées par Zigbee2MQTT.  
Ce guide est le **parcours unique** pour un lecteur qui part d’une carte SD vierge. Pas besoin de Docker, Mosquitto, Zigbee2MQTT ni projet cloud déjà prêts.

> **Images Docker** : construites **sur votre Pi** (ou en CI). Elles **ne sont pas publiées** sur un registry. Accord de l’auteur requis avant toute publication.

Documentation technique / historique de développement : [`docs/developpement.md`](docs/developpement.md).  
Compatibilité appareils : [`docs/compatibilite-zigbee.md`](docs/compatibilite-zigbee.md).  
Android (optionnel) : [`deploy/ANDROID.md`](deploy/ANDROID.md).

---

## Ce que vous obtiendrez

1. Raspberry Pi OS 64 bits + Docker  
2. Home Domotics + PostgreSQL + Mosquitto + Zigbee2MQTT  
3. Interface web sur `http://<ip-du-pi>:<WEB_PORT>` (souvent `8080` ; un autre port si celui-ci est pris)  
4. Ouverture **volontaire** de l’appairage Zigbee → premier appareil visible avec son type (si identifiable) et **uniquement** ses commandes supportées  

La **découverte** lit l’inventaire Zigbee2MQTT ; elle **n’active jamais** l’appairage et **n’envoie aucune commande** physique.

---

## Matériel

- Raspberry Pi 4 (ou 5) 64 bits, alimentation 8 Go recommandée  
- Carte microSD neuve  
- Coordinateur Zigbee USB (ex. Sonoff Zigbee 3.0 USB Dongle Plus **V2** / ZBDongle-E → adaptateur `ember` ; dongle TI CC2652 → `zstack`)  
- Rallonge USB pour éloigner la clé du Wi-Fi du Pi  

---

## 1. Sur votre ordinateur — préparer la carte

1. Installer [Raspberry Pi Imager](https://www.raspberrypi.com/software/).  
2. Choisir **Raspberry Pi OS (64-bit)**.  
3. Dans les réglages avancés : activer **SSH**, définir utilisateur / mot de passe, Wi-Fi ou Ethernet, fuseau horaire.  
4. Graver la carte, l’insérer dans le Pi, démarrer, noter l’adresse IP (box / `raspberrypi.local`).

---

## 2. Sur le Pi — Docker

Connectez-vous en SSH, puis :

```bash
sudo apt update && sudo apt upgrade -y
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker "$USER"
# Déconnexion / reconnexion SSH pour prendre le groupe docker
docker --version && docker compose version
```

Vérification attendue : numéros de version Docker et Compose sans erreur.

---

## 3. Brancher et identifier le coordinateur Zigbee

Branchez la clé USB (idéalement via rallonge), puis :

```bash
ls -l /dev/serial/by-id/
```

**Copiez le chemin complet** (ex. `/dev/serial/by-id/usb-ITead_Sonoff_Zigbee_3.0_USB_Dongle_Plus_V2-if00-port0`).

- Utilisez **toujours** `/dev/serial/by-id/...` (stable).  
- **Ne choisissez pas** `/dev/ttyUSB0` au hasard.  
- Si la liste est vide : clé mal branchée, mauvais câble, ou pilote absent → corriger avant de continuer (l’install **échoue** volontairement).

Pour un dongle **ember** (ZBDongle-E) : rien à changer.  
Pour **zstack** : après l’étape 4, éditez `data/zigbee2mqtt/configuration.yaml` et mettez `adapter: zstack`, ou définissez `ZIGBEE_ADAPTER=zstack` dans `.env` avant `install-reader.sh`.

---

## 4. Récupérer le package et configurer

```bash
# Exemple : cloner le dépôt (remplacez par l’URL / archive que vous avez reçue)
git clone <url-du-depot> HomeDomotic
cd HomeDomotic

chmod +x scripts/install-reader.sh scripts/verify-zigbee-adapter.sh scripts/smoke-reader-sim.sh scripts/test-port-fallback.sh

# Indiquer le chemin by-id dans l’environnement ou dans .env après création
export ZIGBEE_DEVICE="/dev/serial/by-id/VOTRE_CLE"

./scripts/install-reader.sh
```

Le script :

- crée `.env` depuis `.env.example` si besoin  
- **génère** `DB_PASSWORD` et `LOCAL_API_KEY` s’ils sont vides  
- **détecte** si `WEB_PORT` / `HTTPS_PORT` sont déjà occupés (sans rien tuer) et **écrit** un port libre dans `.env`  
- **affiche** l’URL finale (`http://<ip>:<WEB_PORT>`)  
- **vérifie** `ZIGBEE_DEVICE` (échec net si introuvable)  
- amorce `data/zigbee2mqtt/configuration.yaml`  

Éditez `.env` si besoin (`TZ`, `WEB_PORT`, `HTTPS_PORT`). **Aucun secret dans le dépôt.**

### Supabase ?

| Usage | Supabase |
| --- | --- |
| Interface web locale + Zigbee + scénarios sur le Pi | **Non requis** |
| App Android **hors** du Wi-Fi domestique | Optionnel — **votre** projet |

Le parcours lecteur de ce README fonctionne **sans** Supabase. Pour le distant, créez un projet neuf, exécutez `supabase/schema.sql`, renseignez `SUPABASE_URL`, `SUPABASE_SECRET_KEY`, `SUPABASE_HOME_ID` dans `.env` (clé secrète **uniquement** sur le Pi). Détails : section plus bas + [`docs/developpement.md`](docs/developpement.md).

---

## 5. Démarrer

```bash
docker compose -f compose.prod.yaml up -d --build
docker compose -f compose.prod.yaml ps
```

Attendez que `db`, `mqtt`, `zigbee2mqtt`, `server`, `web` soient `running` / healthy.

**Tester le package localement (même commande)** — images construites sur la machine, **non poussées** :

```bash
docker compose -f compose.prod.yaml build
docker compose -f compose.prod.yaml up -d
```

CI GitHub Actions (`.github/workflows/build-images.yml`) construit AMD64+ARM64 avec Buildx/QEMU et **ne publie rien** (`push: false`).

---

## 6. Premier accès

1. Lire `WEB_PORT` dans `.env` (écrit par `install-reader.sh`, souvent `8080`).  
2. Depuis un navigateur du même réseau : `http://<ip-du-pi>:<WEB_PORT>`  
3. Saisir la valeur `LOCAL_API_KEY` (fichier `.env`)  
4. Vérifier le statut : MQTT connecté (Réglages / Accueil)

Ports publiés sur le LAN : **`WEB_PORT`** (web), **`HTTPS_PORT`** (HTTPS Android local, souvent `8443`).  
**Non exposés** : MQTT (1883), PostgreSQL (5432), API interne (8081), interface Zigbee2MQTT (désactivée).

---

## 7. Appairer un premier appareil Zigbee

1. Dans Home Domotics, ouvrez l’**autorisation d’association** (durée limitée, typiquement 60 s).  
2. Mettez l’appareil en mode association (notice fabricant ; réinitialisez-le s’il était lié à une autre passerelle).  
3. **Résultat attendu** : l’appareil apparaît tout seul, avec un type si le modèle / les exposes le permettent, et seulement les commandes wrables déclarées.  
4. Si le type est ambigu (« À vérifier »), choisissez le rôle manuellement.

La découverte seule ne publie **aucune** commande `set` et n’ouvre pas `permit_join`.

---

## Dépannage court

| Problème | Piste |
| --- | --- |
| Clé USB introuvable | `ls -l /dev/serial/by-id/` ; rallonge ; autre port ; vérifier `lsmod \| grep cp210x` (Sonoff) |
| Broker / MQTT inaccessible | `docker compose -f compose.prod.yaml logs mqtt server` ; `GET /api/status` avec en-tête `X-Local-Key` |
| Port déjà utilisé | Voir section ci-dessous |
| Interface inaccessible | Pare-feu Pi ; IP correcte ; `WEB_PORT` dans `.env` ; `docker compose -f compose.prod.yaml ps` (service `web`) |
| Appareil appairé absent | Logs `zigbee2mqtt` ; appareil réinitialisé ; fenêtre d’association encore ouverte ; inventaire `bridge/devices` |

### Port déjà utilisé (ex. 8080 pris)

Fréquent sur un Pi qui fait déjà tourner un autre service web.

1. **Voir qui occupe le port** (ne tue rien) :
   ```bash
   ss -ltnp 'sport = :8080'
   # ou :
   sudo lsof -nP -iTCP:8080 -sTCP:LISTEN
   ```
2. **Laisser `install-reader.sh` choisir** : relancez-le ; s’il détecte `8080` occupé, il écrit un port libre (`8081`, `8888`, …) dans `.env` (`WEB_PORT=…`) et affiche l’URL.
3. **Changer à la main** : éditez `.env` :
   ```bash
   WEB_PORT=8888
   HTTPS_PORT=8443   # idem si 8443 est pris
   ```
   puis :
   ```bash
   docker compose -f compose.prod.yaml up -d
   ```
4. **Ouvrir ensuite** : `http://<ip-du-pi>:<WEB_PORT>` (la valeur exacte est dans `.env`).

MQTT, PostgreSQL et Zigbee2MQTT **ne sont pas** publiés sur l’hôte : seuls `WEB_PORT` et `HTTPS_PORT` le sont.

---

## Mise à jour, sauvegarde, arrêt

```bash
# Mise à jour du code puis rebuild
git pull   # si vous suivez git
docker compose -f compose.prod.yaml up -d --build

# Sauvegarde (sans réappairer) : volumes Docker + dossier data/zigbee2mqtt
docker compose -f compose.prod.yaml stop
tar czf homedomotic-backup-$(date +%F).tgz data/zigbee2mqtt .env
# + volumes postgres_data / server_data (docker volume) selon votre procédure

# Arrêt (conserve les données)
docker compose -f compose.prod.yaml stop

# Désinstallation des conteneurs (conserve volumes + data/)
docker compose -f compose.prod.yaml down

# Suppression EXPLICITE des données (réseau Zigbee + base) — irréversible
docker compose -f compose.prod.yaml down -v
rm -rf data/zigbee2mqtt
```

---

## Supabase (optionnel — accès distant)

1. Créer **votre** projet sur supabase.com (jamais celui d’un tiers).  
2. SQL Editor : coller / exécuter [`supabase/schema.sql`](supabase/schema.sql).  
3. Créer le foyer (requête commentée en fin de fichier), noter l’`id`.  
4. `.env` : `SUPABASE_URL`, `SUPABASE_SECRET_KEY` (Pi uniquement), `SUPABASE_HOME_ID`.  
5. `docker compose -f compose.prod.yaml up -d server`  
6. Android : clé **publishable** seule, dans `mobile-config.properties` local (non versionné). Voir [`deploy/ANDROID.md`](deploy/ANDROID.md).

Auth : activer Email dans Supabase ; redirect URL `fr.homedomotic.mobile://auth` pour l’app. RLS dans `schema.sql` limite l’accès au foyer.

---

## Architecture (rappel)

```text
Zigbee ↔ USB ↔ Zigbee2MQTT ↔ Mosquitto ↔ API ASP.NET ↔ PostgreSQL
                                         └─ nginx (conteneur :8080) ← publié en WEB_PORT sur le LAN
```

Fichiers packaging : `compose.prod.yaml`, `deploy/`, `scripts/install-reader.sh`, `.env.example`, `.github/workflows/build-images.yml`.  
L’ancien `compose.yaml` (profil `pi`, réseau `host`) reste pour les installs historiques ; **le parcours lecteur utilise `compose.prod.yaml`**.

---

## Sécurité

- Pas de redirection de ports box vers Internet.  
- Secrets générés à l’install, absents du dépôt.  
- MQTT anonyme **uniquement** sur le réseau Docker interne.
