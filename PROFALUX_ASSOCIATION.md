# Association d'un volet Profalux à la Raspberry Pi

## Résultat obtenu sur le volet du salon

- Zigbee2MQTT a reconnu le **moteur** comme volet Profalux `MOT-C1ZxxC/F` et a terminé son identification. L'entrée `MAI-ZTM20C` est celle de la **télécommande**, pas du moteur.
- Une commande `STOP` envoyée par la Raspberry Pi a arrêté les petits allers-retours du volet. Les commandes `OPEN` et `CLOSE` l'ont amené respectivement aux butées haute et basse, avec arrêt automatique confirmé sur place.
- La télécommande individuelle commande de nouveau le volet, d'après le contrôle effectué sur place. Son fonctionnement avec le moteur est confirmé ; ses événements de boutons reçus par Zigbee2MQTT ne l'ont pas été.
- Avec l'option Zigbee2MQTT `invert_cover: true` de ce moteur, les consignes intermédiaires testées se comportent comme un **pourcentage de fermeture** : 60 % l'a fait descendre par rapport à 50 %, puis 40 % l'a fait remonter. Le retour de position lu ensuite est resté à 0 % alors que le volet était à mi-hauteur. Ne pas confondre consigne publiée et mesure physique.
- La fenêtre d'association Zigbee2MQTT a expiré après l'opération. La rouvrir uniquement pour l'appareil suivant.

## Résultat obtenu sur le volet de la chambre

- Le propriétaire a confirmé que son moteur est du même modèle que celui du salon. Le moteur de la chambre a rejoint Zigbee2MQTT et a été identifié avec succès comme second volet Profalux `MOT-C1ZxxC/F`. HomeDomotic a créé sa fiche locale.
- La commande `STOP` envoyée depuis la Raspberry a reçu une réponse Zigbee sans erreur ; le propriétaire a confirmé l'arrêt physique du volet.
- Une seconde télécommande `MAI-ZTM20C` est apparue dans Zigbee2MQTT après une première sortie du réseau, puis a terminé son identification. Le propriétaire a confirmé qu'elle commande le volet de la chambre. Aucun événement de bouton décodé par Zigbee2MQTT n'a été confirmé ; ce point reste distinct du fonctionnement direct télécommande–moteur.
- L'association Zigbee2MQTT a été fermée après l'arrivée du moteur et de la télécommande. Depuis la Raspberry, la séquence `OPEN` → arrêt automatique en haut, `CLOSE` → arrêt automatique en bas, puis `OPEN` → arrêt automatique en haut a été confirmée sur place. Après la première montée, une lecture Zigbee2MQTT indiquait « ouvert, 100 % », mais aucun événement distinct de butée n'a été observé : la confirmation des arrêts est visuelle.
- Les noms personnalisés HomeDomotic sont « Volet Chambre » et « Volet Salon ». Ils ont été vérifiés dans la base locale ; les identifiants Zigbee restent inchangés. L'association et le test des butées sont terminés.
- À la première consigne de 40 %, le volet de la chambre s'est arrêté plus bas que celui du salon : son option Zigbee2MQTT `invert_cover` n'était pas activée. Après activation de `invert_cover: true` sur la chambre et nouvelle consigne de 40 %, les deux volets se sont arrêtés à la même hauteur, confirmée sur place. L'option est désormais activée pour les deux moteurs.

## Télécommande générale portable

La télécommande générale est une Profalux `MAI-ZTP20F`, associée au réseau Zigbee du Pi. Zigbee2MQTT reçoit ses actions `up`, `down` et `stop` ; la réception d'une action seule ne commande toutefois pas les moteurs. Le groupe Zigbee2MQTT `Volets_Generale` contient les deux moteurs sur leur endpoint 1. Pour ce modèle, les boutons émettent des commandes de groupe `genLevelCtrl` et les moteurs acceptent ce cluster sur l'endpoint 1 : l'endpoint 2 sert à `closuresWindowCovering` et n'est pas celui de cette liaison.

