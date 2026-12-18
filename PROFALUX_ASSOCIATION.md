# Volets Profalux : référence et dépannage

> **Agents : lire avant toute action sur un volet.** Cette page remplace une version précédente qui contenait des informations fausses : positions « non fiables », procédures de reset improvisées. Ces informations ont fait perdre plusieurs fois les associations. Seules les sources ci-dessous font foi : les faits vérifiés le 18 décembre 2026 et les notices officielles Profalux.

## Règles pour un agent

- **Ne jamais demander d'appui sur `R`** au dos d'une télécommande. Cinq appuis sur `R` remettent la télécommande à zéro et la désassocient du moteur.
- **Ne jamais faire ni proposer de reset long du moteur** (coupures de courant en série, fils noir et marron sur la phase) sans accord explicite du propriétaire. Ce reset casse l'association avec Zigbee2MQTT.
- Ne pas inventer de séquence de boutons. Suivre la notice Profalux de la **télécommande Profalux**. La notice NSAV061 contient aussi des pages pour télécommande **Legrand Self-e**, avec des séquences différentes : celles-ci ne fonctionnent pas ici.
- `permit_join` uniquement sur demande explicite (voir `AGENTS.md`).

## Matériel

| Nom HomeDomotic | Moteur | Particularité |
| --- | --- | --- |
| Volet Salon | `MOT-C1Z10F` (10 N·m) | **Sens de rotation inversé** dans le moteur (`windowCoveringMode` = 1, `cover_mode.reversed: true`) : c'est normal, ne pas le « corriger ». |
| Volet Chambre | `MOT-C1Z06F` (6 N·m) | Sens normal (`windowCoveringMode` = 0). |

Télécommandes : deux individuelles `MAI-ZTM20C` et une générale `MAI-ZTP20F`. Le groupe Zigbee2MQTT `Volets_Generale` contient les moteurs. Les identifiants IEEE sont dans les données locales du Pi (`zigbee2mqtt/configuration.yaml`), pas dans ce dépôt.

Les deux moteurs ont `invert_cover: true` dans Zigbee2MQTT.

## Position : fiable

La position remontée par les moteurs **est fiable**. Mesures du 18/12/2026 sur le Salon, en commandes Zigbee :

- attribut `closuresWindowCovering.currentPositionLiftPercentage` (endpoint 2) : **0 = ouvert (en haut), 100 = fermé (en bas)** ;
- `position` publiée par Zigbee2MQTT (avec `invert_cover`) : même échelle, 0 = ouvert ;
- fermeture : 0 → 41 → 81 → 100 puis arrêt seul en bas ; ouverture : 100 → 67 → 35 → 0 puis arrêt seul en haut ; `goToLiftPercentage` 30 → 31.

Le champ `state` (`OPEN` / `CLOSE`) publié par Zigbee2MQTT **n'est pas fiable** avec `invert_cover`. Il peut indiquer `CLOSE` volet ouvert. Se fier à la position. `CommandService` publie donc `position` 0 ou 100 en plus de `state`.

Lire la position depuis le Pi :

```sh
docker compose exec -T mqtt mosquitto_pub -h localhost \
  -t 'zigbee2mqtt/<ieee_moteur>/2/set' \
  -m '{"read":{"cluster":"closuresWindowCovering","attributes":["currentPositionLiftPercentage"]}}'
# résultat dans zigbee2mqtt/bridge/logging : "Read result of 'closuresWindowCovering'"
```

## Panne : le volet ne bouge que d'un cran

**Symptôme (Salon, 18/12/2026)** : volet fermé ; à chaque commande, depuis la télécommande ou depuis Zigbee, il bouge d'un cran puis s'arrête. Un maintien appuyé ne change rien.

**Diagnostic depuis le Pi** : le moteur affichait 0 % (= ouvert) alors que le volet était **en bas**. Après un cran de montée, il affichait 2 % et refusait toute consigne plus haute. Ses **fins de course étaient faussées** : la butée haute était enregistrée presque en bas.

Ce qui n'a **pas** marché : coupure de courant unique, changement de pile, Stop + Descente directement, séquence « 3 Stop / 3 Descente / 1 Stop » (réservée aux télécommandes Legrand), écriture de `windowCoveringMode` (refusée par le moteur).

**Correction, à faire avec la télécommande Profalux du volet** (notice NSAV061, étape A puis étape 10.1 ; même chose dans la notice NB102) :

1. Placer le volet un peu au-dessus du bas, idéalement à mi-hauteur.
2. Avec un trombone, appuyer **5 fois sur `F`** au dos de la télécommande ; le voyant s'allume à chaque appui. Le volet fait **un mouvement** : les fins de course sont effacées.
3. Appuyer sur **Descente** puis **Stop** : le volet doit descendre. S'il monte, voir l'étape B de la notice avant de continuer.
4. Appuyer **en même temps sur Stop et Descente** et ne plus toucher à rien. Le volet fait plusieurs allers-retours puis s'arrête **en haut**.
5. Vérifier depuis le Pi : position 0 en haut, puis une fermeture complète jusqu'à 100 et une ouverture jusqu'à 0.

Tant que l'étape 4 n'est pas faite, le moteur ne réagit plus aux commandes Zigbee.

## Sources officielles

- [Notice de réglage moteur Zigbee, NB102](https://www.servistores.com/repository/documents/plans/Notice-reglage-Moteur-Zigbee-a-Partir-Septembre-2021.pdf) (copie revendeur ; l'URL profalux-pro.com renvoie une 404).
- [Notice SAV moteur radio CalypsHOME, NSAV061](https://www.profalux-pro.com/download/1.%20Notices%2C%20Plans%2C%20Technique/1.%20Volets%20roulants/3.%20Moteurs%20Commandes%20et%20Accessoires/1.%20Moteur/Moteur%20Profalux%20Zigbee/Notice%20SAV%20Moteur%20Radio%20CalypsHOME%20-%20A%20partir%20de%20Septembre%202021%20-%20NSAV061.pdf). Pages 1–2 : télécommande Profalux ; pages 3–4 : Legrand Self-e.
- [PROFA'DEP « Mon volet ne s'arrête pas au bon endroit », NDEP025](https://www.profalux-pro.com/notice/mon-volet-ne-sarrete-pas-au-bon-endroit-ndep025/).
- SOS Poseurs Profalux : 04 50 98 78 60 (lundi au vendredi, 8h–12h et 14h–17h30).
