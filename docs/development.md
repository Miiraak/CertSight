# Guide de développement — CertSight

## 1. Prérequis

| Outil | Version |
|---|---|
| SDK .NET | 10.0.100 ou plus récent en 10.0 (fixé par `global.json`) |
| PostgreSQL | 18 |
| IDE | Visual Studio 2026, JetBrains Rider ou VS Code + C# Dev Kit |
| Git | Version récente |

Visual Studio 2022 ne prend pas en charge .NET 10 : utiliser Visual Studio 2026 ou un autre IDE compatible.

---

## 2. Mise en place

### 2.1. Cloner le dépôt et restaurer

```bash
git clone https://github.com/Miiraak/CertSight.git
cd CertSight
dotnet tool restore
dotnet restore
```

Dans Visual Studio 2026, ouvrir ensuite `CertSight.slnx`.

### 2.2. Démarrer PostgreSQL

Le plus simple en développement est le conteneur défini par `compose.yaml` à la racine (Docker reste facultatif en production) :

```bash
docker compose up -d
```

Une installation locale de PostgreSQL 18 convient aussi, avec un rôle `certsight` / `certsight` disposant du droit `CREATEDB` (requis par les tests d'intégration).

### 2.3. Configurer la chaîne de connexion et les clés partagées

Les secrets de développement sont stockés hors du dépôt avec `dotnet user-secrets`.
Configurer **les deux projets**, avec le même chemin absolu pour le trousseau Data Protection.
Il chiffre les mots de passe SMTP dans le Web et permet au Worker de les déchiffrer.

Sous Linux (Bash) :

```bash
CS="Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight"
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Web
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Worker
KEYS="$HOME/.certsight/keys"
mkdir -p "$KEYS" && chmod 700 "$KEYS"
dotnet user-secrets set "DataProtection:KeysPath" "$KEYS" --project src/CertSight.Web
dotnet user-secrets set "DataProtection:KeysPath" "$KEYS" --project src/CertSight.Worker
```

Sous Windows (PowerShell) :

```powershell
$cs = 'Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight'
$keys = Join-Path $env:LOCALAPPDATA 'CertSight\keys'
New-Item -ItemType Directory -Force $keys | Out-Null
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
icacls $keys /inheritance:r /grant:r "*${sid}:(OI)(CI)F" '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F'
dotnet user-secrets set "ConnectionStrings:CertSight" $cs --project src/CertSight.Web
dotnet user-secrets set "ConnectionStrings:CertSight" $cs --project src/CertSight.Worker
dotnet user-secrets set "DataProtection:KeysPath" $keys --project src/CertSight.Web
dotnet user-secrets set "DataProtection:KeysPath" $keys --project src/CertSight.Worker
```

Sans cette chaîne de connexion, le Web et le Worker refusent de démarrer (`Connection string 'ConnectionStrings:CertSight' is missing`).
Sans `DataProtection:KeysPath`, le Web démarre mais refuse l'enregistrement des paramètres SMTP.
Après modification, redémarrer les deux processus. Ne pas supprimer le trousseau :
les mots de passe SMTP existants en dépendent. Ne jamais placer ces clés dans le dépôt.

### 2.4. Créer la base de données

```bash
dotnet ef database update --project src/CertSight.Infrastructure --startup-project src/CertSight.Web
```

### 2.5. Lancer l'application

Dans deux terminaux :

```bash
dotnet run --project src/CertSight.Web
dotnet run --project src/CertSight.Worker
```

Le Web écoute sur `https://localhost:7117`. HTTPS est obligatoire, même en développement (cookies `Secure`) : approuver une fois le certificat de développement avec `dotnet dev-certs https --trust`.

### 2.6. Créer le premier compte

Ouvrir `https://localhost:7117/Account/Register` et créer le compte MSP et son administrateur (mot de passe de 12 caractères minimum, avec majuscule, minuscule, chiffre et caractère spécial). L'application connecte ensuite directement cet administrateur.

---

## 3. Tests

| Type | Emplacement | Trait xUnit | Dépendances |
|---|---|---|---|
| Unitaires | `tests/*.Tests` | aucun | aucune |
| Intégration | `tests/CertSight.Infrastructure.Tests`, `tests/CertSight.Web.Tests` | `[Trait("Category", "Integration")]` | PostgreSQL |
| Architecture | `tests/CertSight.Architecture.Tests` | aucun | aucune |

```bash
# Tous les tests (PostgreSQL requis)
dotnet test --ignore-exit-code 8

# Tests unitaires uniquement
dotnet test --filter-not-trait "Category=Integration" --ignore-exit-code 8

# Tous les tests avec couverture de code (PostgreSQL requis)
dotnet test --ignore-exit-code 8 --results-directory TestResults --coverage --coverage-output-format cobertura
python3 .github/scripts/check-coverage.py TestResults CertSight.Core=80
```

Règles :

- Les tests utilisent xUnit v3 sur **Microsoft.Testing.Platform**, activé par la section `"test": { "runner": "Microsoft.Testing.Platform" }` de `global.json` (configuration par défaut des modèles `dotnet new xunit3`).
- Les tests d'intégration lisent la variable d'environnement `ConnectionStrings__CertSight` et créent explicitement une base vide dédiée et unique avec `TestDatabase.CreateAsync()`, puis appliquent les migrations ; la base est supprimée à la fin. Le rôle doit pouvoir se connecter à la base administrative `postgres` et disposer de `CREATEDB`. Comme en production, les migrations ciblent une base déjà créée : cela évite les fermetures de connexion à une base inexistante pendant l'authentification SCRAM sous Windows.
- `TestDatabase.CreateContext()` crée un contexte sans locataire : les filtres globaux masquent alors les entités `ITenantOwned`. Pour les relire, passer un locataire avec `TestDatabase.CreateContext(TestTenant.For(mspAccountId, userId, role))`.
- Les tests du Web démarrent l'application en mémoire (`WebApplicationFactory`, environnement `Testing`, client HTTPS) et soumettent les formulaires avec leur jeton antiforgery. Ils utilisent des clés Data Protection éphémères en mémoire et ne lisent jamais le trousseau du poste (`%LOCALAPPDATA%\ASP.NET\DataProtection-Keys` sous Windows).
- Aucun test ne dépend d'Internet : serveurs TLS locaux, résolveurs DNS simulés et réponses RDAP enregistrées.
- L'heure courante est injectée via `TimeProvider` (`FakeTimeProvider` dans les tests).
- Le code de sortie 8 signifie qu'aucun test n'a été exécuté dans un projet (projet encore vide ou ne contenant que des tests d'intégration) : `--ignore-exit-code 8` le tolère.

La CI exécute les tests unitaires et d'intégration sur Linux avec PostgreSQL 18,
et sur Windows avec PostgreSQL fourni par le runner (actuellement 17).
Sur Linux, elle mesure la couverture de code (`Microsoft.Testing.Extensions.CodeCoverage`)
et échoue si moins de 80 % des lignes de `CertSight.Core` sont couvertes ;
le tableau de couverture apparaît dans le résumé du workflow.

La CI construit aussi les archives autonomes avec le même script que la release
(`.github/scripts/package.sh`), les extrait dans un dossier temporaire et vérifie
les migrations (deux passages), l'inscription HTTPS, l'enregistrement SMTP avec
un trousseau persistant et un cycle du Worker. Aucun domaine externe ni e-mail
réel n'est sollicité. Sous Windows, le script compile aussi l'installeur
(`deploy/windows/certsight.iss`, Inno Setup 6 préinstallé sur le runner) ; la CI
l'exécute en mode silencieux, vérifie les services, HTTPS et le Worker, le
réexécute en mise à jour puis le désinstalle. Pour construire localement le
paquet Windows, installer [Inno Setup 6](https://jrsoftware.org/isinfo.php).
Les archives et l'installeur validés sont disponibles sept jours dans
les artefacts `preview-linux-x64` et `preview-win-x64` du workflow CI ;
ce sont des versions de prévisualisation, pas une release `v1.0.0`.
Ce contrôle ne remplace pas la validation manuelle des services décrite dans
[deployment.md §9](deployment.md#9-validation-avant-publication).

---

## 4. Migrations EF Core

```bash
# Ajouter une migration
dotnet ef migrations add <NomEnPascalCase> --project src/CertSight.Infrastructure --startup-project src/CertSight.Web

# Appliquer les migrations
dotnet ef database update --project src/CertSight.Infrastructure --startup-project src/CertSight.Web
```

Les migrations se trouvent dans `src/CertSight.Infrastructure/Migrations/`. Le test `MigrationsAreUpToDateWithModel` échoue si le modèle a été modifié sans migration correspondante.

Une migration est relue comme du code : vérifier les index, les suppressions de colonnes et la compatibilité avec les données existantes.

---

## 5. Qualité du code

```bash
# Formater le code (la CI échoue si le code n'est pas formaté)
dotnet format

# Vérifier sans modifier
dotnet format --verify-no-changes
```

- Les avertissements du compilateur sont bloquants (`TreatWarningsAsErrors`).
- Les types nullables sont activés dans tous les projets.
- Les versions des paquets NuGet sont déclarées uniquement dans `Directory.Packages.props`.

### 5.1. Mettre à jour la Public Suffix List

La Public Suffix List est embarquée dans `src/CertSight.Infrastructure/Monitoring/public_suffix_list.dat` : l'application ne la télécharge pas. Pour la mettre à jour, à la racine du dépôt :

```bash
curl -fsSL -o src/CertSight.Infrastructure/Monitoring/public_suffix_list.dat https://publicsuffix.org/list/public_suffix_list.dat
```

Puis lancer les tests (`PublicSuffixListTests`) et committer le fichier. Les domaines existants gardent leur domaine enregistré jusqu'à leur prochaine modification.

---

## 6. Intégration continue

| Workflow | Déclencheur | Rôle |
|---|---|---|
| `ci.yml` | Push sur `main`, pull request | Dépendances vulnérables, format, build, tests (Linux + PostgreSQL, Windows), couverture de code (≥ 80 % sur `CertSight.Core`), archives autonomes validées, installeur Windows installé, mis à jour et désinstallé |
| `docs.yml` | Modification d'un fichier Markdown | Lint Markdown et vérification des liens internes |
| `release.yml` | Manuel uniquement (version saisie, branche `main`) | CI complète, archives Windows/Linux, installeur `-setup.exe`, sommes de contrôle, tag `vX.Y.Z` et release GitHub |

La CI échoue si un paquet NuGet, direct ou transitif, fait l'objet d'une vulnérabilité connue. Corriger en mettant à jour sa version dans `Directory.Packages.props`.

Le dépôt étant privé sur l'offre gratuite de GitHub, CodeQL et la protection de branche ne sont pas disponibles. La sécurité de la chaîne logicielle repose sur :

- la vérification des dépendances vulnérables dans `ci.yml` ;
- les alertes et mises à jour de sécurité Dependabot, à activer et vérifier par un administrateur (*Settings → Advanced Security → Dependabot alerts* et *Dependabot security updates*) ;
- la règle de [CONTRIBUTING.md](../CONTRIBUTING.md) : toute modification de `main` passe par une pull request dont la CI est verte.

Le processus de contribution (branches, commits, pull requests) est décrit dans [CONTRIBUTING.md](../CONTRIBUTING.md).

---

## 7. Surveillance, administration et tests de bout en bout

La procédure de test de bout en bout (compte, domaines de démonstration `badssl.com` et `unknown.nothere.no`, Worker, état Web et application locale Windows) est dans [tester.md](tester.md). Le fonctionnement de la surveillance et de l'administration est décrit dans le [guide utilisateur](guide-utilisateur.md) ; les réglages `Monitoring` dans [deployment.md §8](deployment.md#8-référence-de-configuration).

`CertSight.Server` cible Windows Forms (`net10.0-windows`) et se compile aussi
sous Linux grâce au ciblage Windows, sans pouvoir y être exécuté. Ses tests
`CertSight.Server.Tests` s'exécutent uniquement sous Windows ; le projet est
vide sous Linux (code 8 ignoré). La console attend les services installés
`CertSightWeb` et `CertSightWorker`, ainsi que le dossier `web/` voisin de
`server/` dans la distribution. Pour la tester réellement, utiliser l'installeur
Windows ; elle ne pilote pas les processus lancés avec `dotnet run`.
Pour vérifier la compilation des tests Windows depuis Linux :
`dotnet build tests/CertSight.Server.Tests -p:BuildWindowsTests=true`.

Mise en route locale en bref : démarrer PostgreSQL, lancer `src/CertSight.Web` (en `Development`, il applique les migrations), lancer `src/CertSight.Worker` dans un second terminal, puis créer le compte MSP (voir [§2.6](#26-créer-le-premier-compte)).
