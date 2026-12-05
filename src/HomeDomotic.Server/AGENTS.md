# Hôte ASP.NET Core

Ce projet est la couche de présentation et de composition. Lire `AGENTS.md` à la racine et `README.md`.

- `Program.cs` enregistre les adaptateurs derrière les interfaces d'Application et initialise PostgreSQL. L’UI navigateur est dans `web/` (nginx :8080) ; ce projet sert l’API HTTP sur `:8081` et HTTPS Android sur `:8443`. `wwwroot/` ne conserve que les assets partagés (`labels.json`, plan). Les routes `/api/*` acceptent `X-Local-Key` ; les clients Android associés utilisent leur jeton sur HTTPS, sauf les routes administratives d'association et de révocation qui exigent toujours `X-Local-Key`.
- Les routes valident les paramètres HTTP et traduisent les erreurs en réponses ; elles délèguent les décisions métier à Application. Les tâches hébergées démarrent les services sans contenir les règles métier.
- Ce projet peut référencer Infrastructure, Application et Domain. Aucune autre couche ne doit référencer Server.
- Préserver les routes, formes JSON et codes HTTP utilisés par le front React et Android ; ne jamais incorporer `LOCAL_API_KEY` dans les fichiers statiques.
- Vérifier avec `dotnet build HomeDomotic.slnx -p:UseAppHost=false`, `dotnet test HomeDomotic.slnx -p:UseAppHost=false` et `docker compose --profile pi build server web` sur le Pi.
