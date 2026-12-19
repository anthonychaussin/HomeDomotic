# Application Android

Application native Kotlin dans `app/`, à ouvrir depuis ce dossier dans Android Studio. Lire aussi le `AGENTS.md` racine et le `README.md`.

## Repères et parcours

- `MainActivity.kt` : scaffold Compose avec 4 onglets (Accueil, Pièces, Scénarios, Plus) et une pile `Screen` (détail appareil, pièce, sous-page Plus) dépilée par `BackHandler`. Contient aussi le tirer-pour-actualiser, les messages en snackbar et le polling au premier plan (5 s sur le Pi, 15 s via Supabase).
- `ui/home/HomeScreen.kt` : tableau de bord avec le bandeau de mode, le résumé maison (lumières allumées, volets, T°, hors ligne et piles) et les scénarios épinglés. Chaque pièce a une carte avec sa T°, un bouton lumière de pièce et ses favoris.
- `ui/rooms/` : `RoomModel.kt` (`buildRooms` donne tous les appareils sauf `remote`, `houseStats`) et `RoomScreens.kt` (liste des pièces, et vue pièce avec contrôles inline : switch, luminosité, ▲ ■ ▼).
- `ui/mode/ModeSheet.kt` : mode Présent / Absent / Vacances (config `mode`, `source: manual`) et exceptions de journée (`schedule_exception`). Côté Pi, `mode = vacation` suspend la pièce courante et les automatisations (`VacationPause`).
- `MobileController.send` est optimiste : la valeur attendue est appliquée tout de suite et `state.pending` affiche un spinner. Ensuite, seuls les appareils sont relus, jusqu'à confirmation (10 s maximum). `position` n'est pas superposée, car l'UI envoie un % d'ouverture et l'état remonte la position rouleau.
- `QuickActions.kt` regroupe les actions hors UI : widget (`widget/SceneWidgetProvider` + `QuickActionReceiver`), tuile `tile/LightsTileService` et raccourcis dynamiques. Les intents vers `MainActivity` (exportée) portent un jeton privé à l'installation : ne jamais exécuter une action d'intent sans `trustedAction`.
- `SupabaseApi.shared(context)` est la session unique du process, car les jetons de rafraîchissement tournent.
- `device/DeviceProfile.kt` et `CapabilityAccess.kt` : résolution objet Light / Sensor / Cover / Switch / Remote / Generic à partir des capacités, de l'état et du rôle d'affectation. `DeviceRoles` aligne les libellés web (`remote` = télécommande masquée de l'Accueil). Pas d'écran dédié par appareil.
- `ui/controls/` : panneaux partagés (`LightControls`, `CoverControls`, `SensorReadings`, `GenericControls`, `ColorControls`).
- `ui/device/` : carte (icône Material selon l'état, spinner en attente), `DeviceActions.kt` (`primaryAction`, `deviceIcon`), sheet, détail (édition du type via `setDeviceRole`).
- `ScenarioScreen.kt` : liste (phrase résumé, filtres, activer, lancer) et détail plein écran (timeline éditable, test, historique, barre d'enregistrement). Le paquet `scenario/` porte l'éditeur piloté par `assets/scenario-steps.json` : `ScenarioCatalog` (chargement, `newStep`, alias de champ), `ScenarioModel` (arbre JSON sans perte, normalisation, `wait.event` simple/`awaitAny`, validation aux bornes du catalogue), `ScenarioSentence` (phrases), `ScenarioFields` (champs guidés), `ScenarioEditor` (feuilles d'étape, arbre de conditions, timeline, historique, événement de test). Ces fichiers sont le miroir de `web/src/scenarios/` : garder les deux alignés. `ScenarioDraftValidator` délègue au catalogue. `MobileController` : `saveScenario` (rappel avec l'id), `loadScenarioHistory` (API locale seulement), `simulateScenario`, `duplicateScenario`.
- Accueil et pièce : un clic sur l'icône bascule Light / Switch / Cover (`primaryAction`), le reste de la carte ouvre le détail.
- `AdvancedActivity.kt` : outils legacy (JSON, scénarios guidés complets, historique capteur).
- `app/build.gradle.kts` lit `mobile-config.properties` pour `BuildConfig.SUPABASE_URL` et `BuildConfig.SUPABASE_PUBLISHABLE_KEY`.

## Contraintes

- Le client privilégie l'API HTTPS locale du Pi après découverte mDNS et association par code et empreinte de certificat. Hors du LAN, `LocalApi` passe par le relais (`RelayAccess.kt`, certificat client ; voir `deploy/relay/README.md`) et `source` reste « Pi local ». Supabase est une option : sans `SUPABASE_URL` dans `mobile-config.properties`, `SupabaseApi.configured` est faux et l'app ne s'y connecte jamais. S'il est configuré, il sert de secours avec Auth et les politiques RLS de `supabase/schema.sql`. Ne jamais embarquer `SUPABASE_SECRET_KEY`, `LOCAL_API_KEY` ou une clé `service_role`.
- Les contrôles viennent des capacités Zigbee en écriture (`canWrite` / `CanWrite`). Si le tableau est vide, un repli d'état (brightness, color_temp, color, position, etc.) estime le profil ; le bandeau « contrôles estimés » s'affiche alors.
- Commande `color` : uniquement `{"hex":"#RRGGBB"}`. Luminosité UI en % mappée vers 0–254. Le renommage et la suppression d’appareil exigent le Pi local (`DELETE /api/devices/{id}` : oubli Zigbee + retrait local/Supabase via le relais).
- Les demandes manuelles distantes restent en attente sans expiration ; annulation uniquement avant la prise en charge.
- Les appels réseau ne doivent pas bloquer le fil de l'interface. Garder les erreurs visibles sans afficher de secret ni de jeton.

## Vérifier une modification

Depuis `android/`, exécuter `./gradlew.bat testDebugUnitTest assembleDebug` sous Windows avec JDK 17 ou supérieur et SDK Android 37. Les parcours de connexion et de commande exigent un projet Supabase de test avec la colonne `devices.capabilities` ; une compilation seule ne valide pas les politiques RLS.
