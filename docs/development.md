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

Le plus simple en développement est un conteneur Docker (Docker reste facultatif en production) :

```bash
docker run -d --name certsight-db \
  -e POSTGRES_USER=certsight \
  -e POSTGRES_PASSWORD=certsight \
  -e POSTGRES_DB=certsight \
  -p 5432:5432 \
  postgres:18
```

Une installation locale de PostgreSQL 18 convient aussi, avec un rôle `certsight` / `certsight` disposant du droit `CREATEDB` (requis par les tests d'intégration).

### 2.3. Configurer la chaîne de connexion

Les secrets de développement sont stockés hors du dépôt avec `dotnet user-secrets` :

```bash
CS="Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight"
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Web
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Worker
```

Sans cette chaîne de connexion, le Web et le Worker refusent de démarrer (`Connection string 'ConnectionStrings:CertSight' is missing`).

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
```

Règles :

- Les tests utilisent xUnit v3 sur **Microsoft.Testing.Platform**, activé par la section `"test": { "runner": "Microsoft.Testing.Platform" }` de `global.json` (configuration par défaut des modèles `dotnet new xunit3`).
- Les tests d'intégration lisent la variable d'environnement `ConnectionStrings__CertSight` et créent une base dédiée et unique par exécution, supprimée à la fin.
- `TestDatabase.CreateContext()` crée un contexte sans locataire : les filtres globaux masquent alors les entités `ITenantOwned`. Pour les relire, passer un locataire avec `TestDatabase.CreateContext(TestTenant.For(mspAccountId, userId, role))`.
- Les tests du Web démarrent l'application en mémoire (`WebApplicationFactory`, environnement `Testing`, client HTTPS) et soumettent les formulaires avec leur jeton antiforgery. Ils utilisent des clés Data Protection éphémères en mémoire et ne lisent jamais le trousseau du poste (`%LOCALAPPDATA%\ASP.NET\DataProtection-Keys` sous Windows).
- Aucun test ne dépend d'Internet : serveurs TLS locaux, résolveurs DNS simulés et réponses RDAP enregistrées.
- L'heure courante est injectée via `TimeProvider` (`FakeTimeProvider` dans les tests).
- Le code de sortie 8 signifie qu'aucun test n'a été exécuté dans un projet (projet encore vide ou ne contenant que des tests d'intégration) : `--ignore-exit-code 8` le tolère.

La CI exécute les tests d'intégration sur Linux avec un service PostgreSQL 18, et les tests unitaires sur Windows.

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
| `ci.yml` | Push sur `main`, pull request | Dépendances vulnérables, format, build, tests (Linux + PostgreSQL, Windows) |
| `docs.yml` | Modification d'un fichier Markdown | Lint Markdown et vérification des liens internes |
| `release.yml` | Tag `vX.Y.Z` | Tests, publication autonome Windows/Linux, release GitHub |

Tant que la solution n'existe pas, les jobs .NET de `ci.yml` sont ignorés automatiquement.

La CI échoue si un paquet NuGet, direct ou transitif, fait l'objet d'une vulnérabilité connue. Corriger en mettant à jour sa version dans `Directory.Packages.props`.

Le dépôt étant privé sur l'offre gratuite de GitHub, CodeQL et la protection de branche ne sont pas disponibles. La sécurité de la chaîne logicielle repose sur :

- la vérification des dépendances vulnérables dans `ci.yml` ;
- les alertes et mises à jour de sécurité Dependabot (*Settings → Advanced Security → Dependabot alerts* et *Dependabot security updates*) ;
- la règle de [CONTRIBUTING.md](../CONTRIBUTING.md) : toute modification de `main` passe par une pull request dont la CI est verte.

Le processus de contribution (branches, commits, pull requests) est décrit dans [CONTRIBUTING.md](../CONTRIBUTING.md).

## Surveillance (MVP)

Le Worker vérifie périodiquement chaque domaine actif : certificat SSL/TLS, DNS et expiration du nom de domaine (RDAP, au plus une fois par 24 h).

Gestion depuis l'interface :

- **Paramètres** (menu, administrateur MSP) : intervalle de contrôle (15 min à 7 jours, 6 h par défaut) et activation de chaque type de contrôle (SSL, DNS, nom de domaine), par compte MSP.
- **Page d'un domaine** : boutons « Tout vérifier », « Vérifier le SSL », « Vérifier le DNS » et « Vérifier le nom de domaine » (exécution immédiate).
- **Liste des domaines** et **Paramètres** : « Tout vérifier maintenant » contrôle immédiatement jusqu'à 20 domaines actifs du compte ; les suivants sont mis en file et traités par le Worker à son prochain passage (`PollInterval`, 15 s par défaut).
- **Bannière Worker** (accueil, domaines, paramètres) : reflète l'état réel du Worker et se met à jour seule toutes les 15 s, sans recharger la page. « Surveillance automatique inactive » apparaît si le Worker n'a plus donné signe de vie depuis 3 battements (30 s minimum) ou n'a jamais démarré ; « en pause » si un administrateur du serveur l'a suspendu ; une alerte rouge si son dernier cycle a échoué. Chaque cas disparaît dès que le problème est corrigé (Worker relancé, reprise, cycle réussi).
- **Comptes** (menu « Utilisateurs », administrateur MSP) : recherche et filtre par rôle, dernière connexion, verrouillage ; sur chaque utilisateur : désactiver/réactiver, réinitialiser le mot de passe (à changer à la prochaine connexion), déverrouiller, fermer les sessions, passer opérateur ↔ client, supprimer (jamais un administrateur ni soi-même). Le nom du compte MSP se change dans **Paramètres**.
- **Serveur** (menu « Serveur », `/admin/server`) : réservé aux administrateurs du plus ancien compte MSP (propriétaire de l'installation), car le Worker est partagé par tous les comptes. Affiche l'état du Worker (hôte, version, démarrage, dernier cycle et sa durée, dernière purge), de la base (latence, taille, migrations en attente), la file de vérifications et les compteurs globaux ; actions : lancer un cycle, mettre en pause/reprendre, purger l'historique, redémarrer le Worker, lancer un diagnostic (base, DNS, TLS sortant, RDAP). Le Worker applique ces ordres en moins de 10 s. Le redémarrage arrête le Worker : il repart seul sous systemd (`Restart=always`) ou comme service Windows, mais pas avec `dotnet run`.

**Alertes** (menu « Alertes », tuile et tableau sur l'accueil) : après chaque contrôle, les alertes sont recalculées à partir des derniers résultats. Une seule alerte non résolue existe par domaine et type ; elle monte en gravité si la situation s'aggrave et se résout toute seule quand la condition disparaît. Les administrateurs et opérateurs MSP peuvent la « prendre en charge » ou la « résoudre » ; les clients la consultent seulement.

| Type | Gravité |
|---|---|
| Certificat ou nom de domaine : 30 / 14 / 7 jours ou expiré | Information / Important / Critique |
| Certificat invalide (chaîne non fiable, nom d'hôte non couvert) | Critique |
| Certificat modifié, enregistrements DNS modifiés | Information |
| 3 échecs consécutifs (SSL ou DNS) | Important |

Rétention : le Worker supprime chaque heure l'historique plus vieux que `RetentionPeriod` (90 jours par défaut, `0` pour désactiver) en gardant toujours le dernier résultat de chaque domaine.

Réglages techniques (section `Monitoring`, Worker) :

| Clé | Défaut | Rôle |
|---|---|---|
| `PollInterval` | `00:00:15` | Fréquence de recherche des domaines à contrôler (et des vérifications demandées) |
| `HeartbeatInterval` | `00:00:10` | Signe de vie du Worker, y compris pendant un cycle long ; délai de prise en compte des ordres de la console |
| `CheckTimeout` | `00:00:15` | Délai maximum d'un contrôle |
| `MaxParallelChecks` | `8` | Contrôles simultanés |
| `RdapBootstrapUrl` | `https://data.iana.org/rdap/dns.json` | Liste IANA des serveurs RDAP par extension (cache 24 h) |
| `RdapBaseUrl` | `https://rdap.org/domain/` | Serveur RDAP de repli si le registre de l'extension ne répond pas |
| `RetentionPeriod` | `90.00:00:00` | Durée de conservation de l'historique (`00:00:00` = illimitée) |
| `AllowPrivateAddresses` | `false` | Désactive la garde anti-SSRF (tests et laboratoire uniquement) |

Mise en route locale :

1. Démarrer PostgreSQL et définir `ConnectionStrings__CertSight` (Web et Worker).
2. Lancer `src/CertSight.Web` en `Development` : il applique les migrations au démarrage (ailleurs : `dotnet ef database update --project src/CertSight.Infrastructure --startup-project src/CertSight.Web`).
3. Dans un second terminal, lancer `src/CertSight.Worker`.
4. Créer le compte MSP, une organisation, puis un domaine ; ouvrir sa page et cliquer « Tout vérifier » (le Worker contrôle ensuite le domaine automatiquement). Régler l'intervalle dans **Paramètres**.

Certains registres (par ex. .ch et .li) ne publient pas la date d'expiration par RDAP : le domaine reste alors sans date d'expiration.

Le Web et le Worker doivent pouvoir joindre les domaines surveillés (TCP, port du domaine) et un résolveur DNS.