Le journal détaillé a montré que la télécommande émettait ses commandes `genLevelCtrl` vers le groupe `Volets_Generale`. Zigbee2MQTT listait déjà les deux moteurs dans ce groupe, mais les volets ne réagissaient pas : l'inventaire seul ne garantissait pas leur appartenance effective. Une requête `zigbee2mqtt/bridge/request/group/members/add` a été envoyée pour **chaque moteur** avec `{"group":"Volets_Generale","device":"<identifiant du moteur>","endpoint":1}`. Les deux réponses ont été `status: ok` et le journal a montré la réponse Zigbee `commandAddRsp` du moteur. Après ces opérations, le propriétaire a confirmé que la télécommande générale commande les deux volets. Ce fonctionnement a encore été confirmé après la suppression de tous les scénarios de relais temporaires : les commandes passent directement par le groupe Zigbee, sans action du serveur HomeDomotic.

Une liaison `genLevelCtrl` de la télécommande vers le groupe a été essayée puis retirée : elle n'était pas nécessaire, car la télécommande émettait déjà vers ce groupe avant la liaison. Après une réassociation, vérifier l'identifiant de groupe dans les messages Zigbee de la télécommande, les endpoints dans `zigbee2mqtt/bridge/devices`, puis réinscrire chaque moteur dans ce groupe et tester physiquement. La [documentation Zigbee2MQTT sur les groupes](https://www.zigbee2mqtt.io/information/groups.html) explique que chaque appareil conserve lui-même son appartenance au groupe. La [procédure Profalux pour ajouter une télécommande supplémentaire](https://www.profalux-pro.com/notice/ajouter-une-telecommande-supplementaire-sur-mon-volet-bso-store-ndep033/) décrit l'association sans contrôleur Zigbee ; aucune réinitialisation des télécommandes ou des moteurs n'a été nécessaire ici.

## Procédure réutilisable pour un volet du même modèle

Cette procédure décrit **le parcours qui a abouti sur le salon et la chambre** et les points de contrôle observés. Avant de la reprendre sur un autre volet, vérifier sa référence de moteur, sa télécommande et son raccordement. La notice Profalux citée ci-dessous vise la gamme `MOT-PX1xxZxx`. Une réussite au premier essai ne peut pas être garantie.

1. **Préparer la Raspberry Pi.** Vérifier que Zigbee2MQTT fonctionne, relever la liste initiale des appareils, ouvrir son journal et préparer l'ouverture de l'association sur le **coordinateur**. Prévoir de renouveler la fenêtre : Zigbee2MQTT la limite à 254 secondes par ouverture. Ne pas identifier le moteur à partir de l'arrivée de la seule télécommande ; attendre un appareil reconnu comme *cover* avec identification terminée.
2. **Préparer la télécommande individuelle.** Si la procédure de remise à zéro du moteur est nécessaire et si le modèle correspond à la notice, faire cinq appuis sur `R` au dos de **cette** télécommande, puis attendre la fin des clignotements. Cela remet à zéro la télécommande ; sa liaison au moteur devra être rétablie après la remise sous tension. Ne pas faire cette séquence sur la télécommande générale.
3. **Faire la remise à zéro longue du moteur selon sa notice.** Couper l'alimentation du circuit identifié et vérifier l'absence de tension avant de toucher aux conducteurs. Pour le câblage temporaire décrit dans la notice du salon : noir et marron du moteur ensemble sur la phase, bleu sur le neutre, terre raccordée si présente. Réalimenter et observer : **six mouvements, pause, trois mouvements, pause, puis couper immédiatement dès le début du mouvement suivant**. La coupure pendant la seconde pause ne valide pas cette étape. Ne pas intervenir sur les fils sous tension.
4. **Rétablir le câblage normal hors tension.** Pour la notice du salon : marron sur la phase, noir et bleu ensemble sur le neutre, terre si présente. Vérifier le serrage et l'isolation avant de réalimenter. Ouvrir ou renouveler juste avant cela l'association Zigbee2MQTT sur le coordinateur et commencer la surveillance du journal.
5. **Identifier séparément le moteur et la télécommande.** À la remise sous tension, le volet doit faire ses mouvements de mise en service. Dans le journal, attendre l'arrivée et la fin de l'identification du **moteur** comme volet Profalux ; une entrée de télécommande ou un rapport de pile ne suffit pas. Pendant les mouvements, appuyer **une fois sur `STOP` de la télécommande individuelle préparée à l'étape 2**, attendre la fin de ses voyants, puis vérifier qu'elle commande le volet. C'est l'étape de codage de la télécommande indiquée par Profalux. Si les mouvements continuent alors que le moteur est identifié, un `STOP` envoyé par la Raspberry les a arrêtés sur le salon ; vérifier sur place le résultat avant de conclure.
6. **Valider avant de fermer l'association.** Depuis la Raspberry, tester `STOP`, puis la montée et l'arrêt automatique en haut, puis la descente et l'arrêt automatique en bas, avec observation du volet. Tester ensuite montée, descente et arrêt depuis la télécommande individuelle. Pour une position intermédiaire, vérifier l'option `invert_cover` de **chaque moteur** : elle a dû être activée séparément pour aligner la chambre sur le salon. Ne pas supposer que le retour chiffré est une mesure fiable. Fermer l'association et relever les identifiants et modèles **dans les données locales du Pi**, pas dans un fichier suivi du projet.

Si le moteur ne fait pas la séquence attendue, si seul le modèle de télécommande apparaît dans Zigbee2MQTT ou si l'identification du moteur échoue, s'arrêter à ce point et examiner les journaux et la notice du modèle exact. Répéter des appuis sur `R` sans savoir quel appareil est en cours d'association a déjà désassocié une télécommande du volet.

### Commandes de contrôle côté Pi

Depuis la racine du projet sur la Raspberry Pi, après avoir vérifié le contexte :

```sh
# Ouvrir l'association sur le coordinateur pour 254 secondes.
docker compose exec -T mqtt mosquitto_pub -h localhost \
  -t zigbee2mqtt/bridge/request/permit_join \
  -m '{"time":254,"device":"Coordinator"}'

# Suivre les événements Zigbee2MQTT ; renouveler la fenêtre si nécessaire.
docker compose logs -f zigbee2mqtt

# Fermer l'association à la fin.
docker compose exec -T mqtt mosquitto_pub -h localhost \
  -t zigbee2mqtt/bridge/request/permit_join -m '{"time":0}'
```

Contrôler la réponse `zigbee2mqtt/bridge/response/permit_join` avant de considérer la fenêtre ouverte. Les commandes de mouvement se font sur `zigbee2mqtt/<nom_du_moteur>/set`, jamais sur le nom de la télécommande.

## Sources

- [Notice Profalux de dépannage moteur CalypsHOME à partir de septembre 2021, NSAV061](https://www.profalux-pro.com/download/1.%20Notices%2C%20Plans%2C%20Technique/1.%20Volets%20roulants/3.%20Moteurs%20Commandes%20et%20Accessoires/1.%20Moteur/Moteur%20Profalux%20Zigbee/Notice%20SAV%20Moteur%20Radio%20CalypsHOME%20-%20A%20partir%20de%20Septembre%202021%20-%20NSAV061.pdf).
- [Zigbee2MQTT : moteur Profalux MOT-C1ZxxC/F](https://www.zigbee2mqtt.io/devices/MOT-C1ZxxC_F.html).
- [Zigbee2MQTT : télécommande Profalux MAI-ZTM20C](https://www.zigbee2mqtt.io/devices/MAI-ZTM20C.html).
- [Zigbee2MQTT : ouverture et fermeture de l'association par MQTT](https://www.zigbee2mqtt.io/guide/usage/mqtt_topics_and_messages.html#zigbee2mqtt-bridge-request-permit-join).
