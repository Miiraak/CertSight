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
    U["Utilisateurs<br/>(navigateur)"] -->|HTTPS| WEB["CertSight.Web<br/>Blazor Interactive Server"]
    WEB --> DB[("PostgreSQL")]
    WRK["CertSight.Worker<br/>BackgroundService"] --> DB
    WRK -->|TLS| T1["Serveurs des domaines"]
    WRK -->|DNS| T2["Résolveurs DNS"]
    WRK -->|HTTPS| T3["Serveurs RDAP"]
    WRK -->|SMTP| T4["Serveur de messagerie"]
```

- **CertSight.Web** et **CertSight.Worker** sont deux processus indépendants qui partagent la même base PostgreSQL.
- Le Worker est le seul composant qui effectue des contrôles planifiés et envoie des e-mails.
- L'interface web peut déclencher un contrôle immédiat (« Vérifier maintenant ») en réutilisant les services de contrôle d'`Infrastructure`.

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
  CertSight.Infrastructure/      # EF Core, Npgsql, contrôles SSL/DNS/RDAP, SMTP
  CertSight.Web/                 # Blazor, Identity, pages, autorisation
  CertSight.Worker/              # Planification et exécution des contrôles
tests/
  Directory.Build.props          # Paramètres communs des tests (xUnit v3, Microsoft.Testing.Platform)
  CertSight.Core.Tests/          # Tests unitaires des règles métier
  CertSight.Infrastructure.Tests/# Tests d'intégration (PostgreSQL, serveur TLS local…)
  CertSight.Web.Tests/           # Tests d'autorisation et d'isolation
  CertSight.Architecture.Tests/  # Vérification des dépendances entre projets
deploy/
  linux/                         # Unités systemd
  windows/                       # Script d'installation des services
docs/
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
    AppUser ||--o{ OrganizationMembership : ""
    Organization ||--o{ OrganizationMembership : ""
    Organization ||--o{ MonitoredDomain : contient
    MonitoredDomain ||--o{ DomainMonitor : "configure"
    DomainMonitor ||--o{ MonitoringRun : "exécute"
    MonitoringRun ||--o| SslCertificateSnapshot : produit
    MonitoringRun ||--o| DnsRecordSnapshot : produit
    MonitoringRun ||--o| DomainRegistrationSnapshot : produit
    MonitoredDomain ||--o{ Alert : déclenche
```

