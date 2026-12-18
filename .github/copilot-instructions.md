# Instructions pour les assistants de code

- Code, identifiants et messages de commit en **anglais** (Conventional Commits) ; documentation et interface utilisateur en **français**.
- Avant de proposer un changement : `dotnet format CertSight.slnx --verify-no-changes`, puis `dotnet test --ignore-exit-code 8` (PostgreSQL requis pour l'intégration). Les avertissements sont des erreurs (`TreatWarningsAsErrors`).
- Après une modification de `compose*.yaml`, `.env.example` ou `Dockerfile` : `docker compose --env-file .env.example -f compose.yaml -f compose.ci.yaml config --quiet` (avec `POSTGRES_PASSWORD` défini), puis la recette de `docs/development.md` §4.
- Le déploiement pris en charge est uniquement Docker Compose sur Linux ; ne pas réintroduire de mode natif, d'outil d'administration hors du Web ni de certificat auto-signé.
- Versions NuGet uniquement dans `Directory.Packages.props`.
- Toute donnée liée à un MSP implémente `ITenantOwned` et dispose d'un test d'isolation. `IgnoreQueryFilters()` est réservé à la planification du Worker.
- Tout contrôle réseau sortant passe par la garde anti-SSRF.
- Le Web et le Worker ne communiquent que par la base de données.
- Les commentaires du code citent des sections de `docs/security.md`, `docs/architecture.md` et `docs/ROADMAP.md` : ne pas renuméroter ces sections.
- Mettre à jour la documentation concernée ; la référence de configuration est `docs/deployment.md` §8. Lint : `npx markdownlint-cli2 "README.md" "docs/*.md"`.
