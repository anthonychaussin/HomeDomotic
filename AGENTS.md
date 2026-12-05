# Instructions pour les agents IA

Lire `README.md` pour le but, l'architecture, les limites et les commandes de démarrage. Ce fichier s'applique à tout le projet ; les `AGENTS.md` des dossiers précisent les règles locales.

## Carte du projet

- `src/HomeDomotic.Domain/` : règles, validations et modèles métier typés ; aucune dépendance à un autre projet.
- `src/HomeDomotic.Application/` : cas d'usage et interfaces des adaptateurs ; dépend uniquement de Domain.
- `src/HomeDomotic.Infrastructure/` : PostgreSQL, MQTT, Supabase, météo et présence réseau ; dépend de Application.
- `src/HomeDomotic.Server/` : API ASP.NET Core (API pure + assets partagés `labels.json` / plan), configuration des services et hébergement ; dépend de Infrastructure.
- `web/` : interface locale React (Vite + TypeScript + Tailwind + HeroUI), image nginx du profile `pi` (port 8080).
- `tests/HomeDomotic.Tests/` : tests métier, applicatifs et PostgreSQL local facultatif.
- `android/` : application Android native Kotlin qui accède à Supabase avec Auth et RLS.
- `shared/labels.json` : table de libellés / icônes partagée web–Android (sync via `scripts/sync-labels.ps1`).
- `supabase/schema.sql` : tables de commandes, configuration partagée, simulation et politiques du projet Supabase distant, distinct de PostgreSQL local.
- `zigbee2mqtt/`, `compose.yaml` et `mosquitto.conf` : réseau Zigbee et services Docker du Raspberry Pi.

## Travail transversal

- À chaque ajout ou identification, enregistrer un nom humain persistant et vérifier sa relecture dans l’API utilisée par l’interface. Choisir un nom par usage, pièce ou modèle, préserver les noms explicites et les identifiants techniques. Qualifier une identification incertaine de « probable » jusqu’à confirmation.

- Respecter le sens des références `Server → Infrastructure → Application → Domain`. Ajouter les interfaces dans Application quand un cas d'usage a besoin d'un adaptateur ; ne pas injecter un service HTTP, SQL ou MQTT dans Domain ou Application.
- Aligner les espaces de noms sur les projets `HomeDomotic.Domain`, `HomeDomotic.Application`, `HomeDomotic.Infrastructure` et `HomeDomotic.Server`. Éviter les références circulaires et les types métier dans Server.
- Faire porter la validation et les transitions métier par des objets typés. Réserver `JsonElement` aux valeurs JSON du contrat et aux frontières ; garder les adaptateurs responsables de la sérialisation.
- Garder les routes et tâches hébergées minces : elles délèguent aux cas d'usage. Préserver l'encapsulation, des responsabilités courtes et des dépendances explicites par constructeur.

- Avant de modifier un échange entre composants, suivre le trajet complet : action locale ou Android → serveur → MQTT → Zigbee2MQTT, puis état remonté → serveur → bases locale et distante. Vérifier les deux extrémités du contrat.
- Garder le fonctionnement local indépendant de Supabase. Ne pas assimiler une publication MQTT à une confirmation physique de l'action.
- Utiliser les exemples de configuration comme modèles. Ne jamais inscrire une clé, un mot de passe, un jeton ou une donnée du réseau Zigbee dans la documentation ou les fichiers suivis. `.env`, `android/mobile-config.properties` et les données du coordinateur sont locaux.
- Ne pas exposer le port 8080 à Internet. Le broker accepte des connexions anonymes dans le réseau Docker ; son port publié sur l'hôte est limité à `127.0.0.1` par `compose.yaml`.
- Les commandes d'appareils peuvent avoir un effet physique. Pour une vérification, préférer la compilation et les contrôles sans matériel ; n'envoyer une commande réelle que si la tâche le demande.
- Mettre à jour le `README.md` et les guides concernés lorsqu'une évolution change l'architecture, un contrat, une limite ou une procédure.

## Vérifications utiles

- Serveur : `dotnet build HomeDomotic.slnx` avec le SDK .NET 11 défini dans `global.json`.
- Tests : `dotnet test HomeDomotic.slnx -p:UseAppHost=false`. Le test PostgreSQL utilise une base de développement temporaire lorsque `HOMEDOMOTIC_TEST_DB` est défini.
- Android : depuis `android/`, `./gradlew.bat assembleDebug` sous Windows, avec JDK 17 ou supérieur et SDK Android 36.
- Compose : `docker compose config` depuis la racine, avec les variables nécessaires renseignées.

Pour les changements de la file distante, tester le schéma et RLS sur un projet Supabase de développement avec deux foyers. Ne jamais vérifier en envoyant une commande réelle au matériel sans demande explicite.
