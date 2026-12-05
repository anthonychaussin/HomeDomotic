# Schéma Supabase distant

Migrations versionnées : `supabase/migrations/`.  
`schema.sql` n’est plus le point d’entrée (renvoie vers les migrations).

Lire aussi le `AGENTS.md` racine et le `README.md` (Supabase **obligatoire** pour le parcours lecteur).

## Modèle et accès

- `homes` → `owner_user_id` ; `devices`, `metric_hourly`, `config_items`, `runtime_facts`, `presets` ; files `commands`, `simulation_requests`, `scenario_run_requests`.
- RLS sur `public` : l’utilisateur authentifié ne voit que son foyer ; le Pi utilise la **clé secrète** (`SUPABASE_SECRET_KEY` / service role).
- Android : clé **publishable** uniquement. Jamais secret/service_role dans un client, un exemple suivi ou un log.
- Scripts : `scripts/setup-supabase.sh`, `scripts/setup-supabase-home.sh`.

## Changer le contrat

- Ajouter une **nouvelle** migration plutôt que réécrire l’historique appliqué.
- Aligner SQL ↔ `RemoteCommandWorker.cs` ↔ `SupabaseApi.kt`.
- Commandes : `pending` → `processing` → `done`/`failed` ; claim 60 s ; `attempt_count` ≤ 3.

## Vérifier

- Local (simulation) : `npx supabase start` puis `npx supabase db reset`.
- Cloud : uniquement le projet **neuf** du lecteur (`db push --remote`), jamais le projet d’un tiers ni les outils MCP de l’orga Anthony.
