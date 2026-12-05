# Audit technique et expérience utilisateur

Analyse du serveur local et de l'application Android, réalisée le 26 novembre 2026. Les constats ci-dessous viennent du code du dépôt. Les gains de performance doivent être mesurés sur un Pi et un téléphone représentatifs avant de fixer des objectifs chiffrés.

## Changements réalisés

- Tableau de bord web : navigation persistante, hiérarchie visuelle, cartes d'appareils avec mesures lisibles, détails JSON repliés, états de connexion et mise en page mobile. Le rendu n'interprète toujours pas une publication MQTT comme une confirmation physique.
- Client Android : navigation en quatre zones, thème sombre cohérent, contrôles plus grands et cartes d'appareils résumant les mesures.
- Cache Android : les appareils sont maintenant stockés par foyer ; la synchronisation réutilise des index en mémoire au lieu de reparcourir la base SQLite pour chaque élément distant.
- Interface web : un rafraîchissement déjà en cours ne lance plus une seconde série de requêtes.
- Deuxième passe : éditeurs guidés web et Android pour les scénarios simples, avec simulation sans action et repli sûr sur le JSON pour les règles complexes. Le tableau de bord web espace les lectures stables et évite de reconstruire des cartes inchangées.
- Deuxième passe : cache de règles d'automatisation invalidé lors des écritures, instantané des appareils partagé entre conditions d'un même événement, relais Supabase à cadences distinctes et étapes isolées en cas d'erreur. Les listes SQLite nécessaires au rendu Android sont préparées sur l'exécuteur de fond.
- Interface web : chaque rubrique s'affiche séparément ; les réglages expliquent les modes et les exceptions d'agenda. La position peut être demandée au navigateur avec consentement au clic, et l'éditeur de scénarios relie visuellement déclencheur, condition et action.
- Refonte Android : accueil et navigation Compose, commandes par appareil, association Zigbee locale, plan redessiné avec placement, courbes horaires et restauration de la session Supabase via Android Keystore. L'ancien éditeur de scénarios reste accessible dans l'écran avancé.
- Refonte Android UX Enki (28 nov. 2026) : profils objet `DeviceProfile` (Light / Sensor / Cover / Switch / Generic), Accueil par pièces, feuille rapide ampoule (%, blanc, RGB), navigation Accueil / Maison / Scénarios / Plus, colonne Supabase `devices.capabilities`, repli d'état si capacités vides, scénarios épinglés. `assembleDebug` OK.
- Refonte web UX alignée mobile (28 nov. 2026) : `wwwroot/profiles.js` (même logique de profils), Accueil par pièces avec pastilles et dialogue de contrôle, navigation Accueil / Maison / Scénarios / Plus, retrait de la page Éclairage et de la grille Appareils plate, luminosité en %, blanc / couleur / volets / capteurs. Conservé HTML/JS vanilla.

## Prochaines optimisations, par priorité

| Priorité | Constat et preuve | Action proposée | Validation |
| --- | --- | --- | --- |
| Haute | Le relais interroge encore l'intégralité de la configuration à chaque cadence de 12 secondes, et la file via plusieurs lectures. | Ajouter un curseur de modification et regrouper les écritures après mesure des appels HTTP. | Vérifier la reprise après coupure Internet et les conflits d'édition avec deux foyers sur un projet de développement. |
| Haute | L'éditeur de scénarios est encore concentré dans `AdvancedActivity` avec des vues construites à la main. | Le migrer progressivement vers Compose en conservant l'ouverture sûre des règles JSON complexes. | Vérifier la création, l'édition et la simulation sur un téléphone modeste, y compris hors ligne. |
| Haute | L'état `done` de `commands` signifie publication MQTT, et une reprise peut republier une commande. | Introduire un état distinct « publié » et « confirmé par télémétrie » avec délai, corrélation et règles explicites pour les équipements sensibles. | Tester coupure entre publication et retour d'état avec un simulateur MQTT, sans matériel réel. |
| Moyenne | Le formulaire guidé couvre une partie volontairement limitée du schéma ; les conditions imbriquées, plusieurs actions et les plans thermiques restent en JSON. | Étendre l'éditeur par blocs sans convertir silencieusement une règle avancée. | Test utilisateur : créer, modifier, simuler et désactiver une règle complexe sans éditer du JSON. |
| Moyenne | Les écritures SQL et le schéma local sont concentrés dans `Store` et `ConfigStore`, tandis que `Program.cs` regroupe les routes. | Découper les adaptateurs par agrégat, extraire les routes en groupes et gérer les évolutions SQL par migrations versionnées. | Exécuter les tests métier et un parcours de migration depuis une base de développement existante. |
| Moyenne | `ConfigCache.onUpgrade` est vide. Une future modification de structure SQLite demanderait une migration sûre. | Préparer une migration de schéma avec conservation des éditions `dirty`, puis un test d'ouverture depuis l'ancienne version. | Installer une version précédente, conserver une édition hors ligne, mettre à jour et synchroniser. |
| Basse | Thème Compose centralisé dans `ui/theme`, mais chaînes encore en dur ; accessibilité partielle. | Externaliser les chaînes et renforcer contentDescription / focus. | Vérifier petites largeurs, grande taille de police et lecteur d'écran. |

## Limites de vérification

`assembleDebug` passe après la refonte mobile. La refonte web compile avec `dotnet build HomeDomotic.slnx -p:UseAppHost=false` ; le parcours Accueil / panneau / Plus se vérifie dans le navigateur local sans commande Zigbee réelle. La colonne `capabilities` a été ajoutée au projet Supabase HomeDomotic ; le remplissage dépend encore de la sync Pi après `bridge/devices`. Les parcours authentifiés, hors ligne et les commandes réelles restent à vérifier sur téléphone. Aucune commande Zigbee n'a été envoyée pendant cette passe.
