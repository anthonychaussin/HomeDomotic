-- DEPRECATED comme point d'entrée unique.
-- Le schéma versionné vit dans :
--   supabase/migrations/20251205120000_homedomotic_remote_schema.sql
--
-- Appliquer :
--   npx supabase db reset          # pile locale (simulation)
--   npx supabase db push --remote  # projet cloud lié (après scripts/setup-supabase.sh)
--
-- Ne jamais coller ce fichier dans le projet Supabase d'un tiers.
SELECT 1;
