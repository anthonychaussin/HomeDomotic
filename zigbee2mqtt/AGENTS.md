# Zigbee2MQTT et réseau Zigbee

Ce dossier contient `configuration.yaml` et, localement, les données de l'association Zigbee. Lire aussi le `AGENTS.md` racine, `compose.yaml`, `mosquitto.conf` et la section Raspberry Pi du `README.md`.

## Configuration

- Le profil Compose `pi` lance Zigbee2MQTT avec le broker `mqtt://mqtt:1883` et monte ce dossier dans `/app/data`. Le serveur écoute les sujets `zigbee2mqtt/#` et publie les actions sur `zigbee2mqtt/{deviceId}/set`.
- `permit_join` reste désactivé dans la configuration ; l'interface locale ouvre temporairement l'association via MQTT. L'interface web Zigbee2MQTT est désactivée.
- Le port série du conteneur est `/dev/zigbee`, fourni par `ZIGBEE_DEVICE` dans `.env`. La configuration actuelle utilise `adapter: ember` pour la clé de test ZBDongle-E V2 ; vérifier le matériel avant de changer d'adaptateur.

## Données et sécurité

- `database.db`, `coordinator_backup.json` et `state.json` peuvent contenir les identifiants et secrets du réseau Zigbee. Ils sont exclus de Git : ne pas les afficher dans des rapports, les publier ou les remplacer pendant une modification documentaire.
- Préserver le réseau et ses sauvegardes lors d'un transfert Windows → Pi. Une réinitialisation de la clé, un nouveau réseau ou un changement de canal peut imposer une nouvelle association des objets.
- Mosquitto autorise les connexions anonymes dans le réseau Docker ; le port MQTT publié sur l'hôte est limité à `127.0.0.1`. Ne pas élargir l'exposition sans revoir l'authentification et le réseau.

## Vérifier une modification

Exécuter `docker compose config` depuis la racine pour valider la configuration Compose. Tester un changement de port série, d'adaptateur, de canal ou de sujet MQTT avec le matériel et un environnement de test adaptés ; la validation Compose ne garantit pas la connexion à la clé ou aux appareils.
