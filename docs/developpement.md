# HomeDomotic

L'[audit technique et UI/UX](AUDIT.md) présente les améliorations déjà appliquées et les prochaines optimisations classées par priorité. L'interface web locale et l'application Android partagent le même principe : profils objet (`Light`, `Sensor`, `Cover`, `Switch`, `Generic`), navigation Accueil / Maison / Scénarios / Plus, Accueil par pièces et panneau de contrôle riche (luminosité en %, blanc, couleur RGB). Sur le web (`wwwroot/profiles.js` + `app.js`), un clic sur la pastille ou le nom ouvre un dialogue de pilotage ; la page Éclairage séparée a disparu. Sur Android, un tap sur l'icône ouvre la feuille rapide et le nom ouvre la fiche. Les scénarios guidés et l'éditeur JSON avancé restent accessibles pour les règles complexes.

Service C# pour Raspberry Pi 4. Zigbee2MQTT pilote la clé Sonoff Zigbee 3.0 USB Dongle Plus V2 et publie sur MQTT ; ASP.NET Core découvre les appareils, exécute les actions et les scénarios. PostgreSQL garde les données locales. En option, le Pi synchronise les appareils vers Supabase et traite les commandes écrites par une application mobile.

## Vision et périmètre

HomeDomotic vise à piloter et observer les objets Zigbee d'un foyer depuis un Raspberry Pi, avec une interface locale utilisable sans service cloud. La synchronisation Supabase est facultative : elle permet à l'application Android de consulter les appareils et de demander des actions à distance, tandis que le Pi reste le point de contact avec le réseau Zigbee. Le projet est aujourd'hui un prototype fonctionnel pour un foyer et des équipements de test ; il ne fournit pas encore les garanties nécessaires au pilotage d'équipements critiques.

## Architecture

```text
Objets Zigbee ↔ clé USB ↔ Zigbee2MQTT ↔ broker MQTT ↔ serveur ASP.NET Core
                                                      ├─ PostgreSQL local : appareils, scénarios, événements et résumés horaires
                                                      ├─ interface web et API locales : consultation, association, actions
                                                      └─ relais facultatif ↔ Supabase ↔ application Android
```

- `src/HomeDomotic.Domain/` contient les règles métier et la validation ; `src/HomeDomotic.Application/` orchestre les commandes et les automatisations derrière des interfaces. `src/HomeDomotic.Infrastructure/` fournit PostgreSQL, MQTT, Supabase, météo et présence réseau. `src/HomeDomotic.Server/` expose l'API et héberge les traitements. Les références .NET pointent vers le cœur.
- `android/` contient le client Kotlin natif avec interface Jetpack Compose. Sur le Wi-Fi domestique, il découvre le Pi par mDNS et utilise son API HTTPS après association. Hors du LAN, il utilise Supabase Auth et une clé *publishable* ; son cache SQLite conserve les éditions sans connexion et Android Keystore protège le jeton de renouvellement de la session Supabase.
- `shared/labels.json` est la source unique des libellés / icônes de déclencheurs et d’actions (web `GET /api/labels`, Android assets). Après modification, lancer `scripts/sync-labels.ps1`. L’amorce « flow cards » est exposée par `GET /api/flow-cards`.
- `shared/scenario-steps.json` est le catalogue des étapes de scénario (champs, bornes, phrases) qui pilote les éditeurs web et Android ; servi par `GET /api/scenario-steps`, synchronisé par le même script. Voir `shared/README.md`.
- `supabase/schema.sql` définit les tables et politiques RLS du relais distant. Le Pi y synchronise les appareils, les résumés horaires, les configurations, les modèles de scénarios et les informations utiles à l'application ; les événements détaillés restent en local.
- `compose.yaml`, `mosquitto.conf` et `zigbee2mqtt/` configurent PostgreSQL, MQTT, Zigbee2MQTT et le serveur sur le Pi. La base PostgreSQL de Docker est distincte du projet Supabase.

Sur l'Accueil web, les appareils sont regroupés par pièce (via les `assignment` du plan) avec un résumé lisible et un panneau de commandes selon le profil : ON/OFF, luminosité en %, blanc et couleur pour les ampoules ; OPEN/STOP/CLOSE, position et tilt pour les volets ; mesures en lecture seule pour les capteurs. Si les capacités Zigbee sont vides, les contrôles sont estimés depuis l'état. Une commande JSON avancée reste disponible dans le panneau. L'API `POST /api/actions` et ces contrôles confirment la publication MQTT, pas le mouvement ou l'état physique ; vérifier ensuite l'état remonté. Le bouton « Supprimer l'appareil » (dans le panneau) retire d'abord l'appareil de Zigbee2MQTT s'il y est encore associé, puis efface sa fiche, son historique local et son affectation de pièce. Pour un appareil déjà absent de Zigbee2MQTT, seule la fiche locale est effacée. Le relais supprime ensuite la fiche et l'historique distant lorsque Supabase est accessible. Les scénarios qui citent l'appareil ne sont pas supprimés automatiquement : les examiner avant de les réactiver.

Pour les deux volets Profalux du salon et de la chambre, l’affectation de chaque moteur porte `coverPositionScale: "closure"`. Avec leur configuration Zigbee2MQTT actuelle, la position remontée représente le pourcentage de fermeture : 0 % ouvert, 100 % fermé. Le texte Zigbee brut peut indiquer respectivement `CLOSE` et `OPEN`. Le web et Android utilisent la position pour ces seuls moteurs. Une position intermédiaire isolée est affichée comme partiellement ouverte ; deux observations rapprochées permettent d’indiquer temporairement le sens du mouvement. Les commandes de position utilisent le même pourcentage de fermeture. Une publication ne garantit pas la position physique ; la dernière télémétrie et les données brutes restent disponibles pour les scénarios.

