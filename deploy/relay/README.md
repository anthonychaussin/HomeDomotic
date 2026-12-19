# Accès à distance par un relais (VPS)

Le téléphone joint le Pi hors du Wi-Fi sans exposer le Pi : `téléphone → HTTPS + certificat client → nginx (VPS) → tunnel SSH sortant du Pi → API HTTPS du Pi`. Remplacer `relais.example.org` par le domaine du relais.

- **VPS** : utilisateur système `hd-tunnel` sans shell, clé publique du tunnel dans `/etc/ssh/hd-tunnel_keys`, `sshd-hd-tunnel.conf` dans `/etc/ssh/sshd_config.d/`, `nginx-site.conf` dans `sites-available`, certificat public Let's Encrypt. Dans `/etc/nginx/homedomotic/` : `pi.pem` (certificat HTTPS du Pi) et `relay-ca.pem` (`GET /api/mobile/relay/ca` avec `X-Local-Key`).
- **Pi** : `hd-tunnel.service`, clé dans `/etc/hd-tunnel/`, empreinte du VPS dans `/etc/hd-tunnel/known_hosts`, et `{"RELAY_URL":"https://relais.example.org"}` dans `relay.json`, à côté de `LOCAL_CERT_PATH`. Sans ce fichier, l'accès à distance est désactivé.
- **Téléphone** : déjà associé, il demande son certificat tout seul (`POST /api/mobile/relay/enroll`) à la première connexion sur le Wi-Fi du foyer. Sa clé privée reste dans l'Android Keystore.

## Règles de sécurité

- nginx doit bloquer `/api/mobile/pair`, `/clients` et `/relay`, et vider `X-Local-Key` : le Pi voit le trafic du tunnel comme une adresse locale.
- Révoquer un téléphone (`DELETE /api/mobile/clients/{id}`) annule son jeton : le Pi répond 401. Son certificat reste accepté par nginx mais ne donne plus accès à rien.
- Si `relay-ca.pfx` ou `local.pfx` change sur le Pi, recopier le certificat correspondant sur le VPS.
