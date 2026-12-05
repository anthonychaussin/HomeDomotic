# Infrastructure

Lire `AGENTS.md` à la racine, `README.md` et `supabase/AGENTS.md` pour le relais distant. Ce projet référence Application, qui référence Domain.

- Implémenter les ports avec PostgreSQL, MQTT et HTTP ; conserver SQL paramétré et les mises à jour transactionnelles de l'état, des événements, des agrégats et des runs.
- Les workers collectent les entrées météo/réseau/MQTT ou synchronisent Supabase, puis délèguent la logique métier à Application. Ne pas utiliser `IServiceProvider` pour récupérer un cas d'usage.
- Une commande Supabase `processing` expire après 60 secondes, se revendique avec un nouveau jeton et se tente au plus trois fois. La mise à jour finale doit vérifier ce jeton. `done` signifie publication MQTT réussie.
- Les rampes persistées reprennent après redémarrage ; le run d'automatisation reste `started` jusqu'à leur dernière publication. Vérifier les cas d'écrasement et d'échec.
- Ne pas synchroniser les événements détaillés vers Supabase ni lier la disponibilité locale à celle du relais distant.
- Les messages `zigbee2mqtt/{id}/availability` décrivent la joignabilité Zigbee, pas la disponibilité de Supabase. Conserver l'état rapporté et calculer l'état effectif avec le rôle `light` ; les volets gardent leur position.
