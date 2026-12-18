# Guide de développement — CertSight

## 1. Prérequis

| Outil | Version |
|---|---|
| SDK .NET | 10.0.100 ou plus récent en 10.0 (fixé par `global.json`) |
| Docker Engine | 24 ou plus récent |
| Docker Compose | Plugin v2 |
| PostgreSQL | 18 (fourni par Compose pour le développement et les tests) |
| IDE | JetBrains Rider ou VS Code + C# Dev Kit |
| Git | Version récente |

## 2. Mise en place

### 2.1. Cloner le dépôt et restaurer

```bash
git clone https://github.com/Miiraak/CertSight.git
cd CertSight
dotnet tool restore
dotnet restore
```

### 2.2. Démarrer PostgreSQL de développement

```bash
docker compose -p certsight-dev -f compose.dev.yaml up -d --wait
```

La base écoute uniquement sur `127.0.0.1:5432` avec le compte de développement `certsight`. Ces identifiants sont réservés au poste de développement et ne doivent pas être utilisés en production.

### 2.3. Configurer la chaîne de connexion et les clés partagées

Stocker les secrets de développement hors du dépôt avec `dotnet user-secrets`. Le Web et le Worker doivent utiliser la même connexion et le même dossier de clés Data Protection, qui protège les mots de passe SMTP enregistrés.

```bash
CS="Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight"
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Web
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Worker
KEYS="$HOME/.certsight/keys"
mkdir -p "$KEYS" && chmod 700 "$KEYS"
dotnet user-secrets set "DataProtection:KeysPath" "$KEYS" --project src/CertSight.Web
dotnet user-secrets set "DataProtection:KeysPath" "$KEYS" --project src/CertSight.Worker
```

Sans connexion PostgreSQL, le Web et le Worker refusent de démarrer. Sans `DataProtection:KeysPath`, le Web démarre mais refuse l'enregistrement des paramètres SMTP. Ne jamais placer la chaîne de connexion ni les clés dans le dépôt ; ne pas supprimer un trousseau utilisé, car les mots de passe SMTP en dépendent.

### 2.4. Créer le schéma

```bash
dotnet ef database update --project src/CertSight.Infrastructure --startup-project src/CertSight.Web
```

### 2.5. Lancer l'application

Dans deux terminaux :

```bash
ASPNETCORE_URLS=http://localhost:5136 dotnet run --no-launch-profile --project src/CertSight.Web
dotnet run --project src/CertSight.Worker
```

Le Web écoute sur `http://localhost:5136`. Ouvrir `/Account/Register` et créer le premier compte MSP. Le HTTP est réservé au poste de développement ; la production doit être publiée derrière le reverse proxy HTTPS.

Les modifications du code serveur nécessitent le redémarrage du processus concerné. Dans le déploiement Compose, les migrations sont appliquées par le service `migrate` avant le démarrage du Web et du Worker.

## 3. Tests

| Type | Emplacement | Trait xUnit | Dépendances |
|---|---|---|---|
| Unitaires | `tests/*.Tests` | aucun | aucune |
| Intégration | `tests/CertSight.Infrastructure.Tests`, `tests/CertSight.Web.Tests` | `[Trait("Category", "Integration")]` | PostgreSQL |
| Architecture | `tests/CertSight.Architecture.Tests` | aucun | aucune |

```bash
# Tous les tests (PostgreSQL requis)
dotnet test --ignore-exit-code 8

# Tests unitaires et d'architecture uniquement
dotnet test --filter-not-trait "Category=Integration" --ignore-exit-code 8

# Tous les tests avec couverture
dotnet test --ignore-exit-code 8 --results-directory TestResults --coverage --coverage-output-format cobertura
```

Les tests d'intégration créent des bases PostgreSQL temporaires, puis les suppriment. Le rôle lu dans `ConnectionStrings__CertSight` doit disposer de `CREATEDB`. Les tests du Web utilisent un hôte en mémoire, des clients HTTPS et des formulaires avec jeton antiforgery.

## 4. CI et recette Compose

La CI s'exécute sous Linux, restaure, analyse les dépendances, vérifie le format, compile, teste, construit les images et les analyse pour détecter les vulnérabilités corrigibles de niveau élevé ou critique. La recette Compose teste le proxy HTTPS et les WebSockets, la création du premier MSP, la protection du mot de passe SMTP, le signe de vie du Worker, la restauration, la rotation du mot de passe PostgreSQL et le HTTPS direct avec une chaîne PEM.

Une exécution réussie ne publie aucun artefact. La CI conserve trois jours les rapports TRX si la suite de tests échoue, ou les derniers journaux si la recette Compose échoue. La couverture est affichée dans le résumé du job ; les dépendances NuGet et les couches Docker sont mises en cache, pas publiées comme artefacts.

Pour exécuter la recette localement, avec Docker et OpenSSL, créer un projet de test séparé :

```bash
for target in web worker migrate; do docker build --target "$target" -t "certsight-$target:ci" .; done
export COMPOSE_PROJECT_NAME="certsight-ci-$(date +%s)"
export CERTSIGHT_PROXY_NETWORK="$COMPOSE_PROJECT_NAME-proxy"
export POSTGRES_PASSWORD="$(openssl rand -hex 32)"
bash .github/scripts/compose-smoke.sh
docker compose --env-file .env.example -f compose.yaml -f compose.ci.yaml down --volumes
docker network rm "$CERTSIGHT_PROXY_NETWORK"
```

Pour vérifier une mise à jour et le retour arrière en plus de la recette standard, construire les trois images candidates sous un tag local distinct, puis définir `CERTSIGHT_SMOKE_UPGRADE_TAG` à ce tag. La recette démarre avec `:ci`, monte de version, puis restaure la sauvegarde dans un autre projet resté sur `:ci`.

## 5. Conventions

- Les versions NuGet sont centralisées dans `Directory.Packages.props` ; les outils .NET sont épinglés dans `.config/dotnet-tools.json`.
- Le code, les identifiants et les messages de commit sont en anglais ; la documentation et l'interface sont en français.
- Toute donnée MSP implémente `ITenantOwned` et dispose d'un test d'isolation.
- `IgnoreQueryFilters()` est réservé à la planification du Worker.
- Toute connexion réseau sortante passe par la garde anti-SSRF.
- Le Web et le Worker communiquent uniquement par PostgreSQL.
- Les sections référencées dans les commentaires de code ne sont pas renumérotées.
- Après un changement de code : `dotnet format CertSight.slnx --verify-no-changes`, puis `dotnet test --ignore-exit-code 8`.
- Après une modification de `compose*.yaml` ou `.env.example` : `docker compose --env-file .env.example -f compose.yaml -f compose.ci.yaml config --quiet` avec `POSTGRES_PASSWORD` défini, puis la recette du §4.
- Après une modification documentaire : `npx markdownlint-cli2 "README.md" "docs/*.md"`.
- La Public Suffix List est embarquée dans `src/CertSight.Infrastructure/Monitoring/public_suffix_list.dat`. Pour la mettre à jour, la télécharger uniquement depuis `https://publicsuffix.org/list/public_suffix_list.dat`, remplacer ce fichier et relancer les tests.

Les procédures de déploiement et la référence complète de configuration sont dans [deployment.md](deployment.md), §8.
