# Documentation CertSight

Chaque sujet a **un seul document de référence** ; les autres y renvoient. Toute la documentation est en français.

## Par où commencer

| Je suis… | Je lis, dans l'ordre |
|---|---|
| Utilisateur ou évaluateur | [tester.md](tester.md), puis [guide-utilisateur.md](guide-utilisateur.md) |
| Administrateur système | [deployment.md](deployment.md), puis [guide-utilisateur.md §5](guide-utilisateur.md#5-administration-du-serveur) |
| Développeur | [development.md](development.md), [architecture.md](architecture.md), [security.md](security.md), puis [../CONTRIBUTING.md](../CONTRIBUTING.md) |
| Chef de projet ou relecteur | [conception.md](conception.md), puis [ROADMAP.md](ROADMAP.md) |

## Documents

| Document | Sujet de référence | Contenu |
|---|---|---|
| [tester.md](tester.md) | Recette d'une installation | Pile Docker Compose, domaines de démonstration (`badssl.com`, `unknown.nothere.no`), analyses SSL/TLS, DNS, nom de domaine et site web, Worker, domaine interne |
| [demo.md](demo.md) | Scénario de démonstration MVP | Jeu de données, notifications SMTP, alertes, note globale et isolation des clients |
| [guide-utilisateur.md](guide-utilisateur.md) | Utilisation | Principe de surveillance, paramètres et seuils, vérifications immédiates, statuts, note globale, alertes, comptes, administration du serveur dans le Web, dépannage |
| [deployment.md](deployment.md) | Docker Compose, HTTPS, configuration | Installation sur Linux, Nginx Proxy Manager ou certificat monté, mise à jour, sauvegardes, **référence de toutes les clés de configuration** (§8) |
| [architecture.md](architecture.md) | Conception technique | Conteneurs, solution, modèle de données, multi-clients, moteur du Worker, alertes, décisions techniques |
| [security.md](security.md) | Sécurité | Isolation des clients, garde anti-SSRF, secrets, authentification, durcissement des conteneurs |
| [development.md](development.md) | Développement | Environnement, tests, construction des images, recette Compose, intégration continue |
| [ROADMAP.md](ROADMAP.md) | Planification | Jalons POC et MVP, sprints, tâches, Definition of Done |
| [conception.md](conception.md) | Cahier de conception | Contexte, objectifs, fonctionnalités, architecture générale, modèle commercial |

Les documents racine du dépôt : [README](../README.md), [CONTRIBUTING](../CONTRIBUTING.md), [SECURITY](../SECURITY.md).

## Conventions

- Les commentaires du code citent les sections de [security.md](security.md), [architecture.md](architecture.md) et [ROADMAP.md](ROADMAP.md) : **ne pas renuméroter** leurs sections.
- Contrôle automatique à chaque pull request : lint Markdown (`.markdownlint-cli2.yaml`) et vérification des liens (workflow `docs.yml`).
- En local : `npx markdownlint-cli2 "README.md" "docs/*.md"`.
