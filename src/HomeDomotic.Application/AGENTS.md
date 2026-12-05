# Application

Lire `AGENTS.md` à la racine et `README.md`. Ce projet référence seulement Domain.

- Orchestrer les commandes et automatisations avec les interfaces de `Ports.cs`. Les adaptateurs implémentent ces interfaces dans Infrastructure.
- Séparer l'évaluation d'une règle de sa publication MQTT et de la persistance. Injecter les dépendances par constructeur ; ne pas utiliser de localisateur de services.
- Une commande publiée n'est pas un état physique confirmé. Tester les cas d'usage avec des adaptateurs simulés et sans matériel.
