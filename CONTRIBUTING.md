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

4. **Pull request.** Ouvrir une pull request vers `main` en remplissant le modèle, avec `Closes #<numéro>`. Avant de demander une revue, exécuter les validations de [development.md §5](docs/development.md#5-conventions).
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

Le projet suit le [versionnage sémantique](https://semver.org/lang/fr/). La version `v1.0.0` sera publiée après la refonte du Sprint 07 (voir la [roadmap](docs/ROADMAP.md#1-vue-densemble)).

La publication se lance uniquement à la main, depuis `main` :

1. Ouvrir **Actions → Release → Run workflow**.
2. Laisser la branche `main` et saisir la version sans `v` (par exemple `0.2.0`, ou `0.2.0-rc.1` pour une préversion).
3. Cliquer sur **Run workflow**.

Équivalent en ligne de commande :

```bash
gh workflow run release.yml --ref main -f version=0.2.0
```

Le workflow `release.yml` refuse une autre branche, une version mal formée ou un tag existant. Il exécute la CI complète, construit et publie les images Docker `linux/amd64` et `linux/arm64` sur GHCR avec SBOM et attestation de provenance, puis joint `compose.yaml`, `compose.secrets.yaml`, `compose.tls.yaml`, `.env.example` et `upgrade-from-beta.sql` à la release GitHub. Aucune archive ni aucun installeur n'est publié : les images GHCR sont le seul livrable. Une version avec suffixe (`-rc.1`) est publiée comme préversion.

---

## 4. Signaler une vulnérabilité

Ne pas ouvrir d'issue publique : suivre la procédure de [SECURITY.md](SECURITY.md).
