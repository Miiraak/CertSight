# Contribuer à CertSight

Merci de contribuer à CertSight. Ce guide décrit le processus à suivre pour toute modification.

Documents de référence :

- [Index de la documentation](docs/README.md) — tous les documents, par profil.
- [Conception](docs/conception.md) — vision et périmètre du produit.
- [Roadmap POC / MVP](docs/ROADMAP.md) — planification et Definition of Done.
- [Architecture](docs/architecture.md) — structure et conventions techniques.
- [Développement](docs/development.md) — mise en place de l'environnement et tests.
- [Sécurité](docs/security.md) — exigences de sécurité.

---

## 1. Processus

1. **Issue.** Toute modification part d'une issue (modèle « Fonctionnalité / tâche » ou « Bug »), rattachée au milestone du sprint.
2. **Branche.** Créer une branche courte depuis `main` :

   | Type | Nom de branche |
   |---|---|
   | Fonctionnalité | `feature/<id-tache>-<description>` (ex. `feature/S02-02-ssl-checker`) |
   | Correction | `fix/<numero-issue>-<description>` |
   | Documentation | `docs/<description>` |
   | Outillage / CI | `chore/<description>` |

3. **Commits.** Messages en anglais au format [Conventional Commits](https://www.conventionalcommits.org/) :

   ```text
   feat(ssl): capture certificate chain errors
   fix(worker): release monitor lock on timeout
   docs: add deployment guide
   ```

   Types utilisés : `feat`, `fix`, `docs`, `test`, `refactor`, `perf`, `build`, `ci`, `chore`.

4. **Pull request.** Ouvrir une pull request vers `main` en remplissant le modèle, avec `Closes #<numéro>`.
5. **Revue et CI.** La pull request est fusionnée uniquement lorsque la CI est verte et que la pull request a été relue. Aucun push direct sur `main` : la protection de branche n'étant pas disponible pour ce dépôt privé, cette règle est appliquée par convention.
6. **Fusion.** Fusion en *squash* ; le titre de la pull request devient le message de commit et respecte donc le format Conventional Commits.

---

## 2. Exigences d'une pull request

- Respecte la [Definition of Done](docs/ROADMAP.md#32-definition-of-done-toute-tâche).
- Reste centrée sur une seule issue.
- Ajoute ou met à jour les tests des règles métier modifiées.
- Ajoute un test d'isolation pour toute nouvelle donnée exposée (voir [security.md](docs/security.md#2-isolation-des-données)).
- Met à jour la documentation concernée.
- Ne contient aucun secret.

---

## 3. Versions et releases

Le projet suit le [versionnage sémantique](https://semver.org/lang/fr/). Chaque fin de sprint produit une version (voir la [roadmap](docs/ROADMAP.md#1-vue-densemble)).

Pour publier une version depuis `main` à jour :

```bash
git tag v0.2.0
git push origin v0.2.0
```

Le workflow `release.yml` exécute les tests, publie les versions autonomes Windows et Linux et crée la release GitHub avec ses notes générées automatiquement.

---

## 4. Signaler une vulnérabilité

Ne pas ouvrir d'issue publique : suivre la procédure de [SECURITY.md](SECURITY.md).
