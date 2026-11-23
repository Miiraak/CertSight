# Architecture technique — CertSight

Ce document précise l'architecture décrite dans le [README](../README.md) (§5 à §7) et fixe les conventions que le code doit respecter.

- [1. Vue d'ensemble](#1-vue-densemble)
- [2. Structure de la solution](#2-structure-de-la-solution)
- [3. Règles de dépendance](#3-règles-de-dépendance)
- [4. Modèle de données](#4-modèle-de-données)
- [5. Multi-clients](#5-multi-clients)
- [6. Moteur de supervision](#6-moteur-de-supervision)
- [7. Alertes et notifications](#7-alertes-et-notifications)
- [8. Configuration](#8-configuration)
- [9. Décisions techniques](#9-décisions-techniques)

---

## 1. Vue d'ensemble

```mermaid
flowchart LR
    U["Utilisateurs<br/>(navigateur)"] -->|HTTPS| WEB["CertSight.Web<br/>Blazor (rendu serveur)"]
    WEB --> DB[("PostgreSQL")]
    WRK["CertSight.Worker<br/>BackgroundService"] --> DB
    WRK -->|TLS| T1["Serveurs des domaines"]
    WRK -->|DNS| T2["Résolveurs DNS"]
    WRK -->|HTTPS| T3["Serveurs RDAP"]
    WRK -.->|"SMTP (à venir)"| T4["Serveur de messagerie"]
```

- **CertSight.Web** et **CertSight.Worker** sont deux processus indépendants qui partagent la même base PostgreSQL.
- Le Worker est le seul composant qui effectue des contrôles planifiés. L'envoi d'e-mails (SMTP) lui reviendra : il n'est pas encore livré.
- L'interface web peut déclencher un contrôle immédiat (« Vérifier ») en réutilisant les services de contrôle d'`Infrastructure`.
- Le Web et le Worker ne communiquent **jamais directement** : tout passe par la base. Le Worker écrit son état dans `WorkerHeartbeats` ; le Web écrit ses ordres (pause, cycle, purge, redémarrage) dans `WorkerControls`, que le Worker lit toutes les 10 secondes. Cela fonctionne que les deux processus soient sur la même machine ou non.

---

## 2. Structure de la solution

```text
CertSight.slnx
global.json                      # Version du SDK .NET 10
Directory.Build.props            # Paramètres communs (nullable, avertissements bloquants…)
Directory.Packages.props         # Versions centralisées des paquets NuGet
.config/dotnet-tools.json        # Outils locaux (dotnet-ef)
.editorconfig                    # Conventions de code (vérifiées par dotnet format)
src/
  CertSight.Core/                # Domaine : entités, énumérations, interfaces, règles métier
  CertSight.Infrastructure/      # EF Core, Npgsql, Identity, contrôles SSL/DNS/RDAP, alertes, état du serveur
  CertSight.Web/                 # Blazor (rendu serveur), pages, autorisation, console serveur
  CertSight.Worker/              # Cycle de contrôle, signe de vie, ordres d'administration
tests/
  Directory.Build.props          # Paramètres communs des tests (xUnit v3, Microsoft.Testing.Platform)
  CertSight.Core.Tests/          # Tests unitaires des règles métier
  CertSight.Infrastructure.Tests/# Tests d'intégration (PostgreSQL, serveur TLS local…)
  CertSight.Web.Tests/           # Tests d'autorisation et d'isolation
  CertSight.Architecture.Tests/  # Vérification des dépendances entre projets
docs/                            # Documentation (français)
```

Ces chemins sont utilisés par les workflows GitHub Actions (`.github/workflows/`). Tout changement de structure doit y être répercuté.

---

## 3. Règles de dépendance

```mermaid
flowchart BT
    INFRA["CertSight.Infrastructure"] --> CORE["CertSight.Core"]
    WEB["CertSight.Web"] --> CORE
    WEB --> INFRA
    WRK["CertSight.Worker"] --> CORE
    WRK --> INFRA
```

| Projet | Peut référencer | Ne doit jamais référencer |
|---|---|---|
| `Core` | Bibliothèques de base .NET uniquement | ASP.NET Core, EF Core, Npgsql, `Infrastructure`, `Web`, `Worker` |
| `Infrastructure` | `Core` | `Web`, `Worker` |
| `Web` | `Core`, `Infrastructure` | `Worker` |
| `Worker` | `Core`, `Infrastructure` | `Web` |

Ces règles sont vérifiées par `CertSight.Architecture.Tests`.

Conventions de code :

- Code, identifiants et messages de commit en **anglais** ; documentation et interface utilisateur en **français**.
- Les règles métier (évaluation d'expiration, détection de changement, cycle de vie des alertes) résident dans `Core` et ne dépendent que de `TimeProvider` pour l'heure courante.
- Toutes les dates sont stockées en UTC (`timestamp with time zone`).

---

## 4. Modèle de données

```mermaid
erDiagram
    MspAccount ||--o{ Organization : possède
    MspAccount ||--o{ AppUser : emploie
    MspAccount ||--|| MonitoringSettings : "règle"
    AppUser ||--o{ OrganizationMembership : ""
    Organization ||--o{ OrganizationMembership : ""
    Organization ||--o{ MonitoredDomain : contient
    MonitoredDomain ||--o{ SslCertificateSnapshot : "résultats SSL"
    MonitoredDomain ||--o{ DnsRecordSnapshot : "résultats DNS"
    MonitoredDomain ||--o{ DomainRegistrationSnapshot : "résultats RDAP"
    MonitoredDomain ||--o{ Alert : déclenche
```

| Entité | Champs principaux |
|---|---|
| `MspAccount` | `Id`, `Name`, `CreatedAt`. Racine du locataire ; le plus ancien compte est le propriétaire de l'installation |
| `Organization` | `Id`, `MspAccountId`, `Name` |
| `AppUser` | Utilisateur ASP.NET Core Identity + `MspAccountId`, `DisabledAt`, `MustChangePassword`, `LastSignInAt` ; rôle `MspAdmin`, `MspOperator` ou `ClientUser`. Défini dans `Infrastructure` (dépend d'Identity) |
| `OrganizationMembership` | `MspAccountId`, `AppUserId`, `OrganizationId` (accès des utilisateurs clients) |
| `MonitoredDomain` | `Id`, `MspAccountId`, `OrganizationId`, `Hostname`, `Port`, `RegistrableDomain`, `IsEnabled`, `CheckRequestedAt` (vérification demandée par un utilisateur, traitée par le Worker) |
| `MonitoringSettings` | `MspAccountId`, `CheckIntervalMinutes` (15 à 10 080), `SslEnabled`, `DnsEnabled`, `RegistrationEnabled` : un enregistrement par compte |
| `SslCertificateSnapshot` | `CheckedAt`, `Succeeded`, `Error`, `Subject`, `Issuer`, `NotBefore`, `NotAfter`, `Thumbprint` (SHA-256), `SubjectAlternativeNames`, `ChainValid`, `ChainStatus`, `HostnameMatches`, `CertificateChanged` |
| `DnsRecordSnapshot` | `CheckedAt`, `Succeeded`, `Error`, `Records` (types `A`, `AAAA`, `CNAME`, `MX`, `NS`, triés), `Fingerprint`, `Changes` (différences avec le dernier snapshot réussi) |
| `DomainRegistrationSnapshot` | `CheckedAt`, `Succeeded`, `Error`, `Registrar`, `CreatedAt`, `ExpiresAt` (nullable), `Statuses` |
| `Alert` | `Id`, `MspAccountId`, `MonitoredDomainId`, `Type`, `Severity` (`Info`, `Warning`, `Critical`), `State` (`Open`, `Acknowledged`, `Resolved`), `Message`, `FirstSeenAt`, `LastSeenAt`, `AcknowledgedAt`, `ResolvedAt` |
| `WorkerHeartbeat` | Une ligne (`monitoring`), écrite par le Worker uniquement : `StartedAt`, `LastSeenAt`, intervalles, `IsBusy`, `Host`, `Version`, `LastCycleAt`, `LastCycleChecks`, `LastCycleDurationMs`, `LastError`, `LastPruneAt`, `LastPruneDeleted` |
| `WorkerControl` | Une ligne (`monitoring`), écrite par le Web : `PausedAt`, `RestartRequestedAt`, `CycleRequestedAt`, `PruneRequestedAt` |

`WorkerHeartbeat` et `WorkerControl` sont globales à l'installation (pas de `MspAccountId`) : seule la console serveur y accède.

Distinction nom d'hôte / domaine enregistré (README §6) : `Hostname` (ex. `www.client.ch`) est utilisé pour SSL et DNS ; `RegistrableDomain` (ex. `client.ch`), calculé à partir de la Public Suffix List, est utilisé pour RDAP.

Chaque contrôle écrit un snapshot, y compris en cas d'échec (`Succeeded = false` avec le message d'erreur). Les champs `CertificateChanged` et `Changes` indiquent si le résultat diffère du dernier snapshot réussi ; ils alimentent les alertes de modification. Le dernier snapshot de chaque type donne l'état courant d'un domaine ; les plus anciens sont supprimés par la rétention.

---

## 5. Multi-clients

Chaque entité appartenant à un client porte directement un `MspAccountId` et implémente `ITenantOwned` (vérifié par un test sur le modèle EF Core).

La base de données garantit la cohérence entre comptes : les clés étrangères vers `Organization` et `AppUser` sont composites (`MspAccountId`, `Id`). Un domaine ou un rattachement ne peut donc pas référencer une organisation ou un utilisateur d'un autre MSP.

Les organisations sont gérées par l'administrateur MSP (`OrganizationService`, pages `/organizations`). Une organisation ne peut pas être supprimée tant qu'elle a des domaines ; ses rattachements sont supprimés avec elle.

Les utilisateurs sont aussi gérés par l'administrateur MSP (`UserManagementService`, pages `/users`). Il crée des opérateurs MSP ou des utilisateurs clients, choisit les organisations des utilisateurs clients, désactive ou réactive un compte, le déverrouille, réinitialise son mot de passe, ferme ses sessions, change son rôle et le supprime. Seuls les utilisateurs clients ont des rattachements. Un administrateur ne peut pas agir sur son propre compte, ni modifier ou supprimer un autre administrateur.

Les domaines surveillés sont gérés par les opérateurs et administrateurs MSP (`DomainService`, pages `/domains`). Le nom d'hôte est normalisé et validé par `HostnameValidator` (`Core`) ; le domaine enregistré est calculé par `PublicSuffixList` (`Infrastructure`), à partir de la Public Suffix List embarquée. L'organisation d'un domaine ne change pas après sa création. Les utilisateurs clients voient en lecture seule les domaines de leurs organisations, grâce aux filtres de requête ci-dessous.

1. **Contexte locataire.** `ITenantContext` (scoped) expose le `MspAccountId` et l'identifiant de l'utilisateur courant, à partir de ses claims. Il indique aussi si l'accès est restreint aux organisations de ses `OrganizationMembership` : c'est le cas de tout utilisateur sans rôle `MspAdmin` ni `MspOperator`. Le Web le renseigne pour chaque requête HTTP (middleware placé après l'authentification) et pour chaque circuit interactif (`TenantCircuitHandler`, mis à jour à chaque changement d'état d'authentification). Sans utilisateur, ou si les claims sont absents ou invalides, il n'y a pas de locataire.
2. **Filtres de requête globaux.** `CertSightDbContext` applique un filtre `MspAccountId == tenant.MspAccountId` sur toutes les entités `ITenantOwned`. Pour un accès restreint, une sous-requête sur `OrganizationMembership` limite en plus les organisations et leurs domaines à ceux des rattachements de l'utilisateur. Le retrait d'un rattachement prend donc effet dès la requête suivante. Les organisations accessibles d'un utilisateur sont exactement celles que renvoie `Organizations`. Sans locataire, les filtres ne renvoient rien. Deux exceptions :
   - `AppUser` n'est pas filtré, car Identity recherche les utilisateurs tous comptes confondus pour la connexion et l'unicité de l'e-mail, avant qu'un locataire existe. Toute liste d'utilisateurs filtre explicitement sur `ITenantContext.MspAccountId`.
   - `MspAccount`, racine du locataire, n'est lu que par l'identifiant `ITenantContext.MspAccountId`.
3. **Autorisation.** Les pages et services utilisent des politiques nommées (`RequireMspAdmin`, `RequireMspOperator`, `RequireOrganizationAccess`, `RequireServerAdmin`). Aucune décision d'accès ne repose uniquement sur l'interface.
4. **Worker.** Le Worker traite tous les comptes. Pour chaque domaine, il ouvre une portée de requête dans le locataire du domaine (`MspAccountId`) : les contrôles, snapshots et alertes sont donc écrits avec les mêmes filtres que ceux de l'interface. Le Worker est le seul à utiliser `IgnoreQueryFilters()`, uniquement pour lister les paramètres, les domaines et leurs derniers résultats lors de la planification (un test d'architecture l'interdit dans `Core`, `Infrastructure` et `Web`) ; les compteurs globaux de la console serveur utilisent du SQL en lecture seule.
5. **Console serveur.** La politique `RequireServerAdmin` exige le rôle `MspAdmin` **et** l'appartenance au plus ancien compte MSP (propriétaire de l'installation). Le Worker étant partagé par tous les comptes, un administrateur d'un autre compte n'a pas accès à la console.

---

## 6. Moteur de supervision

Le Worker (`MonitoringWorker`) exécute deux boucles indépendantes :

- **Battement** : toutes les `HeartbeatInterval` (10 s), il écrit `WorkerHeartbeat.LastSeenAt`, lit les ordres de `WorkerControl` et les applique. Un cycle de contrôle long ne retarde donc jamais le signe de vie.
- **Cycle** : toutes les `PollInterval` (15 s), il cherche les domaines à contrôler.

```mermaid
sequenceDiagram
    participant W as Worker (boucle de cycle)
    participant DB as PostgreSQL
    participant C as Contrôle (SSL/DNS/RDAP)
    participant A as Alertes
    W->>DB: Lire les paramètres de chaque compte et les domaines actifs
    W->>W: CheckPlanner : quels contrôles sont échus ?
    loop Pour chaque domaine échu (au plus MaxParallelChecks en parallèle)
        W->>C: Exécuter les contrôles échus, avec délai maximum
        C-->>W: Résultat ou erreur
        W->>DB: Enregistrer un snapshot par contrôle (succès ou échec)
        W->>A: Recalculer les alertes du domaine
        A->>DB: Créer, escalader ou résoudre
    end
    W->>DB: Enregistrer la durée et le résultat du cycle
```

**Planification.** `CheckPlanner` (`Core`) décide, pour chaque domaine actif, quels contrôles sont échus à partir de la date du dernier snapshot de chaque type et de l'intervalle du compte. Un domaine jamais contrôlé est échu immédiatement. Une demande utilisateur (`CheckRequestedAt`) force tous les contrôles activés. Le contrôle RDAP n'est jamais exécuté plus d'une fois par 24 h.

**Garanties.**

- **Isolation des erreurs :** chaque contrôle est protégé séparément ; une exception ou un délai dépassé est enregistré comme un résultat en échec et n'interrompt ni le cycle ni le processus. Seul l'arrêt demandé du service interrompt le Worker.
- **Délais :** chaque contrôle a un délai maximum (`CheckTimeout`) et chaque domaine un délai global proportionnel.
- **Parallélisme borné :** au plus `MaxParallelChecks` domaines à la fois ; les trois contrôles d'un domaine et les cinq types DNS s'exécutent en parallèle.
- **Cache RDAP :** une réponse RDAP réussie est conservée 10 minutes par domaine enregistré (les sous-domaines d'un même domaine ne l'interrogent qu'une fois). Un échec n'est jamais mis en cache.
- **Démarrage résilient :** si la base est indisponible au démarrage, le Worker réessaie toutes les 5 s au lieu de s'arrêter.
- **Ordres d'administration :** chaque ordre est un horodatage ; le Worker agit quand la valeur diffère de la dernière qu'il a traitée (initialisée au démarrage). Cela ne dépend pas de l'horloge des machines et un ordre n'est pas rejoué après un redémarrage.
- **Redémarrage :** l'ordre arrête le processus ; c'est le gestionnaire de services (systemd, service Windows) qui le relance.
- **Une seule instance :** la planification ne verrouille pas les domaines ; ne pas lancer plusieurs Workers sur la même base.

**Rétention.** Une fois par heure (ou sur ordre), `RetentionService` supprime les snapshots et alertes résolues plus anciens que `RetentionPeriod`, en gardant toujours le dernier snapshot de chaque type et domaine.

---

## 7. Alertes et notifications

- **Déduplication :** une seule alerte non résolue par (`MonitoredDomainId`, `Type`), garantie par un index unique partiel sur les alertes dont l'état n'est pas `Resolved`.
- **Cycle de vie :** `Open` → `Acknowledged` → `Resolved`. Une alerte est résolue automatiquement lorsque la condition disparaît, et rouverte si sa gravité augmente après une prise en charge.
- **Évaluation :** `AlertEvaluator` (`Core`) transforme les derniers résultats d'un domaine en conditions d'alerte ; `AlertService` (`Infrastructure`) les compare aux alertes existantes après chaque contrôle.
- **Gravités :** expiration d'un certificat ou d'un nom de domaine à 30 jours (`Info`), 14 jours (`Warning`), 7 jours ou expiré (`Critical`) ; certificat invalide (`Critical`) ; certificat ou DNS modifié (`Info`) ; trois échecs SSL ou DNS consécutifs (`Warning`). Le détail figure dans [surveillance.md](surveillance.md#4-alertes).
- **Notifications e-mail :** non livrées. Elles utiliseront une table d'envoi (outbox) alimentée à l'ouverture et à l'escalade d'une alerte, vidée par le Worker via SMTP (Sprint 05, tâches S05-06 à S05-08 de la [roadmap](ROADMAP.md)).

---

## 8. Configuration

Configuration standard ASP.NET Core : `appsettings.json`, puis `appsettings.{Environment}.json`, puis variables d'environnement (`Section__Cle`).

| Clé | Projet | Défaut | Rôle |
|---|---|---|---|
| `ConnectionStrings:CertSight` | Web, Worker | — | Chaîne de connexion PostgreSQL (obligatoire) |
| `Registration:Enabled` | Web | `true` | Autorise la création de nouveaux comptes MSP |
| `Monitoring:PollInterval` | Worker | `00:00:15` | Fréquence de recherche des domaines à contrôler |
| `Monitoring:HeartbeatInterval` | Worker | `00:00:10` | Signe de vie et lecture des ordres de la console |
| `Monitoring:CheckTimeout` | Web, Worker | `00:00:15` | Délai maximum d'un contrôle |
| `Monitoring:MaxParallelChecks` | Web, Worker | `8` | Nombre de domaines contrôlés simultanément |
| `Monitoring:RdapBootstrapUrl` | Web, Worker | `https://data.iana.org/rdap/dns.json` | Liste IANA des serveurs RDAP |
| `Monitoring:RdapBaseUrl` | Web, Worker | `https://rdap.org/domain/` | Serveur RDAP de repli |
| `Monitoring:RetentionPeriod` | Worker | `90.00:00:00` | Durée de conservation de l'historique (`00:00:00` = illimitée) |
| `Monitoring:AllowPrivateAddresses` | Web, Worker | `false` | Autorise les contrôles vers des adresses privées (voir [security.md](security.md)) |

L'intervalle entre deux contrôles d'un domaine et l'activation de chaque type de contrôle ne sont pas dans la configuration : ils se règlent par compte MSP dans l'interface (**Paramètres**), voir [surveillance.md](surveillance.md#3-piloter-la-surveillance).

---

## 9. Décisions techniques

| Sujet | Décision | Justification |
|---|---|---|
| Framework | .NET 10 (LTS) | Support long terme, cohérent avec un produit commercial |
| Interface | Blazor Web App, rendu Interactive Server | README §5.1 ; un seul langage, pas d'API publique à exposer pour le MVP |
| Format de solution | `.slnx` | Format par défaut du SDK .NET 10 |
| Versions des paquets | Gestion centralisée (`Directory.Packages.props`) | Alignement des versions entre projets (README §5.1) |
| Base de données | PostgreSQL 18, EF Core + Npgsql | README §5.1 |
| Migrations en production | Bundle de migration EF Core livré avec la release | Exécution explicite et contrôlée, sans SDK sur le serveur |
| DNS | DnsClient.NET | `System.Net.Dns` ne fournit pas MX, NS ni CNAME |
| RDAP | `HttpClient` + fichier d'amorçage IANA | Protocole standard, aucune dépendance supplémentaire |
| Domaine enregistré | Public Suffix List | Seule méthode fiable pour distinguer `www.client.co.uk` de `client.co.uk` |
| SMTP (à venir) | MailKit | `System.Net.Mail.SmtpClient` est déconseillé par Microsoft |
| Secrets (à venir, avec le SMTP) | ASP.NET Core Data Protection | Chiffrement intégré, adapté à Windows et Linux |
| Heure courante | `TimeProvider` | Règles métier testables de manière déterministe |
| Tests | xUnit v3 sur Microsoft.Testing.Platform ; PostgreSQL réel pour l'intégration | README §5.1 ; modèle par défaut de xUnit v3 ; les filtres globaux et le verrouillage doivent être testés sur le vrai moteur |
| Hébergement | Web et Worker avec `UseWindowsService` / `UseSystemd` | README §5.4 ; services natifs Windows et Linux, Docker non obligatoire |
| Communication Web ↔ Worker | Uniquement par la base (`WorkerHeartbeats`, `WorkerControls`) | Pas de port ni de canal supplémentaire à sécuriser ; fonctionne sur une ou plusieurs machines |
| Redémarrage du Worker | Arrêt du processus sur ordre, relance par le gestionnaire de services | Évite de donner au Web le droit de piloter les services du système |