| Entité | Champs principaux |
|---|---|
| `MspAccount` | `Id`, `Name`, `CreatedAt`, paramètres SMTP (mot de passe chiffré) |
| `Organization` | `Id`, `MspAccountId`, `Name`, destinataires des notifications |
| `AppUser` | Utilisateur ASP.NET Core Identity + `MspAccountId`, `DisabledAt`, `MustChangePassword` ; rôle `MspAdmin`, `MspOperator` ou `ClientUser`. Défini dans `Infrastructure` (dépend d'Identity) |
| `OrganizationMembership` | `MspAccountId`, `AppUserId`, `OrganizationId` (accès des utilisateurs clients) |
| `MonitoredDomain` | `Id`, `MspAccountId`, `OrganizationId`, `Hostname`, `Port`, `RegistrableDomain`, `IsEnabled` |
| `DomainMonitor` | `Id`, `MonitoredDomainId`, `Type` (`Ssl`, `Dns`, `Rdap`), `Interval`, `NextRunAt`, `LockedUntil`, `ConsecutiveFailures` |
| `MonitoringRun` | `Id`, `DomainMonitorId`, `StartedAt`, `CompletedAt`, `Status` (`Succeeded`, `Failed`, `TimedOut`), `Error` |
| `SslCertificateSnapshot` | `Subject`, `Issuer`, `NotBefore`, `NotAfter`, `Sha256Thumbprint`, `SubjectAlternativeNames`, `IsChainValid`, `IsHostnameValid`, `ChainErrors` |
| `DnsRecordSnapshot` | `Records` (jsonb, normalisé et trié), `ContentHash` |
| `DomainRegistrationSnapshot` | `Registrar`, `CreatedAt`, `ExpiresAt` (nullable), `Statuses`, `RdapServer` |
| `Alert` | `Id`, `MspAccountId`, `MonitoredDomainId`, `Type`, `Severity`, `Status`, `FirstSeenAt`, `LastSeenAt`, `ResolvedAt`, `Details` |

Distinction nom d'hôte / domaine enregistré (README §6) : `Hostname` (ex. `www.client.ch`) est utilisé pour SSL et DNS ; `RegistrableDomain` (ex. `client.ch`), calculé à partir de la Public Suffix List, est utilisé pour RDAP.

Un snapshot n'est créé que lorsque le résultat diffère du précédent (empreinte ou `ContentHash`) ; sinon seul le `MonitoringRun` est enregistré. Cela limite la volumétrie et rend l'historique lisible.

---

## 5. Multi-clients

Chaque entité appartenant à un client porte directement un `MspAccountId` et implémente `ITenantOwned` (vérifié par un test sur le modèle EF Core).

La base de données garantit la cohérence entre comptes : les clés étrangères vers `Organization` et `AppUser` sont composites (`MspAccountId`, `Id`). Un domaine ou un rattachement ne peut donc pas référencer une organisation ou un utilisateur d'un autre MSP.

Les organisations sont gérées par l'administrateur MSP (`OrganizationService`, pages `/organizations`). Une organisation ne peut pas être supprimée tant qu'elle a des domaines ; ses rattachements sont supprimés avec elle.

Les utilisateurs sont aussi gérés par l'administrateur MSP (`UserManagementService`, pages `/users`). Il crée des opérateurs MSP ou des utilisateurs clients, choisit les organisations des utilisateurs clients et peut désactiver un compte. Seuls les utilisateurs clients ont des rattachements.

Les domaines surveillés sont gérés par les opérateurs et administrateurs MSP (`DomainService`, pages `/domains`). Le nom d'hôte est normalisé et validé par `HostnameValidator` (`Core`) ; le domaine enregistré est calculé par `PublicSuffixList` (`Infrastructure`), à partir de la Public Suffix List embarquée. L'organisation d'un domaine ne change pas après sa création. Les utilisateurs clients voient en lecture seule les domaines de leurs organisations, grâce aux filtres de requête ci-dessous.

1. **Contexte locataire.** `ITenantContext` (scoped) expose le `MspAccountId` et l'identifiant de l'utilisateur courant, à partir de ses claims. Il indique aussi si l'accès est restreint aux organisations de ses `OrganizationMembership` : c'est le cas de tout utilisateur sans rôle `MspAdmin` ni `MspOperator`. Le Web le renseigne pour chaque requête HTTP (middleware placé après l'authentification) et pour chaque circuit interactif (`TenantCircuitHandler`, mis à jour à chaque changement d'état d'authentification). Sans utilisateur, ou si les claims sont absents ou invalides, il n'y a pas de locataire.
2. **Filtres de requête globaux.** `CertSightDbContext` applique un filtre `MspAccountId == tenant.MspAccountId` sur toutes les entités `ITenantOwned`. Pour un accès restreint, une sous-requête sur `OrganizationMembership` limite en plus les organisations et leurs domaines à ceux des rattachements de l'utilisateur. Le retrait d'un rattachement prend donc effet dès la requête suivante. Les organisations accessibles d'un utilisateur sont exactement celles que renvoie `Organizations`. Sans locataire, les filtres ne renvoient rien. Deux exceptions :
   - `AppUser` n'est pas filtré, car Identity recherche les utilisateurs tous comptes confondus pour la connexion et l'unicité de l'e-mail, avant qu'un locataire existe. Toute liste d'utilisateurs filtre explicitement sur `ITenantContext.MspAccountId`.
   - `MspAccount`, racine du locataire, n'est lu que par l'identifiant `ITenantContext.MspAccountId`.
3. **Autorisation.** Les pages et services utilisent des politiques nommées (`RequireMspAdmin`, `RequireMspOperator`, `RequireOrganizationAccess`). Aucune décision d'accès ne repose uniquement sur l'interface.
4. **Worker.** Le Worker traite tous les comptes ; il est le seul à utiliser `IgnoreQueryFilters()`, exclusivement dans le code de planification.

---

## 6. Moteur de supervision

```mermaid
sequenceDiagram
    participant W as Worker (boucle)
    participant DB as PostgreSQL
    participant C as Contrôle (SSL/DNS/RDAP)
    participant A as Moteur d'alertes
    W->>DB: Réserver les moniteurs dus (FOR UPDATE SKIP LOCKED, LockedUntil = now + bail)
    loop Pour chaque moniteur (parallélisme borné)
        W->>C: Exécuter avec délai maximum
        C-->>W: Résultat ou erreur
        W->>DB: Enregistrer MonitoringRun (+ snapshot si changement)
        W->>A: Évaluer le résultat
        A->>DB: Créer / escalader / résoudre l'alerte, ajouter à l'outbox
        W->>DB: NextRunAt = now + Interval, LockedUntil = null
    end
```

Garanties :

- **Pas d'exécution concurrente :** la réservation `FOR UPDATE SKIP LOCKED` et le bail `LockedUntil` permettent de lancer plusieurs Workers sans double exécution ; un bail expiré (Worker arrêté brutalement) rend le moniteur à nouveau disponible.
- **Isolation des erreurs :** chaque moniteur est exécuté dans son propre `try/catch` et sa propre portée de DI ; une exception est enregistrée dans le `MonitoringRun` et n'interrompt pas la boucle.
- **Délais :** chaque contrôle a un délai maximum (`Monitoring:CheckTimeout`).
- **Échecs :** après un échec, `ConsecutiveFailures` est incrémenté et la prochaine exécution est avancée selon un délai de nouvelle tentative ; un succès remet le compteur à zéro.

---

## 7. Alertes et notifications

- **Clé de déduplication :** (`MonitoredDomainId`, `Type`). Un index unique partiel `WHERE Status <> 'Resolved'` garantit qu'il n'existe qu'une alerte non résolue par clé.
- **Cycle de vie :** `Open` → `Acknowledged` → `Resolved`. Une alerte est résolue automatiquement lorsque la condition disparaît.
- **Gravité SSL** (README §7.3) : `Warning` à 30 jours, `High` à 14 jours, `Critical` à 7 jours et après expiration.
- **Notifications :** un message est ajouté à la table `NotificationOutbox` à l'ouverture d'une alerte et à chaque escalade de gravité, jamais à chaque contrôle. Le Worker envoie les messages en attente via SMTP et marque leur état.

---

## 8. Configuration

Configuration standard ASP.NET Core : `appsettings.json`, puis `appsettings.{Environment}.json`, puis variables d'environnement (`Section__Cle`).

| Clé | Projet | Défaut | Rôle |
|---|---|---|---|
| `ConnectionStrings:CertSight` | Web, Worker | — | Chaîne de connexion PostgreSQL |
| `Registration:Enabled` | Web | `true` | Autorise la création de nouveaux comptes MSP |
| `DataProtection:KeysPath` | Web, Worker | — | Dossier partagé des clés de chiffrement (secrets SMTP) |
| `Monitoring:PollInterval` | Worker | `00:00:30` | Fréquence de recherche des contrôles dus |
| `Monitoring:MaxConcurrency` | Worker | `8` | Nombre maximum de contrôles simultanés |
| `Monitoring:CheckTimeout` | Web, Worker | `00:00:15` | Délai maximum d'un contrôle |
| `Monitoring:DefaultIntervals:Ssl` | Web | `06:00:00` | Fréquence par défaut SSL/TLS |
| `Monitoring:DefaultIntervals:Dns` | Web | `06:00:00` | Fréquence par défaut DNS |
| `Monitoring:DefaultIntervals:Rdap` | Web | `1.00:00:00` | Fréquence par défaut RDAP |
| `Monitoring:RetentionDays` | Worker | `365` | Durée de conservation de l'historique |
| `NetworkSecurity:AllowPrivateNetworks` | Web, Worker | `false` | Autorise les contrôles vers des adresses privées (voir [security.md](security.md)) |
| `NetworkSecurity:AllowedPorts` | Web, Worker | `[443]` | Ports autorisés pour les contrôles SSL/TLS |

`DataProtection:KeysPath` doit pointer vers le **même dossier** pour Web et Worker : le Web chiffre le mot de passe SMTP, le Worker le déchiffre.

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
| SMTP | MailKit | `System.Net.Mail.SmtpClient` est déconseillé par Microsoft |
| Secrets | ASP.NET Core Data Protection | Chiffrement intégré, adapté à Windows et Linux |
| Heure courante | `TimeProvider` | Règles métier testables de manière déterministe |
| Tests | xUnit v3 sur Microsoft.Testing.Platform ; PostgreSQL réel pour l'intégration | README §5.1 ; modèle par défaut de xUnit v3 ; les filtres globaux et le verrouillage doivent être testés sur le vrai moteur |
| Hébergement | Web et Worker avec `UseWindowsService` / `UseSystemd` | README §5.4 ; services natifs Windows et Linux, Docker non obligatoire |
