## Description

<!-- Ce que change cette pull request et pourquoi. -->

Closes #

## Type de changement

- [ ] Fonctionnalité
- [ ] Correction de bug
- [ ] Documentation
- [ ] Outillage / CI
- [ ] Refactorisation

## Comment tester

<!-- Étapes permettant au relecteur de vérifier le comportement. -->

## Definition of Done

- [ ] La CI est verte (format, build, tests, recette Compose).
- [ ] Si `compose*.yaml`, `.env.example` ou `Dockerfile` changent : `docker compose config --quiet` et la recette de `docs/development.md` §4 réussissent.
- [ ] Les règles métier ajoutées ou modifiées sont couvertes par des tests.
- [ ] Les nouvelles données exposées respectent l'isolation multi-clients et disposent d'un test d'isolation.
- [ ] Les contrôles réseau passent par la garde anti-SSRF.
- [ ] La documentation concernée est à jour.
- [ ] Aucun secret n'est présent dans le code, les logs ou la configuration.
