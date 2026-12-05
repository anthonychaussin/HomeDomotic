# Schéma Supabase distant

`schema.sql` est le schéma à exécuter dans l'éditeur SQL du projet Supabase. Il ne définit pas la base PostgreSQL locale créée par `src/HomeDomotic.Infrastructure/Store.cs`. Lire aussi le `AGENTS.md` racine et le `README.md`.

## Modèle et accès

- `homes` relie un foyer à `owner_user_id` ; `devices` contient l'état effectif, les capacités, la disponibilité et l'indication d'alimentation probablement coupée ; `metric_hourly` contient les résumés ; `config_items` partage les scénarios et réglages ; `runtime_facts` expose les faits du Pi ; `presets` contient les assistants ; `commands`, `simulation_requests` et `scenario_run_requests` sont les files distantes.
- Les tables de `public` ont RLS activé. L'utilisateur authentifié ne lit et n'édite que la configuration de son foyer, crée des commandes et demandes de simulation conformes ; le Pi utilise la clé secrète pour synchroniser et traiter les files.
- Android utilise une clé *publishable* et la session utilisateur. Ne jamais placer la clé secrète ou `service_role` dans une application cliente, un exemple ou un journal.
- Les changements détaillés de mesures restent sur le Pi. Ne pas ajouter leur synchronisation sans décision explicite sur les données, la conservation et les accès.

## Changer le contrat

- Garder cohérents le SQL, les lectures et écritures de `SupabaseApi.kt`, et le traitement de `src/HomeDomotic.Infrastructure/RemoteCommandWorker.cs`. Pour les commandes, vérifier ensemble les colonnes, les statuts `pending` → `processing` → `done` ou `failed`, la validation de `property` et `value`, et les politiques RLS.
- Une modification de table exposée doit inclure les droits SQL et une politique RLS adaptée aux opérations réellement autorisées. Éviter toute politique donnant accès à un autre foyer.
- `done` signifie publication MQTT réussie, sans accusé d'état physique. La revendication de `processing` expire après 60 secondes ; `attempt_count` limite à trois essais et `claim_token` empêche un ancien travailleur de finaliser une nouvelle revendication. Une reprise peut répéter une publication MQTT.
- Une demande `scenario_run_requests` reste `pending` tant que le Pi ou MQTT est indisponible ; l'utilisateur ne peut annuler que ce statut. Après revendication, une interruption la rend `uncertain` et elle n'est pas rejouée automatiquement. `published` ne confirme pas l'état physique.
- Appliquer les colonnes de reprise et le déclencheur de comptage avant de déployer le nouveau serveur. Android continue à insérer uniquement les champs initiaux ; garder `attempt_count=0` et `claim_token is null` à l'insertion RLS.
- Avant toute évolution Supabase, vérifier la documentation officielle actuelle et les changements pertinents ; ne pas déduire une API ou une politique de mémoire.

## Vérifier une modification

Relire le SQL avec les appels du serveur et d'Android. Pour un changement de schéma ou de politique, appliquer et tester sur un projet Supabase de développement avec au moins deux utilisateurs de foyers distincts : accès autorisé, refus hors foyer et insertion de commande invalide. Ne pas exécuter un changement de schéma directement en production pour une simple vérification.