La position remontée par ces moteurs est fiable (mesurée le 18/12/2026) ; seul le champ `state` de Zigbee2MQTT est trompeur. Le moteur du salon a un sens de rotation inversé par construction. Avant toute action sur un volet (dépannage, réglage, télécommande), lire [Volets Profalux : référence et dépannage](../PROFALUX_ASSOCIATION.md) : jamais d'appui sur `R` ni de reset long du moteur sans accord explicite du propriétaire.

Une commande distante suit le trajet Android → `public.commands` → relais du Pi → MQTT → Zigbee2MQTT. Son statut `done` signifie que la publication MQTT a réussi, pas que l'appareil a appliqué l'action. Une commande restée `processing` plus de 60 secondes est reprise automatiquement, au plus trois essais en comptant le premier. Un arrêt entre la publication MQTT et l'enregistrement de `done` peut répéter l'action. Les états et l'historique suivent le trajet inverse ; seuls les résumés horaires sont envoyés à Supabase.

Les capacités pilotables proviennent de `definition.exposes` de Zigbee2MQTT, sont stockées en PostgreSQL local et synchronisées dans `devices.capabilities` sur Supabase. Android ne propose des commandes que pour les propriétés annoncées en écriture. Le nom personnalisé se modifie seulement en connexion directe au Pi et est ensuite synchronisé vers Supabase. Les plages de confort sont enregistrées dans `room.data.comfort` avec `temperature` et `humidity`, chacune contenant `min` et `max` ; les courbes montrent les zones basses, recommandées et hautes. Sans réglage, l'application propose 18–21 °C pour le séjour, 16–19 °C pour la chambre, 20–23 °C pour la salle de bains utilisée, 16–20 °C pour l'entrée et 30–50 % d'humidité dans les pièces intérieures ; la terrasse n'a pas de valeur par défaut.

