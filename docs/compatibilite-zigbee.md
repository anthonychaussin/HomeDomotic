# Compatibilité Zigbee (HOM-43 → HOM-44)

Objectif : HomeDomotic publiable — reconnaissance Z2M large, **contrôle UI** et **scénarios guidés** pour tout appareil aux exposes déclarés.

Analyse source : `zigbee-herdsman-converters@26.140.0` via `scripts/analyze-z2m-exposes.mjs` (pas de broker / Pi).

## Chiffres clés (HOM-43)

| Indicateur | Valeur |
| --- | ---: |
| Définitions | **4 760** (414 vendeurs) |
| light / switch ambigu / remote / thermostat | 1755 / 723 / 418 / 250 |
| cover / contact / smoke / lock / air / siren / fan | 168 / 123 / 94 / 53 / 51 / 40 / 11 |

## HOM-44 — Contrôle & scénarios

| Type | Contrôle UI (web + Android) | Scénario guidé T/C/A | Matériel |
| --- | --- | --- | --- |
| light | ON/OFF, %, color_temp, **couleur** | Oui (props exposes) | À revalider couleur live |
| switch | ON/OFF + réglages | Oui | OK connu |
| cover | OPEN/STOP/CLOSE, position, **tilt** | Oui | OK (Profalux) ; tilt à valider |
| thermostat | Consigne / mode (facets API) | Oui | **Fixtures only** |
| lock | LOCK/UNLOCK (exposes wrables) | T/A ; C si mesures | **Fixtures** |
| fan | state / fan_mode / % | Oui | **Fixtures** |
| siren | modes `warning` (enum) | T/A | **Fixtures** ; composite partiel |
| contact / water_leak / smoke / air_quality | Mesures affichées | T/C guidés | **Fixtures** |
| remote | Pas de commande | T `action` | OK |

### Principes

1. Profil API (`/api/devices/{id}/profile`) = source de vérité : `controls` / `measures` / `settings` / `scenarioOptions` / `unsupportedControls`.
2. Scénarios : listes guidées depuis exposes (+ slots catalogue Domain) ; **mode avancé** pour saisie libre.
3. Commandes = uniquement `CanWrite` ; `list` / `text` / PIN exclus ; composites hors `color`/`warning` masqués avec raison.
4. IEEE = id d’instance ; classification HOM-42/43 inchangée en priorité.

### Régénérer l’analyse

```bash
cd .local/herdsman-analysis && npm install zigbee-herdsman-converters
cd ../.. && node scripts/analyze-z2m-exposes.mjs
```

## Limites

- Composites non supportés (`level_config`, …) : masqués.
- Listes / PIN : exclus volontairement.
- i18n : libellés FR.
- Types HOM-43/44 hors maison Anthony : **pas encore validés sur matériel réel**.
- Pas de déploiement dans ces jalons.

## Tests

`dotnet test` — fixtures maison + échantillon herdsman (classification, contrôles, options scénario).
