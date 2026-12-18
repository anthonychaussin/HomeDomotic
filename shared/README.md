# Contrat d’affichage partagé (libellés / icônes)

Sources uniques : `labels.json` (schemaVersion 1) et `scenario-steps.json` (voir plus bas).

Consommateurs :

- Web : copie dans `src/HomeDomotic.Server/wwwroot/labels.json`, servie par `GET /api/labels` et `GET /api/flow-cards`.
- Android : copie dans `android/app/src/main/assets/labels.json`, chargée au démarrage (`SharedLabels`).

Après modification de ce fichier, exécuter depuis la racine du dépôt :

```powershell
powershell -File scripts/sync-labels.ps1
```

## Catalogue des étapes de scénario

`scenario-steps.json` décrit chaque déclencheur, condition et action acceptés par le moteur : libellé, icône, famille, phrase (`{champ}` remplacé par sa valeur lisible), champs typés (`device`, `room`, `network`, `session`, `compare`, `weatherCompare`, `command`, `awaitEvents`, `number`, `level`, `offset`, `time`, `text`, `bool`, `enum`) avec leurs bornes. Les éditeurs web (`web/src/scenarios/`) et Android (`fr.homedomotic.mobile.scenario`) en tirent formulaires, phrases et validation.

- Web : copie servie par `GET /api/scenario-steps`.
- Android : copie dans `assets/`, chargée par `ScenarioCatalog`.
- Les clés doivent correspondre exactement aux listes `TriggerKinds` / `ConditionKinds` / `ActionKinds` de `ConfigValidator` et les bornes à ses contrôles : `ScenarioStepCatalogTests` échoue sinon (et vérifie que les copies servies sont identiques).

Ajouter un type d’étape au moteur = ajouter son entrée ici, lancer `sync-labels.ps1`, puis `dotnet test`.

Les libellés de `labels.json` restent utilisés par les écrans qui ne sont pas encore passés au catalogue (widget, raccourcis, éditeur avancé).
