# Android (optionnel)

L’application Android **n’est pas requise** pour le parcours lecteur (Pi + web + premier appareil Zigbee).

## Sur le même Wi-Fi que le Pi

Prérequis : `android/mobile-config.properties` écrit par `./scripts/setup-supabase.sh` (URL + **publishable** uniquement).  
Supabase est **obligatoire** pour l’app hors LAN (Auth + RLS).

1. Ouvrir `http://<ip-du-pi>:<WEB_PORT>` (voir `WEB_PORT` dans `.env`) → Réglages → Association Android → créer un code.
2. Dans l’APK : saisir le code et **comparer l’empreinte SHA-256** affichée sur le Pi.
3. HTTPS local : port **`HTTPS_PORT`** (souvent `8443`, certificat auto-généré dans le volume `server_data`).

## Build APK release (sans clé de signature dans le dépôt)

```bash
cd android
# Créer localement (non versionné) mobile-config.properties si besoin distant :
# SUPABASE_URL=...
# SUPABASE_PUBLISHABLE_KEY=...
./gradlew :app:assembleRelease
```

Signer avec **votre** keystore hors dépôt (`~/.android/` ou CI secrets). Ne jamais committer `.jks` / `.keystore`.

## Hors LAN

Nécessite **votre** projet Supabase (schéma `supabase/schema.sql`) et les variables `SUPABASE_*` sur le Pi. Voir README § Supabase.