Ces valeurs initiales suivent les conseils de [l'ADEME pour le chauffage](https://agirpourlatransition.ademe.fr/particuliers/amenager-maison/chauffer/bons-gestes-chauffage-plus-economique) et de [l'EPA pour l'humidité intérieure](https://www.epa.gov/indoor-air-quality-iaq/care-your-air-guide-indoor-air-quality). Elles sont réglables pour chaque pièce et ne déclenchent aucune commande.

Le lancement manuel d'un scénario utilise `POST /api/automations/{id}/run` sur le Pi ou la file `public.scenario_run_requests` à distance. Il exécute les actions sans tester le déclencheur ni les conditions, même lorsque l'automatisme est désactivé. L'utilisateur confirme les actions et peut annuler une demande distante tant qu'elle est `pending`. Elle n'expire pas hors ligne. Le Pi refuse un scénario modifié ou supprimé depuis la confirmation. Une demande déjà prise en charge n'est pas rejouée automatiquement : si le Pi s'interrompt, le statut devient `uncertain` après 60 secondes et l'utilisateur doit vérifier les appareils avant de relancer. `published` désigne la publication des actions, sans confirmation de l'état physique.

Pour activer les nouvelles fonctions distantes, appliquer d'abord la migration additive de `supabase/schema.sql` sur un projet de développement et vérifier RLS avec deux foyers, puis déployer le serveur du Pi et enfin installer l'APK Android. L'application peut encore lire les appareils si la colonne `capabilities` n'est pas présente, mais le relais et les demandes de lancement manuel exigent le nouveau schéma. Ne pas appliquer ce SQL directement au projet de production pour une simple vérification.

Le relais interroge les commandes et les simulations toutes les 3 secondes. Il synchronise la configuration au plus toutes les 12 secondes, et les appareils et faits au plus toutes les 15 secondes lorsqu'aucune erreur ne survient. Les autres résumés horaires sont vérifiés toutes les 5 minutes ; les résumés de température et d'humidité attendent la fin de leur heure, puis ne sont envoyés qu'une fois si la mesure a varié. Une erreur sur l'une de ces étapes n'interrompt pas les autres. Ces délais ne constituent pas une notification temps réel.

## Contraintes et objectifs

- Garder le pilotage local opérationnel quand Supabase est indisponible. La clé secrète Supabase reste sur le Pi ; Android n'embarque que la clé *publishable*. Ne pas exposer l'API locale directement à Internet.
- Les scénarios horaires et solaires sont évalués depuis PostgreSQL et les coordonnées locales, même si Internet est coupé. Les conditions météo exigent une prévision de moins de deux heures.
- Préserver le contrat entre les composants : identifiants et propriétés des appareils, formats JSON des commandes, sujets MQTT et accès RLS au foyer de l'utilisateur. Une évolution de ce contrat demande une vérification du serveur, du schéma et du client Android.
- Respecter les limites de conservation actuelles : événements détaillés pendant 30 jours en local, résumés horaires pendant deux ans en local, sans export des événements détaillés vers Supabase.
- Prioriser la fiabilité et la sécurité : confirmer l'état réellement appliqué par l'appareil, éviter les doublons lors des reprises, ajouter des règles pour les équipements sensibles et un journal d'audit. Ces garanties restent des objectifs futurs.

Les instructions destinées aux agents IA se trouvent dans `AGENTS.md` à la racine et dans chaque projet C#, ainsi que dans `android/`, `supabase/` et `zigbee2mqtt/`.

## Développement sur PC

Prérequis : .NET 11 SDK et Docker. Copier `.env.example` vers `.env` et choisir `DB_PASSWORD` et `LOCAL_API_KEY`. Puis :

```powershell
docker compose up -d db mqtt
# Prérequis : DB_PASSWORD et LOCAL_API_KEY déjà définis dans la session (ex. depuis .env)
if (-not $env:DB_PASSWORD -or -not $env:LOCAL_API_KEY) { throw 'Définir DB_PASSWORD et LOCAL_API_KEY' }
$env:ConnectionStrings__Local = "Host=localhost;Database=homedomotic;Username=homedomotic;Password=$($env:DB_PASSWORD)"
dotnet run --project src/HomeDomotic.Server --urls http://localhost:8080
```

Ouvrir http://localhost:8080 et saisir `LOCAL_API_KEY`. Sur Windows, le dongle Zigbee USB apparaît souvent comme un port `COMx` (le numéro change après rebranchement ; vérifier dans le Gestionnaire de périphériques). Zigbee2MQTT peut être installé localement sous `.local/zigbee2mqtt` avec une configuration séparée pointant vers ce port et un MQTT local. Pour le relancer :

Dans Réglages, « Utiliser la position de cet appareil » demande l'autorisation de géolocalisation au navigateur, puis enregistre les coordonnées et le fuseau horaire pour la météo et le soleil. Cette fonction exige HTTPS ou `localhost` ; la saisie manuelle reste disponible. Si la synchronisation distante est activée, cette configuration du foyer y est également synchronisée.

Dans Pièces, un tracé SVG simplifié des murs, portes et cinq zones principales est affiché sur le canevas `100 × 80,2`. Le plan fourni, tourné de 180° à l'affichage, reste accessible comme référence. Le bouton « Créer les 5 pièces du plan » enregistre leurs polygones éditables dans la configuration locale. L'espace bureau est inclus dans la chambre. Pour placer un équipement, choisir l'appareil et son type (ampoule, capteur, prise connectée, volet, chauffage ou autre), puis cliquer sur le plan. Son affectation conserve la pièce et une position `[x, y]` facultative dans la configuration locale ; les affectations existantes sans position restent valides et peuvent être placées ensuite. Cliquer sur un repère ou sur « Déplacer » pour modifier son emplacement. Le type et la pièce enregistrés servent aux scénarios ; placer un repère n'envoie aucune commande Zigbee.

Dans le panneau d'un appareil, « Renommer » attribue un nom local de 1 à 80 caractères. L'API `PUT /api/devices/{id}/name` reçoit `{ "name": "Lampe du salon" }` sous l'authentification locale habituelle. Le nom personnalisé est conservé séparément du nom découvert via Zigbee2MQTT : une nouvelle découverte ne l'efface pas. L'API des appareils, les menus et la synchronisation distante affichent ce nom, tandis que l'identifiant Zigbee reste inchangé pour les commandes.

Les ouvertures sont enregistrées dans la configuration de leur pièce avec leur type, position et azimut en degrés (0 = nord, 90 = est). La fenêtre du séjour sur la terrasse est marquée à l'est et son orientation peut être corrigée dans « Fenêtres et exposition ». Cette donnée est disponible pour de futurs scénarios liés au soleil, à la météo ou au chauffage ; elle ne modifie pas encore la régulation thermique.

```powershell
cd .local/zigbee2mqtt
pnpm start
```

Le réseau Zigbee de test a démarré avec une ampoule ADEO ENKI LEXMAN Gdansk et un détecteur 4-en-1 Lexman ADEO 83633205. Dans l'interface HomeDomotic, cliquer « Autoriser l’association (60 s) », puis mettre chaque nouvel objet en mode association selon sa notice. Un objet lié à une autre passerelle doit généralement être réinitialisé avant de rejoindre ce réseau. La sauvegarde du coordinateur, la base Zigbee et l'état des appareils ont été copiés dans `zigbee2mqtt/` pour préparer le transfert vers le Pi. Si d'autres objets sont associés sur Windows, recopier `coordinator_backup.json`, `database.db` et `state.json` depuis `.local/zigbee2mqtt/data` avant de déplacer la clé. Ces fichiers contiennent des secrets réseau et sont exclus de Git ; les transférer avec le projet sans les publier.

Pour vérifier le code sans commander un appareil : `dotnet build HomeDomotic.slnx -p:UseAppHost=false`, puis `dotnet test HomeDomotic.slnx -p:UseAppHost=false`. Le test PostgreSQL s'active avec `HOMEDOMOTIC_TEST_DB` pointant vers une base de test dédiée. Sur Windows, `UseAppHost=false` évite le verrou de l'exécutable si le serveur est déjà lancé.

### Intégration MCP locale

Le serveur expose un endpoint MCP *Streamable HTTP* à `/api/mcp` (par exemple `http://localhost:8080/api/mcp`). Configurer le client MCP avec l'en-tête `X-Local-Key` contenant la valeur locale de `LOCAL_API_KEY`. Sur le réseau domestique, utiliser HTTPS sur le port configuré par `LOCAL_HTTPS_PORT` et vérifier le certificat local comme pour l'application Android. Ne pas exposer ce port à Internet ni enregistrer la clé dans un fichier suivi.

Les outils MCP permettent de consulter le statut MQTT, les appareils, l'historique horaire et la configuration, et de publier une propriété d'appareil via `set_device_property`. Ce dernier outil a un effet physique possible : il reprend la validation et la publication de `/api/actions`. Sa réponse indique seulement que MQTT a accepté la publication ; consulter ensuite l'état remonté par l'appareil pour connaître le résultat réel. Le fonctionnement MCP reste local et ne dépend pas de Supabase.

## Raspberry Pi 4

Installer Raspberry Pi OS 64 bits et Docker avec Compose. Brancher la clé via une rallonge USB et identifier son chemin stable :

```bash
ls -l /dev/serial/by-id/
```

Sur la clé Sonoff de test, le pilote Linux `cp210x` est chargé automatiquement et crée `/dev/ttyUSB0` ; aucun pilote téléchargé n'est nécessaire. Vérifier `lsmod | grep cp210x` et `ls -l /dev/ttyUSB0` si le port n'apparaît pas. Utiliser le lien `/dev/serial/by-id/` dans `ZIGBEE_DEVICE`, car le numéro `ttyUSB` peut changer. Si le compte SSH n'appartient pas au groupe Docker, préfixer les commandes Compose par `sudo`.

Pour conserver les associations créées sur le PC, arrêter Zigbee2MQTT sur le PC avant le transfert, puis copier par SSH `coordinator_backup.json`, `database.db` et `state.json` depuis sa configuration active vers `zigbee2mqtt/` sur le Pi. Conserver une sauvegarde de ces trois fichiers et ne pas réinitialiser la clé. Ces fichiers et `.env` contiennent des secrets : limiter leurs droits d'accès et ne pas les publier.

Copier `.env.example` vers `.env`, renseigner `ZIGBEE_DEVICE`, `DB_PASSWORD` et `LOCAL_API_KEY`, puis démarrer :

```bash
docker compose --profile pi up -d --build
```

Ou, depuis une machine de développement qui peut joindre le Pi : `scripts/redeploy-pi.sh` (sync `src` + `web` puis `docker compose --profile pi up -d --build server web`).

**Architecture web (depuis la migration React)** : deux conteneurs `profile pi` —

- `web` (nginx, arm64) écoute **`:8080`** : SPA Vite/React/TypeScript/Tailwind/HeroUI + reverse proxy `/api` ;
- `server` (ASP.NET) écoute HTTP **`:8081`** (API pure) et HTTPS **`:8443`** (association Android). Les pages vanille `wwwroot/*.html` ont été retirées ; l’ancienne UI est archivée dans `web/legacy-vanilla/` pour référence.

Construire **sur le Pi** (natif arm64). La construction .NET utilise le réseau de l'hôte pour NuGet ; PostgreSQL, MQTT et Zigbee2MQTT restent sur le réseau Docker. Si NuGet échoue, vérifier `https://api.nuget.org/v3/index.json`.

Sur le Pi : `sudo docker compose --profile pi ps` et `sudo docker compose --profile pi logs --tail=100 zigbee2mqtt server web`. `GET /api/status` avec `X-Local-Key` doit indiquer `mqttConnected: true`. Une mesure du capteur doit apparaître dans Accueil ; une commande lumière n’est confirmée que par l’état **remonté**.

Ouvrir `http://<adresse-du-pi>:8080` (React). Routes utiles : `/`, `/maison`, `/scenarios`, `/energie`, `/plus/*`. `/energie.html` redirige vers `/energie`. L'UI Zigbee2MQTT est désactivée ; l'association Zigbee s'ouvre 60 s depuis HomeDomotic. Adaptateur `ember` (ZBDongle-E V2) ; sinon `zstack` dans `zigbee2mqtt/configuration.yaml`.

Les services `server` et `web` utilisent le réseau `host` sur Linux. PostgreSQL et MQTT restent sur `127.0.0.1`. Dans « Réseau », associer un téléphone (IPv4 + MAC Wi-Fi) ; réservation DHCP recommandée. Sondes LAN 30 s / découverte 5 min ; seuls les passages à `absent` après délai déclenchent un départ.

Ne pas exposer 8080 ni 8443 sur Internet. MQTT anonyme uniquement sur le réseau Docker et `127.0.0.1`.

### Accès Android sur le Wi-Fi

Le service Docker ouvre aussi HTTPS sur le port 8443. Le certificat propre au Pi est créé au premier démarrage dans le volume `server_data` : conserver ce volume lors des mises à jour, car un nouveau certificat invalide les associations des téléphones. Installer `avahi-daemon` sur le Pi, puis copier [`deployment/homedomotic.service`](deployment/homedomotic.service) vers `/etc/avahi/services/homedomotic.service` et redémarrer Avahi. Autoriser 8443 uniquement sur le LAN ; ne publier ni 8080 ni 8443 sur Internet.

Depuis un navigateur du réseau local, ouvrir `http://<adresse-du-pi>:8080`, saisir `LOCAL_API_KEY`, puis aller dans « Réglages » → « Association Android locale » → « Créer un code ». Sur Android, connecté au même Wi-Fi, saisir le code à huit chiffres et **comparer l'empreinte SHA-256 affichée sur le Pi** avant de toucher « Associer au Pi ». Le pare-feu du Pi doit autoriser les ports 8080 (interface web) et 8443 (application Android) uniquement depuis le LAN ; un port 8443 bloqué peut laisser le Pi visible par découverte réseau tout en empêchant l'association. Le code expire après cinq minutes et dix essais ; chaque téléphone possède un jeton distinct, révocable depuis l'interface du Pi. Le téléphone vérifie le certificat mémorisé à chaque accès et l'association ne fonctionne que si le Pi voit directement son adresse sur son réseau local. Le mode local fonctionne même avant toute connexion Supabase. Les éditions faites dans ce mode sont enregistrées sur le Pi, puis relayées vers Supabase lorsque Internet revient.

Dans l'application Android, la fiche d'un appareil permet de le supprimer lorsqu'elle est connectée au Pi local : confirmation, oubli Zigbee, retrait du plan, puis synchronisation distante. Hors Wi-Fi, la suppression n'est pas proposée. « Plus » → « Ajouter un appareil » ouvre l'association Zigbee pendant 60 secondes si le Pi local et MQTT sont accessibles. L'application suit l'apparition d'un nouvel identifiant d'appareil ; fermer le suivi ne ferme pas immédiatement la fenêtre Zigbee, qui expire d'elle-même. Cette association est distincte de l'association du téléphone au Pi. L'application n'ouvre pas la fenêtre Zigbee depuis Supabase hors du Wi-Fi domestique.

« Accueil » regroupe les appareils par pièce (via les `assignment` du plan) et propose une feuille de contrôle selon le profil : lumières Lexman RGB (alimentation, luminosité %, température de blanc, couleur), capteur 4-en-1 Lexman (mesures en lecture seule), volets Profalux (OPEN/CLOSE/STOP, position %, tilt si exposé). Le fond des cartes ampoule suit couleur et intensité (gris si éteint). Le rôle `remote` (« Télécommande masquée »), éditable depuis la fiche appareil comme sur le web, retire l'objet de l'Accueil. Si `devices.capabilities` est vide, l'application estime les contrôles depuis l'état Zigbee. « Maison » affiche le tracé de l'appartement ; le bouton de création ajoute les pièces manquantes du plan. « Mesures » (depuis Accueil ou Plus) affiche les résumés horaires de température et d'humidité. Les scénarios s'affichent comme sur le web (voir « Éditer un scénario ») et peuvent être épinglés sur l'accueil. Hors connexion, les appareils et configurations mis en cache restent consultables, tandis que les courbes demandent le Pi ou Supabase.

Après une connexion Supabase, le jeton de renouvellement chiffré est conservé dans le stockage privé Android ; l'application restaure la session au démarrage et propose une déconnexion dans « Plus ». Une session révoquée ou expirée exige une nouvelle connexion. Le Pi local reste prioritaire lorsqu'il est joignable. Le projet Android compile avec le SDK Android 37 (`compileSdk`) et cible toujours Android 36 (`targetSdk`).

Zigbee2MQTT publie maintenant la disponibilité des appareils. Pour une affectation au rôle « lumière », `offline` est présenté comme `OFF` avec « alimentation probablement coupée » ; cette cause reste une hypothèse, car une perte radio donne le même signal. La dernière valeur rapportée est conservée et une nouvelle télémétrie est attendue après `online`. Un volet hors ligne garde sa dernière position et affiche seulement sa disponibilité. Le changement de valeur effective d'une lumière déclenche les scénarios `device.changed`.

## Supabase

1. Créer un projet Supabase et un utilisateur via Supabase Auth.
2. Exécuter `supabase/schema.sql` dans l'éditeur SQL.
3. Créer le foyer avec la requête commentée en fin de fichier, puis copier son `id`.
4. Dans `.env` du Pi, renseigner `SUPABASE_URL`, `SUPABASE_SECRET_KEY` et `SUPABASE_HOME_ID`. Redémarrer `server`.

Pour les invitations et la récupération de mot de passe, ajouter `fr.homedomotic.mobile://auth` dans **Authentication → URL Configuration → Redirect URLs** du projet Supabase. Ouvrir l'e-mail sur le téléphone avec l'application installée ; celle-ci reçoit le lien et permet de définir le mot de passe. Une invitation déjà ouverte avec l'ancienne URL `http://localhost:3000` peut avoir confirmé le compte sans permettre de définir le mot de passe : utiliser alors « Définir ou réinitialiser le mot de passe » dans l'application. L'interface web locale du Pi continue à utiliser `LOCAL_API_KEY` et ne dépend pas de ce compte Supabase.

La clé secrète va **uniquement** sur le Pi. L'application Android utilisera la clé **publishable** et la session de l'utilisateur ; les politiques RLS limitent sa lecture et son écriture à son foyer. La commande est insérée dans `commands` avec `home_id`, `device_id`, `property` et `value` (par exemple `"ON"`). Pour l'ampoule associée, `brightness` accepte 0 à 254, `color_temp` accepte 153 à 370 (valeur plus élevée = blanc plus chaud), et `color` accepte `{"hex":"#RRGGBB"}`. Le Pi interroge la file toutes les 3 secondes, marque `processing`, publie via MQTT puis marque `done` ou `failed`. `done` confirme la publication MQTT, pas encore l'état physique de l'appareil. Une revendication expirée après 60 secondes est retentée, au plus trois essais en comptant le premier. Une interruption entre publication MQTT et `done` peut répéter la publication ; le système ne garantit pas une livraison exactement une fois.

La table `metric_hourly` reçoit les résumés horaires des variations. Pour la température et l'humidité, le Pi attend la fin de l'heure avant d'envoyer au plus un résumé par appareil et par propriété, uniquement si la mesure a changé (`change_count>0`). Les relevés inchangés restent uniquement sur le Pi. Les autres résumés conservent leur cadence de synchronisation de 5 minutes. Les événements détaillés ne sont jamais envoyés à Supabase. Les états courants et leur disponibilité ne sont synchronisés que lorsqu'ils changent. `config_items` partage les règles et réglages entre le Pi et Android ; `runtime_facts` permet d'afficher présence réseau, météo et soleil ; `simulation_requests` demande au Pi d'évaluer un scénario sans action. Pour une installation existante, réexécuter `supabase/schema.sql` avant de déployer le nouveau serveur : il ajoute notamment `availability`, `state_fresh` et `capabilities` à `devices`. Sans la colonne `capabilities`, Android ne reçoit aucun contrôle writable depuis Supabase (repli possible depuis l'état pour les ampoules déjà synchronisées).

## Éditer un scénario

Web (`/scenarios`) et Android partagent la même vue, construite depuis `shared/scenario-steps.json` :

- **Liste** : une phrase résumé par scénario (« Quand…, si…, alors… »), filtres Actifs / Tous / Désactivés / Archivés, interrupteur d'activation et bouton Lancer.
- **Timeline** Quand / Si / Alors : chaque étape s'ouvre dans un panneau (web) ou une feuille (Android) avec des champs guidés (appareils groupés par pièce, mesure et valeur selon les capacités, curseurs en %). Les actions se réordonnent (↑ ↓), se dupliquent, s'insèrent entre deux autres et peuvent porter une condition « seulement si » (`when`). Les conditions forment un arbre « toutes / au moins une / pas ».
- **Sans perte** : l'éditeur modifie l'arbre JSON en place. Les clés inconnues sont gardées ; une étape d'un type inconnu s'affiche « Étape avancée » et s'édite en JSON, seule. À l'enregistrement : `schemaVersion: 1`, `triggers[]` + `trigger`, `conditions` en objet.
- **Tester** : `POST /api/simulate` avec un événement synthétique du déclencheur choisi ; indique si le déclencheur est reconnu, quelle condition bloquerait en ce moment (encadrée dans la timeline) et les actions prévues. Les gardes « seulement si » ne sont pas évaluées par le test.
- **Que s'est-il passé ?** : `GET /api/automations/{id}/history` fusionne les exécutions enregistrées, les déclenchements bloqués par une condition et l'attente en cours (« ⏳ En attente ici » sur l'action). Les blocages sont gardés en mémoire (`AutomationHistoryBuffer`, 30 par scénario, répétitions regroupées sur 5 min) et disparaissent au redémarrage du Pi ou quand le scénario est modifié depuis le web ou Android sur le réseau local (une modification relayée par Supabase ne les efface pas). Sur Android, l'historique demande le Wi-Fi du foyer.
- Les scénarios legacy « pièce active » / « éteindre si vide » sont signalés comme ignorés par le moteur.

## Capteur 4-en-1 et scénarios

Le capteur Lexman/ADEO 83633205 remonte `occupancy` (présence), `temperature` (°C), `humidity` (%), `illuminance` (lx), `battery` (%), ainsi que `tamper` et `battery_low`. Sa configuration Zigbee prévoit un rapport de température au plus tard toutes les heures lorsqu'il est joignable. Le serveur conserve un point horaire pour chaque rapport reçu, même si la température est identique. Une heure sans rapport reste vide : le serveur ne fabrique pas de mesure à partir de la dernière valeur connue. Les comparaisons numériques acceptent `>`, `≥`, `<`, `≤`. Pour une mesure Zigbee, une règle se déclenche uniquement quand la valeur entre dans la condition ; un rapport identique ne relance pas l'action.

Les assistants « retour si sombre », « départ », « réveil lumineux », « volets au soleil », « volets de chambre après présence au salon » et « chauffage selon la météo » produisent des **scénarios ordinaires**. Rien n'est installé automatiquement. Chaque scénario possède un déclencheur (ou plusieurs via `triggers`, logique **OU**), des conditions `all`/`any`/`not` (**ET** au niveau `all`) et plusieurs actions séquentielles. Le champ historique `trigger` reste accepté et, avec `triggers`, doit décrire le premier élément. On peut ensuite le modifier, le dupliquer, le désactiver, le simuler ou le supprimer depuis les deux interfaces. Les scénarios des volets et du chauffage sont créés désactivés jusqu'à l'association des appareils. L'éditeur JSON donne accès à tous les paramètres ; voici un exemple :

```json
{
  "schemaVersion": 1,
  "name": "Éclairer quand il fait sombre",
  "enabled": true,
  "trigger": {"kind": "device.changed", "deviceId": "ID_CAPTEUR", "property": "occupancy", "operator": "eq", "value": true},
  "conditions": {"all": [
    {"kind": "device.value", "deviceId": "ID_CAPTEUR", "property": "illuminance", "operator": "lt", "value": 30}
  ]},
  "actions": [{"kind": "room.lights", "roomId": "UUID_PIECE", "state": "ON"}]
}
```

Pour un équipement Wi-Fi, l’option `enterOnFirstSeen: true` de sa configuration `network_device` permet de traiter aussi la première identification positive comme une arrivée.

Un appareil réseau avec `monitorQuietDeparture: true` produit `network.quiet_departure` après au moins 15 minutes d’absence observée depuis le premier contrôle manqué. Une interruption de surveillance recommence ce délai. La condition `home.quiet` exige des capteurs de présence joignables, au repos, sans changement depuis 15 minutes. La dernière présence réseau identifie le départ et empêche sa répétition. L’action `cover.close_unless_closed` est prévue pour un volet explicitement identifié dont la position 100 signifie fermé.

La règle d’apport solaire utilise `solar.check` chaque minute avec une clé unique par date locale. La condition `cover.sun_gain` et l’action `cover.open_for_sun` vérifient le jour solaire, le mode du foyer, la présence réseau (90 s), la disponibilité et la position du volet. La météo Open-Meteo doit dater de 30 minutes au plus, avec au plus 35 % de couverture nuageuse et au moins 150 W/m² de rayonnement global. À partir du lever + 1 h, la détection `occupancy=true` du capteur désigné **depuis le lever solaire** (et pas avant : un passage nocturne ne compte pas) et depuis le début du séjour Wi-Fi courant autorise aussi l’ouverture indépendamment de la météo. La branche ensoleillée est activée par volet avec `allowSun`. Une commande manuelle du volet ou une hausse du pourcentage de fermeture observée depuis le lever bloque l’ouverture pour la journée.

Une action `session.set` enregistre un booléen persistant pour un `sessionId` (UUID). La condition `session.active` teste ce même booléen, initialement faux. Des règles complémentaires peuvent ainsi réserver une extinction à une séance démarrée par leur allumage.

Le déclencheur `light.turned_on` exige un rapport Zigbee non retenu avec un passage brut OFF → ON. Une modification explicite de couleur dans ce rapport prime. L’action `light.default_white` vérifie la disponibilité, l’état ON et les bornes du blanc avant de publier uniquement `color_temp`. Une commande de couleur récente est prioritaire pendant 15 secondes. Avec les coordonnées du foyer, le blanc passe à environ 3 500 K de 30 minutes avant le lever solaire à 90 minutes après, puis 4 500 K jusqu’à 90 minutes avant le coucher, puis 2 700 K jusqu’à 60 minutes après le coucher. En dehors de ces plages, il utilise le blanc le plus chaud de l’ampoule. Le réglage s’applique à l’allumage et ne suppose aucun horaire de sommeil.

Le retour du foyer utilise trois événements distincts : retour Wi-Fi après absence reconnue, premier passage réel du capteur, puis retour réseau du PC après un contrôle négatif postérieur au passage. Une séance expire 30 minutes après l’arrivée et un départ l’annule. La reconnexion initiale du PC, un état conservé et un ordinateur déjà en ligne ne valident pas la dernière étape.

La protection Fraîcheur d’été s’applique uniquement aux ouvertures automatiques d’un volet affecté à un capteur intérieur par `eastWindowHeatSensorId`. Pour une façade est, entre lever et midi solaire (milieu du jour solaire), elle suspend l’ouverture dès 29 °C pour anticiper la limite de confort de 30 °C, puis la libère à 28,5 °C. Une mesure intérieure indisponible ou vieille de plus de 75 minutes bloque par prudence. Un rayonnement direct nul dans une météo de moins de 30 minutes lève la garde. Hors exposition les autres conditions reprennent ; la protection ne déplace jamais elle-même le volet.

Les scènes `manual.only` se lancent dans Scénarios → Lancer. L’action `light.fade_off` envoie à une ampoule allumée une extinction Zigbee avec transition native (1 à 60 minutes). Le matériel part du niveau courant et termine à OFF ; la publication ou un état OFF anticipé ne confirme pas la fin physique.

Les autres déclencheurs disponibles sont `device.changed`, `network.enter`, `network.leave`, `clock.at`, `sunrise`, `sunset`, `weather.updated` et `mode.changed`. Les actions comprennent `device.set`, `room.lights`, `home.lights.off`, `room.shutters`, `light.ramp` et `mode.set`. L’action `light.wake` reprend les paramètres de durée et de luminosité de `light.ramp` et publie un palier combiné de couleur RVB et de luminosité toutes les cinq secondes, de l’orange #FF7830 au blanc jaune #FFEAC7. En cas d’interruption, elle reprend le palier correspondant au temps écoulé. Les rampes lumineuses reprennent après un redémarrage du serveur ; le run reste `started` pendant la rampe et passe à `done` après la dernière publication. L'agenda utilise le fuseau configuré, distingue semaine et week-end, et accepte des exceptions datées. Un mode absent manuel bloque les changements de mode automatiques. Le Pi télécharge la météo actuelle et les heures de soleil depuis Open-Meteo après configuration de la latitude et de la longitude ; les automatisations météo exigent une connexion Internet. Attribution : [Open-Meteo](https://open-meteo.com/) (CC BY 4.0).

Pour le LiXee `ZLinky_TIC`, PostgreSQL conserve chaque publication MQTT reçue en direct pendant 30 jours dans `linky_reports`, avec son horodatage et son contenu JSON complet, même si les valeurs se répètent. Les variations numériques et booléennes alimentent aussi les événements et les résumés horaires.

La base locale conserve les **changements détaillés 30 jours** et les **résumés horaires 2 ans**. Les mesures répétées à l'identique ne créent pas d'événements. Les routes `/api/devices/{id}/events` et `/api/devices/{id}/history?hours=168` donnent accès aux deux niveaux d'historique ; l'interface locale affiche les résumés. Pour la température et l'humidité, un rapport identique crée une ligne horaire avec `change_count=0` si l'heure n'en a pas encore ; les minima, maxima et dernières valeurs des heures avec changement reflètent les valeurs reçues. Zigbee2MQTT exclut ces deux mesures de son cache MQTT afin qu'un autre message du capteur ne soit pas pris pour un nouveau relevé. Les autres propriétés conservent une ligne uniquement en cas de changement. Le compteur `activation_count` compte les passages de `false` à `true`, notamment les détections de présence.

La luminosité ambiante (`illuminance`, en lx) se consulte dans Plus → Historique sur le web et Mesures → Luminosité sur Android. Chaque point est la dernière valeur de son heure ; zéro est une mesure. Les heures sans changement enregistré restent vides. Les périodes disponibles sont 24 heures, 7 jours et 30 jours.

Le scénario `room.regulate_lux` utilise les variations réelles non retenues du capteur affecté à la pièce. Ses réglages `from` et `to` sont les cibles en lux au capteur en ambiance et pendant la séance de cuisson. Il agit par pas de 3 à 12/254 sur les seules lumières allumées, avec une transition de 3 secondes, au moins 45 secondes entre corrections, et des marges de 10 % au démarrage et 5 % en poursuite. Si la mesure ne répond pas, il suspend les corrections dans le même sens. Les ordres Zigbee de niveau sans marche-arrêt préservent l’alimentation et la teinte. L’historique et la boucle ne fabriquent pas de mesure à partir d’un ancien état.

## Apprentissage des habitudes d'éclairage

Le serveur analyse les usages au fil de chaque journée et propose des scénarios lorsque des changements d'éclairage reviennent sur au moins trois jours distincts parmi les quatorze derniers. L'observation fonctionne localement sans Supabase. Les suggestions sont visibles dans l'interface web du Pi et dans Android ; aucune règle n'est créée avant une validation explicite. Après validation, le scénario est actif. Android peut conserver une décision hors connexion et la synchroniser plus tard.

- La base locale historise les transitions de disponibilité, les changements d'état effectif des lumières et la provenance des commandes publiées. Les événements de présence et de luminosité existants servent à la corrélation. Un rapport identique ne crée pas de nouvelle transition ; deux transitions rapprochées d'une minute sont regroupées pour l'analyse.
- `offline` représente une **coupure d'alimentation possible**, jamais la preuve d'une action sur l'interrupteur : une perte radio ou une panne donne le même signal. Après `online`, le serveur attend une nouvelle télémétrie avant de considérer l'ampoule allumée. Une présence détectée dans les cinq minutes précédentes renforce la suggestion ; une mesure faible de luminosité peut devenir une condition.
- Les observations sont groupées par lumière affectée à une pièce, état `ON`/`OFF` et plage de trente minutes dans le fuseau configuré. Les changements proches d'une commande connue sont exclus. Une suggestion indique ses occurrences, ses jours distincts, son heure et une confiance modérée ou élevée. Elle propose une règle `device.changed` liée à la présence quand cette corrélation revient sur trois jours ; sinon, une règle `clock.at`.
- Chaque suggestion peut être examinée, modifiée, acceptée ou rejetée. Une ampoule privée d'alimentation par un interrupteur mural ne peut pas être rallumée par MQTT : l'interface affiche cet avertissement mais laisse créer le scénario actif. Les décisions sont synchronisées entre le Pi et Android pour éviter de reproposer le même cas.
- Les événements détaillés restent 30 jours en local et ne sont pas envoyés à Supabase. Seuls les résumés des suggestions passent par `runtime_facts` ; les décisions passent par `config_items`. Réexécuter `supabase/schema.sql` avant de déployer la nouvelle application Android pour autoriser ce nouveau type de configuration.

Une suggestion est une hypothèse fondée sur des observations, pas une preuve de causalité. Une disponibilité Zigbee dégradée ou une ampoule non alimentée peut produire un scénario inefficace ; vérifier le comportement avant de l'utiliser sans surveillance.

## Application Android native (Kotlin)

Le serveur reste en C#/.NET 11. L'application Android se trouve dans `android/` et utilise Kotlin avec Jetpack Compose pour le parcours principal. Ouvrir ce dossier dans Android Studio. Copier `android/mobile-config.properties.example` vers `android/mobile-config.properties`, puis renseigner l'URL du projet et sa clé **publishable**. Compiler avec JDK 17 ou supérieur et le SDK Android 37 :

```powershell
cd android
.\gradlew.bat assembleDebug
```

L'APK se trouve dans `android/app/build/outputs/apk/debug/`. Après association, l'application privilégie le Pi sur le Wi-Fi pour les appareils, commandes, configurations, faits, historique et simulations. À distance, elle utilise Supabase Auth et `public.commands` ; sans service joignable, le cache SQLite conserve les éditions. La synchronisation par le Pi et Supabase conserve la règle de dernière édition horodatée et les suppressions définitives. Les assistants sont disponibles hors ligne après une première synchronisation. Le jeton local et le jeton de renouvellement Supabase sont chiffrés avec Android Keystore ; le jeton d'accès Supabase reste en mémoire.

## Limites actuelles

La détection réseau sans API de box peut rater un téléphone en veille. Le chauffage n'a pas encore de régulation de l'inertie ni de commande réelle vérifiée : son assistant prépare une règle désactivée. Les volets exigent des appareils associés et leur propriété de commande peut devoir être adaptée dans le scénario généré. Les scénarios composent un ou plusieurs déclencheurs (`triggers`, OU), des conditions et des actions linéaires. Chaque action peut porter une condition locale `when` / `if`. `wait.event` accepte un événement unique ou `awaitAny` (OU) ; après reprise, `event.kind` peut cibler le kind d’attente (ex. `return.motion`) ou le kind brut. `return.cancel` interrompt la suite (branche annuler). `home.end_return` clôt le parcours retour puis laisse les actions suivantes s’exécuter (ex. Bonne nuit). `deviceId: "$event"` cible l’appareil de l’événement courant. Le journal `decision_log` (Plus → Activité) explique les ouvertures / blocages solaires. Modes : Présent, Absent, Vacances. Export / restauration : `/api/backup/config`. Le service Android n'a pas de notifications push : la synchronisation se fait sur demande et lors des écritures. Une commande `done` confirme toujours la publication MQTT, pas l'état physique final.


### Reprise après coupure du Raspberry Pi

Au démarrage de Linux, le serveur fige dans PostgreSQL la cible marche/arrêt de chaque ampoule affectée au rôle `light`, avant de recevoir les nouveaux messages MQTT. Il utilise le dernier état rapporté ou, si elle est strictement plus récente, la dernière consigne ON/OFF publiée (locale, Android ou scénario). À égalité, l’état rapporté prévaut. Pour les données antérieures à cette version, la date de mise à jour de la fiche sert d’approximation.

Pendant les trois premières minutes après le démarrage du Pi, le serveur lit l’état Zigbee de chaque cible joignable et corrige un écart. Une commande marche/arrêt publiée entre-temps prend la priorité. Une ampoule restée hors tension pendant la fenêtre conserve son comportement matériel au retour du courant. La présence du téléphone ne conditionne pas la reprise. La reprise porte sur marche/arrêt. Les réglages de couleur et de luminosité restent ceux du matériel.

En cuisine et au salon, le réglage Zigbee `power_on_behavior=on` permet l’allumage à l’interrupteur mural. Quand seul le courant de l’ampoule est coupé, le Pi poursuit son fonctionnement et aucune nouvelle reprise ne démarre. Après une coupure générale, l’ampoule peut brièvement s’allumer avant la correction du Pi.

La rubrique Énergie de l’interface locale affiche les index tarifaires du Linky, la consommation observée et la puissance horaire sur 30 jours. L’API authentifiée GET /api/devices/{id}/linky?since=… agrège les trames locales par heure depuis la date ISO fournie.
