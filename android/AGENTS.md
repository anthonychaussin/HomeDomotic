# Application Android

Application native Kotlin dans `app/`, à ouvrir depuis ce dossier dans Android Studio. Lire aussi le `AGENTS.md` racine et le `README.md`.

## Repères et parcours

- `MainActivity.kt` : scaffold Compose (Accueil, Maison, Scénarios, Plus), feuille rapide et fiche détail.
- `device/DeviceProfile.kt` et `CapabilityAccess.kt` : résolution objet Light / Sensor / Cover / Switch / Remote / Generic à partir des capacités, de l'état et du rôle d'affectation. `DeviceRoles` aligne les libellés web (`remote` = télécommande masquée de l'Accueil). Pas d'écran dédié par appareil.
- `ui/controls/` : panneaux partagés (`LightControls`, `CoverControls`, `SensorReadings`, `GenericControls`, `ColorControls`).
- `ui/home/HomeScreen.kt` : accueil par pièces (`buildRoomSections` exclut `remote`) ; `ui/device/` : carte (fond Light teinté), sheet, détail (édition du type via `setDeviceRole`).
- `ScenarioScreen.kt` : grille sans archivés par défaut, pastilles déclencheur humaines, détail visuel (pas de dump JSON), actions icônes ; éditeur guidé avec `wait.event`. `ScenarioLabels.kt` aligne les libellés sur le web. `MobileController.kt` : réseau, cache, commandes, `setRoomLights`, `setDeviceRole`, `duplicateScenario`.
- Accueil : clic icône = toggle Light / Switch / Cover ; le reste de la carte ouvre le détail / sheet.
- `AdvancedActivity.kt` : outils legacy (JSON, scénarios guidés complets, historique capteur).
- `app/build.gradle.kts` lit `mobile-config.properties` pour `BuildConfig.SUPABASE_URL` et `BuildConfig.SUPABASE_PUBLISHABLE_KEY`.

## Contraintes

- Le client privilégie l'API HTTPS locale du Pi après découverte mDNS et association par code et empreinte de certificat. Hors du LAN, il accède à Supabase avec Auth et les politiques RLS de `supabase/schema.sql`. Ne jamais embarquer `SUPABASE_SECRET_KEY`, `LOCAL_API_KEY` ou une clé `service_role`.
- Les contrôles viennent des capacités Zigbee en écriture (`canWrite` / `CanWrite`). Si le tableau est vide, un repli d'état (brightness, color_temp, color, position, etc.) estime le profil ; le bandeau « contrôles estimés » s'affiche alors.
- Commande `color` : uniquement `{"hex":"#RRGGBB"}`. Luminosité UI en % mappée vers 0–254. Le renommage et la suppression d’appareil exigent le Pi local (`DELETE /api/devices/{id}` : oubli Zigbee + retrait local/Supabase via le relais).
- Les demandes manuelles distantes restent en attente sans expiration ; annulation uniquement avant la prise en charge.
- Les appels réseau ne doivent pas bloquer le fil de l'interface. Garder les erreurs visibles sans afficher de secret ni de jeton.

## Vérifier une modification

Depuis `android/`, exécuter `./gradlew.bat assembleDebug` sous Windows avec JDK 17 ou supérieur et SDK Android 37. Les parcours de connexion et de commande exigent un projet Supabase de test avec la colonne `devices.capabilities` ; une compilation seule ne valide pas les politiques RLS.
