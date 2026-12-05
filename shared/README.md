# Contrat d’affichage partagé (libellés / icônes)

Source unique : `labels.json` (schemaVersion 1).

Consommateurs :

- Web : copie dans `src/HomeDomotic.Server/wwwroot/labels.json`, servie par `GET /api/labels` et `GET /api/flow-cards`.
- Android : copie dans `android/app/src/main/assets/labels.json`, chargée au démarrage (`SharedLabels`).

Après modification de ce fichier, exécuter depuis la racine du dépôt :

```powershell
powershell -File scripts/sync-labels.ps1
```

Les détails d’étapes (noms d’appareils, pièces, timeouts) restent calculés localement dans `app.js` et `ScenarioLabels.kt` ; seule la table kind → label/icon/card est partagée.
