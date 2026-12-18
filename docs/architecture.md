# Architecture technique — CertSight

Ce document précise l'architecture décrite dans le [document de conception](conception.md) (§5 à §7) et fixe les conventions que le code doit respecter.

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
    U["Utilisateurs<br/>(navigateur)"] -->|HTTPS| RP["Reverse proxy<br/>certificat TLS"]
    RP -->|HTTP| WEB["CertSight.Web<br/>Blazor (rendu serveur)"]
    WEB --> DB[("PostgreSQL")]
    WRK["CertSight.Worker<br/>BackgroundService"] --> DB
    ADM["Administrateur<br/>Web"] --> WEB
    WEB -->|TLS, HTTP, DNS, RDAP, SMTP| EXT["Services externes"]
    WRK -->|TLS, HTTP| T1["Serveurs et sites des domaines"]
    WRK -->|DNS| T2["Résolveurs DNS"]
    WRK -->|HTTPS, WHOIS 43| T3["Serveurs RDAP et WHOIS"]
    WRK -->|SMTP avec TLS| T4["Serveur de messagerie"]
```

Déploiement Docker Compose, seul mode pris en charge :

```mermaid
flowchart LR
    NPM["Nginx Proxy Manager<br/>(HTTPS)"] -->|"réseau externe proxy<br/>HTTP 8080"| WEB["web"]
    MIG["migrate<br/>(éphémère)"] --> DB[("db<br/>PostgreSQL 18")]
    WEB --> DB
    WRK["worker"] --> DB
    WEB -->|web-egress| NET(("Internet"))
    WRK -->|worker-egress| NET
    MIG -->|migration-egress| NET
    KEYS[("volume<br/>certsight-keys")] --- WEB
    KEYS --- WRK
```

`db` n'est joint que par le réseau interne `backend`, sans port publié. Les volumes `certsight-db` et `certsight-keys` persistent la base et les clés Data Protection. En mode certificat monté (`compose.tls.yaml`), `web` publie lui-même le HTTPS au lieu de passer par le proxy.

- **CertSight.Web** et **CertSight.Worker** sont deux processus indépendants qui partagent la même base PostgreSQL.
- Le Worker effectue les contrôles planifiés et envoie les e-mails SMTP mis en file en base.
- L'interface web peut déclencher un contrôle immédiat (« Vérifier ») en réutilisant les services de contrôle d'`Infrastructure`.
- Le Web et le Worker ne communiquent **jamais directement** : tout passe par la base. Le Worker écrit son état dans `WorkerHeartbeats` et lit les ordres d'administration dans `WorkerControls`, déposés par le Web et lus toutes les 10 secondes.
- L'administrateur du compte propriétaire retrouve dans le Web le diagnostic, le paramétrage global et les actions prises en charge sur le Worker. Compose supervise le processus et le relance selon sa politique de redémarrage ; aucune API de contrôle du système n'est exposée.
- La pile Compose contient PostgreSQL, le Web, le Worker et un service de migration. PostgreSQL est isolé sur le réseau interne ; le Web et le Worker ont chacun leur réseau de sortie, sans communication directe entre eux. Le service de migration, éphémère et sans port publié, utilise un réseau de sortie séparé.
- Les écritures d'ordres sont sérialisées par verrou transactionnel PostgreSQL,
  y compris la création du premier enregistrement, pour préserver les ordres
  d'administrateurs agissant simultanément.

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
  CertSight.Web/                 # Blazor, administration métier et administration du serveur
  CertSight.Worker/              # Cycle de contrôle, signe de vie, ordres d'administration
tests/
  Directory.Build.props          # Paramètres communs des tests (xUnit v3, Microsoft.Testing.Platform)
  CertSight.Core.Tests/          # Tests unitaires des règles métier
  CertSight.Infrastructure.Tests/# Tests d'intégration (PostgreSQL, serveur TLS local…)
  CertSight.Web.Tests/           # Tests d'autorisation et d'isolation
  CertSight.Architecture.Tests/  # Vérification des dépendances entre projets
docs/                            # Documentation (français)
Dockerfile                       # Images Web, Worker et bundle de migration
compose.yaml                     # Pile de production Linux
compose.secrets.yaml             # Mot de passe PostgreSQL dans un fichier secret
compose.tls.yaml                 # HTTPS direct avec un certificat PEM monté
compose.dev.yaml                 # PostgreSQL de développement
compose.ci.yaml                  # Images construites localement (CI et recette)
.env.example                     # Modèle de configuration de la pile
scripts/upgrade-from-beta.sql    # Reprise des bases des bêtas vers la migration unique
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
    MonitoredDomain ||--o{ DomainMonitor : "configuration des contrôles"
    MonitoredDomain ||--o{ SslCertificateSnapshot : "résultats SSL"
    MonitoredDomain ||--o{ DnsRecordSnapshot : "résultats DNS"
    MonitoredDomain ||--o{ DomainRegistrationSnapshot : "résultats RDAP"
    MonitoredDomain ||--o{ HttpCheckSnapshot : "résultats du site web"
    MonitoredDomain ||--o{ Alert : déclenche
```

| Entité | Champs principaux |
|---|---|
| `MspAccount` | `Id`, `Name`, `CreatedAt`. Racine du locataire ; le plus ancien compte est le propriétaire de l'installation |
| `Organization` | `Id`, `MspAccountId`, nom, raison sociale, identifiant légal, contact, site web, adresse, notes et `NotificationRecipients` |
| `AppUser` | Utilisateur ASP.NET Core Identity + `MspAccountId`, `DisabledAt`, `MustChangePassword`, `LastSignInAt` ; rôle `MspAdmin`, `MspOperator` ou `ClientUser`. Défini dans `Infrastructure` (dépend d'Identity) |
| `OrganizationMembership` | `MspAccountId`, `AppUserId`, `OrganizationId` (accès des utilisateurs clients) |
| `MonitoredDomain` | `Id`, `MspAccountId`, `OrganizationId`, `Hostname`, `Port`, `RegistrableDomain`, `IsEnabled`, `CheckRequestedAt` (vérification demandée par un utilisateur, traitée par le Worker), `FailureThreshold` (nombre d'échecs propre au domaine, facultatif) |
| `DomainMonitor` | `Id`, `MspAccountId`, `MonitoredDomainId`, `Kind`, `IntervalMinutes`, `IsEnabled`, `NextRunAt`, `LeaseId`, `LeaseExpiresAt` : au plus un moniteur par domaine et type de contrôle. Les champs du bail sont tous deux renseignés ou tous deux absents |
| `MonitoringSettings` | `MspAccountId`, `CheckIntervalMinutes` (15 à 10 080), activation SSL, DNS, RDAP et site web (désactivé par défaut), analyses optionnelles, seuils d'alerte (`ExpirationNoticeDays`, `ExpirationWarningDays`, `ExpirationCriticalDays`, `FailureThreshold` ; 30, 14, 7 et 3 par défaut), notifications et rétention facultatives : un enregistrement par compte |
| `SmtpSettings` | `MspAccountId`, serveur, port, chiffrement, expéditeur, nom d'expéditeur facultatif et identifiant ; le mot de passe est chiffré avec Data Protection et jamais affiché |
| `NotificationMessage` | `MspAccountId`, organisation facultative, destinataire, contenu, état d'envoi, nombre de tentatives, cause du dernier échec, prochaine tentative, abandon et bail ; une ligne par destinataire |
| `SslCertificateSnapshot` | `CheckedAt`, `Succeeded`, `Error`, `Subject`, `Issuer`, `NotBefore`, `NotAfter`, `Thumbprint` (SHA-256), `SubjectAlternativeNames`, `ChainValid`, `ChainStatus`, `HostnameMatches`, `CertificateChanged` |
| `DnsRecordSnapshot` | `CheckedAt`, `Succeeded`, `Error`, `Records` (types `A`, `AAAA`, `CNAME`, `MX`, `NS`, triés), `Fingerprint`, `Changes` (différences avec le dernier snapshot réussi) |
| `DomainRegistrationSnapshot` | `CheckedAt`, `Succeeded`, `Error`, `Registrar`, `CreatedAt`, `ExpiresAt` (nullable), `Statuses` |
| `HttpCheckSnapshot` | `CheckedAt`, `Succeeded` (réponse inférieure à 400), `Error`, `StatusCode`, `ResponseTimeMs`, `FinalUrl`, `Redirects`, `HttpsRedirect`, cinq en-têtes de sécurité, `KeywordFound`, `RemovedHeaders` (en-têtes disparus depuis le dernier contrôle réussi) |
| `Alert` | `Id`, `MspAccountId`, `MonitoredDomainId`, `Type`, `Severity` (`Info`, `Warning`, `Critical`), `State` (`Open`, `Acknowledged`, `Resolved`), `Message`, `FirstSeenAt`, `LastSeenAt`, `AcknowledgedAt`, `ResolvedAt` |
| `WorkerHeartbeat` | Une ligne (`monitoring`), écrite par le Worker uniquement : `StartedAt`, `LastSeenAt`, intervalles, `IsBusy`, `Host`, `Version`, `LastCycleAt`, `LastCycleChecks`, `LastCycleDurationMs`, `LastError`, `LastPruneAt`, `LastPruneDeleted` |
| `WorkerControl` | Une ligne (`monitoring`), écrite par le Web : `PausedAt`, `RestartRequestedAt`, `CycleRequestedAt`, `PruneRequestedAt` |
| `ServerSettings` | Une ligne (`Id` = 1), réglages de l'installation : création publique après le premier MSP, écran d'inscription, accès aux adresses privées et date de modification |

`WorkerHeartbeat` et `WorkerControl` sont globales à l'installation (pas de `MspAccountId`) : le Web lit l'état ; seuls le Worker et l'application locale traitent les ordres.

Distinction nom d'hôte / domaine enregistré (conception §6) : `Hostname` (ex. `www.client.ch`) est utilisé pour SSL et DNS ; `RegistrableDomain` (ex. `client.ch`), calculé à partir de la Public Suffix List, est utilisé pour RDAP.

Chaque contrôle écrit un snapshot, y compris en cas d'échec (`Succeeded = false` avec le message d'erreur). Les champs `CertificateChanged` et `Changes` indiquent si le résultat diffère du dernier snapshot réussi ; ils alimentent les alertes de modification. Le dernier snapshot de chaque type donne l'état courant d'un domaine ; les plus anciens sont supprimés par la rétention.

Les moniteurs sont isolés par compte et par organisation, et supprimés avec leur domaine. Quatre moniteurs (SSL, DNS, RDAP, site web) sont créés à l'ajout d'un domaine ; la migration les crée aussi pour les domaines existants en reprenant leurs derniers résultats et les paramètres du compte. L'intervalle et l'activation sont configurés par les paramètres de surveillance du compte, avec un minimum de 24 h pour RDAP.

---

## 5. Multi-clients

Chaque entité appartenant à un client porte directement un `MspAccountId` et implémente `ITenantOwned` (vérifié par un test sur le modèle EF Core).

La base de données garantit la cohérence entre comptes : les clés étrangères vers `Organization` et `AppUser` sont composites (`MspAccountId`, `Id`). Un domaine ou un rattachement ne peut donc pas référencer une organisation ou un utilisateur d'un autre MSP.

Les organisations sont gérées par l'administrateur MSP (`OrganizationService`, pages `/organizations`). Il peut renseigner leur fiche et configurer jusqu'à 50 adresses de notification ; ces données sont isolées par les mêmes filtres locataires que l'organisation. La fiche est lisible par les utilisateurs ayant accès à l'organisation ; l'accueil, les domaines et les alertes peuvent être filtrés par organisation. Une organisation ne peut pas être supprimée tant qu'elle a des domaines ; ses rattachements sont supprimés avec elle.

Les utilisateurs sont aussi gérés par l'administrateur MSP (`UserManagementService`, pages `/users`). Il crée des opérateurs MSP ou des utilisateurs clients, choisit les organisations des utilisateurs clients, désactive ou réactive un compte, le déverrouille, réinitialise son mot de passe, ferme ses sessions, change son rôle et le supprime. Seuls les utilisateurs clients ont des rattachements. Un administrateur ne peut pas agir sur son propre compte, ni modifier ou supprimer un autre administrateur.

Les domaines surveillés sont gérés par les opérateurs et administrateurs MSP (`DomainService`, pages `/domains`). Le nom d'hôte est normalisé et validé par `HostnameValidator` (`Core`) ; le domaine enregistré est calculé par `PublicSuffixList` (`Infrastructure`), à partir de la Public Suffix List embarquée. L'organisation d'un domaine ne change pas après sa création. Les utilisateurs clients voient en lecture seule les domaines de leurs organisations, grâce aux filtres de requête ci-dessous.

1. **Contexte locataire.** `ITenantContext` (scoped) expose le `MspAccountId` et l'identifiant de l'utilisateur courant, à partir de ses claims. Il indique aussi si l'accès est restreint aux organisations de ses `OrganizationMembership` : c'est le cas de tout utilisateur sans rôle `MspAdmin` ni `MspOperator`. Le Web le renseigne pour chaque requête HTTP (middleware placé après l'authentification) et pour chaque circuit interactif (`TenantCircuitHandler`, mis à jour à chaque changement d'état d'authentification). Sans utilisateur, ou si les claims sont absents ou invalides, il n'y a pas de locataire.
2. **Filtres de requête globaux.** `CertSightDbContext` applique un filtre `MspAccountId == tenant.MspAccountId` sur toutes les entités `ITenantOwned`. Pour un accès restreint, une sous-requête sur `OrganizationMembership` limite en plus les organisations et leurs domaines à ceux des rattachements de l'utilisateur. Le retrait d'un rattachement prend donc effet dès la requête suivante. Les organisations accessibles d'un utilisateur sont exactement celles que renvoie `Organizations`. Sans locataire, les filtres ne renvoient rien. Deux exceptions :
   - `AppUser` n'est pas filtré, car Identity recherche les utilisateurs tous comptes confondus pour la connexion et l'unicité de l'e-mail, avant qu'un locataire existe. Toute liste d'utilisateurs filtre explicitement sur `ITenantContext.MspAccountId`.
   - `MspAccount`, racine du locataire, n'est lu que par l'identifiant `ITenantContext.MspAccountId`.
3. **Autorisation.** Les pages et services utilisent des politiques nommées (`RequireMspAdmin`, `RequireMspOperator`, `RequireOrganizationAccess`, `RequireServerAdmin`). Aucune décision d'accès ne repose uniquement sur l'interface.
4. **Worker.** Le Worker traite tous les comptes. Pour chaque domaine, il ouvre une portée de requête dans le locataire du domaine (`MspAccountId`) : les contrôles, snapshots et alertes sont donc écrits avec les mêmes filtres que ceux de l'interface. Le Worker est le seul à utiliser `IgnoreQueryFilters()`, uniquement pour sélectionner et verrouiller les moniteurs lors de la planification (un test d'architecture l'interdit dans `Core`, `Infrastructure` et `Web`) ; les compteurs globaux de l'administration serveur utilisent du SQL en lecture seule.
5. **Administration.** La politique `RequireServerAdmin` exige le rôle `MspAdmin` **et** l'appartenance au plus ancien compte MSP (propriétaire de l'installation). Elle protège l'état et le diagnostic du serveur, les actions Worker et la configuration globale. Les ordres Worker sont enregistrés en base et le Worker les traite ; le Web ne pilote pas de processus ou de service système.

---

## 6. Moteur de supervision

Le Worker (`MonitoringWorker`) exécute deux boucles indépendantes :

- **Battement** : toutes les `HeartbeatInterval` (10 s), il écrit `WorkerHeartbeat.LastSeenAt`, lit les ordres de `WorkerControl` et les applique. Un cycle de contrôle long ne retarde donc jamais le signe de vie.
- **Cycle** : toutes les `PollInterval` (15 s), il parcourt les domaines dus par lots d'au plus `MaxParallelChecks`. Un contrôle verrouillé ou en échec ne bloque pas la suite du parcours et reste éligible au cycle suivant.

La rétention parcourt les anciennes données par lots de 500 par locataire, sans supprimer le dernier résultat d'un domaine. Sur `SIGTERM`, le Worker annule le cycle et tente d'enregistrer un dernier signe de vie en libérant les baux en cours. Compose laisse jusqu'à 40 secondes au processus pour s'arrêter.

```mermaid
sequenceDiagram
    participant W as Worker (boucle de cycle)
    participant DB as PostgreSQL
    participant C as Contrôle (SSL/DNS/RDAP)
    participant A as Alertes
    W->>DB: Chercher les moniteurs actifs échus
    W->>DB: Réserver les contrôles du domaine (verrou et bail)
    loop Pour chaque domaine échu (au plus MaxParallelChecks en parallèle)
        W->>C: Exécuter les contrôles échus, avec délai maximum
        C-->>W: Résultat ou erreur
        W->>DB: Enregistrer un snapshot par contrôle et sa prochaine échéance
        W->>A: Recalculer les alertes du domaine
        A->>DB: Créer, escalader ou résoudre
    end
    W->>DB: Enregistrer la durée et le résultat du cycle
```

**Planification.** Le Worker sélectionne les `DomainMonitor` actifs dont `NextRunAt` est échu. Un domaine jamais contrôlé est échu immédiatement. Une demande utilisateur (`CheckRequestedAt`) force tous les contrôles activés. Après un contrôle, la prochaine échéance est calculée selon l'intervalle du moniteur ; une vérification manuelle et un changement d'intervalle mettent aussi à jour cette échéance. L'intervalle automatique RDAP est d'au moins 24 h.

Pour chaque domaine, le Worker prend un verrou consultatif PostgreSQL pendant l'exécution, puis réserve les moniteurs avec `FOR UPDATE SKIP LOCKED` et un bail daté. Un autre Worker ne démarre pas simultanément ce domaine, même si le bail expire pendant son exécution. Si un Worker disparaît, le verrou est libéré par PostgreSQL et le bail expiré autorise une reprise. La durée du bail est le délai global de contrôle plus cinq minutes. Les vérifications immédiates depuis le Web ne prennent pas ce verrou et peuvent encore coïncider avec un contrôle automatique.

**Garanties.**

- **Isolation des erreurs :** chaque contrôle est protégé séparément ; une exception ou un délai dépassé est enregistré comme un résultat en échec et n'interrompt ni le cycle ni le processus. Seul l'arrêt demandé du service interrompt le Worker.
- **Délais :** chaque contrôle a un délai maximum (`CheckTimeout`) et chaque domaine un délai global proportionnel.
- **Parallélisme borné :** au plus `MaxParallelChecks` domaines à la fois par processus Web ou Worker, toutes demandes confondues ; les contrôles d'un domaine et les types DNS s'exécutent en parallèle. Les envois SMTP ont une limite séparée par Worker.
- **Cache RDAP :** une réponse RDAP ou WHOIS réussie est conservée 10 minutes en mémoire par domaine enregistré. En base, un contrôle réutilise pendant une heure le dernier résultat réussi d'un autre domaine du même compte MSP ayant le même domaine enregistré : le Web et le Worker partagent ainsi la réponse sans interroger de nouveau le registre. Ce partage reste limité au locataire (`ITenantOwned`) ; un échec n'est jamais réutilisé.
- **Démarrage résilient :** si la base est indisponible au démarrage, le Worker réessaie toutes les 5 s au lieu de s'arrêter.
- **Ordres d'administration :** chaque ordre est un horodatage ; le Worker agit quand la valeur diffère de la dernière qu'il a traitée (initialisée au démarrage). Cela ne dépend pas de l'horloge des machines et un ordre n'est pas rejoué après un redémarrage.
- **Redémarrage :** l'ordre arrête le processus Worker ; la politique `restart: unless-stopped` de Compose relance le conteneur.
- **Plusieurs instances :** les contrôles planifiés sont coordonnés en base. Le signe de vie et les ordres restent partagés : la console affiche le dernier état écrit, pas un état détaillé par instance.

**Analyse SSL/TLS.** `SslCertificateChecker` enregistre le certificat, la chaîne construite (sujet, émetteur, échéance et signature de chaque certificat supérieur), le protocole et la suite négociés, l'algorithme et la taille de la clé, l'algorithme de signature, l'auto-signature et le nombre de SCT intégrés. Il n'utilise ni téléchargement AIA ni révocation en ligne (voir [security.md §3.3](security.md#33-ports-et-protocoles)). Le mode TLS du domaine (`MonitoredDomain.TlsMode`) choisit TLS direct ou SMTP STARTTLS. Deux analyses ajoutent des connexions et sont donc désactivées par défaut. Elles sont activées par compte (`MonitoringSettings.Analyses`) et peuvent être exclues par domaine (`MonitoredDomain.ExcludedAnalyses`) :

- **Toutes les adresses :** une poignée de main par adresse A/AAAA retenue, avec un résultat par adresse. Le certificat qui expire le premier sert aux alertes.
- **Protocoles obsolètes :** `LegacyTlsProbe` écrit un `ClientHello` TLS 1.0 puis TLS 1.1 et lit la version du `ServerHello`. Le résultat ne dépend pas d'OpenSSL dans l'image, qui refuse ces versions côté client.

Les règles (`SslAnalysis`, `Core`) détectent une configuration faible, un intermédiaire qui expire avant le certificat, des adresses incohérentes et un changement d'autorité émettrice. L'autorité est l'organisation (`O=`) de l'émetteur : un renouvellement par un autre intermédiaire de la même autorité n'est pas un changement.

**Analyse DNS.** `DnsChecker` lit chaque type séparément (A, AAAA, CNAME, MX, NS, TXT et CAA de l'hôte ; SOA et DS du domaine enregistré). Un type en échec est noté dans `FailedTypes` et ses enregistrements précédents sont conservés : une panne passagère n'apparaît pas comme une suppression. Le contrôle n'échoue que si aucun type de l'hôte n'est lisible. La série SOA est conservée à part pour ne pas produire de modification à chaque mise à jour de zone. Un domaine peut ignorer les changements d'adresses A et AAAA (CDN). Le contrôle lit aussi la sécurité de la messagerie (SPF et son nombre de requêtes, DMARC, sélecteurs DKIM du domaine, MTA-STS, TLS-RPT), la politique CAA applicable (nom le plus proche jusqu'au domaine enregistré) et l'état DNSSEC. DNSSEC est déduit du DS et du bit AD ; un refus `SERVFAIL` d'une zone signée indique une rupture. L'analyse optionnelle `DnsAuthoritative` compare la série SOA de chaque serveur faisant autorité et détecte une délégation défaillante. Les requêtes passent par `IDnsResolver`, ce qui permet de tester les règles (`DnsAnalysis`, `Core`) avec un faux résolveur.

**Analyse du nom de domaine.** `RdapChecker` lit aussi les serveurs de noms déclarés et le profil ICANN de la réponse. Les statuts EPP sont normalisés (`client hold` et `clientHold` sont équivalents) : `clientHold`, `serverHold`, `redemptionPeriod`, `pendingDelete` et `pendingRestore` sont critiques. L'absence de verrou de transfert n'est signalée que pour un registre au profil ICANN, car beaucoup de registres nationaux n'utilisent pas ce statut. Le changement de bureau d'enregistrement ou de serveurs de noms est calculé par rapport au dernier résultat réussi du domaine, seulement si les deux résultats proviennent du même protocole. L'analyse optionnelle `RegistrationWhois` interroge WHOIS (`WhoisClient`) pour une extension sans registre RDAP ; une date illisible ou ambiguë (`01/02/2027`) reste « Non disponible ». Les règles sont dans `DomainRegistrationAnalysis` (`Core`).

**Analyse du site web.** Le type `CheckKinds.Http` est désactivé par défaut (`MonitoringSettings.HttpEnabled`) ; il ne s'applique qu'aux domaines en TLS direct sur le port 443 ou 8443 (`MonitoredDomain.HttpApplies`). Un domaine peut l'exclure, choisir le chemin contrôlé et un contenu attendu. Quand le contrôle ne s'applique plus, ses anciens résultats ne sont plus évalués et ses alertes se ferment. `HttpChecker` suit les redirections lui-même pour valider chaque saut, mesure le temps jusqu'aux en-têtes de la réponse finale et lit HSTS, CSP, `X-Content-Type-Options`, `Referrer-Policy` et `X-Frame-Options`. `HttpAnalysis` (`Core`) liste les en-têtes absents ou faibles et compare le temps de réponse à la médiane des 10 contrôles réussis précédents : une dégradation est signalée au-delà de trois fois cette médiane et d'au moins une seconde. Un certificat refusé fait échouer le contrôle, comme dans un navigateur.

**Note globale.** `DomainGrader` (`Core`) calcule une note de A à F à partir du dernier résultat de chaque type : 100 points moins une déduction par problème, plafonnée par domaine d'analyse ; un certificat ou un nom expiré, un statut EPP critique ou un CNAME pendant donne F. Elle est calculée à l'affichage, sans être stockée : liste des domaines, détail et répartition du tableau de bord (`MonitoringQueryService`). Les badges de statut utilisent les paliers fixes de `ExpirationEvaluator` ; les seuils du compte ne concernent que les alertes. Les graphiques d'évolution du détail sont des SVG rendus côté serveur, sans JavaScript ni bibliothèque externe.

**Rétention.** Une fois par heure (ou sur ordre), `RetentionService` applique la durée propre au compte ou, à défaut, `RetentionPeriod` ; il supprime les snapshots, alertes résolues et notifications envoyées ou abandonnées plus anciens, en gardant toujours le dernier snapshot de chaque type et domaine. Les notifications en attente ne sont pas supprimées par la rétention. Les notifications d'alerte peuvent être suspendues par compte ; les messages en attente reprennent à la réactivation et les tests SMTP restent disponibles.

---

## 7. Alertes et notifications

- **Déduplication :** une seule alerte non résolue par (`MonitoredDomainId`, `Type`), garantie par un index unique partiel sur les alertes dont l'état n'est pas `Resolved`.
- **Cycle de vie :** `Open` → `Acknowledged` → `Resolved`. Une alerte est résolue automatiquement lorsque la condition disparaît, et rouverte si sa gravité augmente après une prise en charge.
- **Évaluation :** `AlertEvaluator` (`Core`) transforme les derniers résultats d'un domaine en conditions d'alerte selon les seuils du compte (`AlertThresholds`), le nombre d'échecs pouvant être remplacé par domaine ; `AlertService` (`Infrastructure`) les compare aux alertes existantes après chaque contrôle.
- **Gravités :** expiration d'un certificat ou d'un nom de domaine à 30 jours (`Info`), 14 jours (`Warning`), 7 jours ou expiré (`Critical`), seuils par défaut réglables par compte ; certificat invalide (`Critical`) ; certificat ou DNS modifié (`Info`) ; trois échecs SSL ou DNS consécutifs par défaut (`Warning`) ; configuration TLS faible, autorité émettrice changée, adresses présentant des certificats différents (`Warning`) ; intermédiaire qui expire avant le certificat (`Warning`, `Critical` à 7 jours) ; sécurité de la messagerie, politique CAA incompatible, délégation incohérente (`Warning`) ; CNAME pendant et DNSSEC rompu (`Critical`) ; statut EPP critique du nom de domaine (`Critical`), bureau d'enregistrement ou serveurs de noms changés (`Warning`), verrou de transfert absent (`Info`) ; site indisponible trois fois de suite (`Critical`), temps de réponse dégradé, en-tête de sécurité retiré, contenu attendu absent (`Warning`). Le détail figure dans [guide-utilisateur.md](guide-utilisateur.md#3-alertes).
- **Notifications e-mail :** l'ouverture et l'escalade d'une alerte enregistrent atomiquement un message par destinataire de l'organisation dans l'outbox ; les autres mises à jour n'en créent pas. Le Web y dépose aussi les messages de test. Le Worker réserve les messages dus avec un bail et un verrou PostgreSQL, puis les envoie via MailKit. Les échecs sont réessayés avec un délai croissant, plafonné à une heure ; un bail expiré permet de reprendre après une panne. La livraison est **au moins une fois** : si SMTP accepte le message mais que la finalisation en base échoue, un doublon est possible. Le même identifiant de message (`Message-ID`, domaine de l'expéditeur) est réutilisé lors des tentatives ; les messages portent l'en-tête `Auto-Submitted: auto-generated` (RFC 3834) pour éviter les réponses automatiques.
- **Échecs :** chaque échec enregistre une cause (`NotificationFailure` : connexion, TLS, authentification, destinataire refusé, délai…) sans la réponse du serveur. Un message est abandonné après 10 tentatives (environ quatre heures) ou immédiatement si le serveur refuse définitivement le destinataire ou le contenu (code 5xx). L'enregistrement des paramètres SMTP relance aussitôt les messages en échec non abandonnés ; l'administrateur peut aussi relancer les messages en échec ou abandonnés depuis la page SMTP. Sans paramètres SMTP, aucune notification d'alerte n'est mise en file et les messages déjà en attente patientent sans tentative.

---

## 8. Configuration

Configuration standard ASP.NET Core : `appsettings.json`, puis `appsettings.{Environment}.json`, puis variables d'environnement (`Section__Cle`). La liste complète des clés (chaîne de connexion, inscription, réglages `Monitoring`) est dans [deployment.md §8](deployment.md#8-référence-de-configuration), qui en est la référence unique.

La pile Compose n'expose aucun port Web par défaut et rejoint le réseau Docker externe de Nginx Proxy Manager ; le proxy termine le TLS. Un mode alternatif configure Kestrel en HTTPS à partir d'un certificat et d'une clé PEM fournis et montés en lecture seule par Compose. CertSight ne génère ni ne gère de certificats locaux. Les adresses de reverse proxy approuvées sont configurées par `ForwardedHeaders__KnownProxies__0` ou `ForwardedHeaders__KnownNetworks__0` ; seules les adresses de boucle locale sont approuvées par défaut. Voir [deployment.md §4](deployment.md#4-https-avec-nginx-proxy-manager).

Les clés Data Protection, nécessaires aux mots de passe SMTP chiffrés, résident dans un volume persistant partagé entre le Web et le Worker. Le volume et sa sauvegarde doivent être protégés comme des secrets.

Deux réglages ne sont pas dans la configuration : l'intervalle entre deux contrôles d'un domaine et l'activation de chaque type de contrôle se règlent par compte MSP dans l'interface (**Paramètres**, entité `MonitoringSettings`), voir le [guide utilisateur](guide-utilisateur.md#21-paramètres-du-compte).

---

## 9. Décisions techniques

| Sujet | Décision | Justification |
|---|---|---|
| Framework | .NET 10 (LTS) | Support long terme, cohérent avec un produit commercial |
| Interface | Blazor Web App, rendu Interactive Server | Conception §5.1 ; un seul langage, pas d'API publique à exposer pour le MVP |
| Format de solution | `.slnx` | Format par défaut du SDK .NET 10 |
| Versions des paquets | Gestion centralisée (`Directory.Packages.props`) | Alignement des versions entre projets (conception §5.1) |
| Base de données | PostgreSQL 18, EF Core + Npgsql | Conception §5.1 |
| Migrations en production | Bundle de migration EF Core exécuté par le service Compose `migrate` avant le Web et le Worker | Exécution explicite et contrôlée, sans SDK sur le serveur |
| Historique des migrations | Migration unique `InitialSchema` pour la v1 ; script `upgrade-from-beta.sql` pour les bases des bêtas | Historique des bêtas regroupé avant la première version stable ; la reprise vérifie l'empreinte du schéma avant de remplacer l'historique |
| Runtime Web et Worker | Image ASP.NET Core .NET 10 | `Infrastructure` utilise `Microsoft.AspNetCore.App`, requis également par le Worker |
| DNS | DnsClient.NET | `System.Net.Dns` ne fournit pas MX, NS ni CNAME |
| RDAP | `HttpClient` + fichier d'amorçage IANA | Protocole standard, aucune dépendance supplémentaire |
| WHOIS | Client TCP interne, désactivé par défaut | Repli pour les extensions sans RDAP ; format non normalisé, seuls les champs courants sont lus |
| Domaine enregistré | Public Suffix List | Seule méthode fiable pour distinguer `www.client.co.uk` de `client.co.uk` |
| SMTP | MailKit | `System.Net.Mail.SmtpClient` est déconseillé par Microsoft |
| Secrets SMTP | ASP.NET Core Data Protection | Chiffrement intégré ; clés partagées et persistées dans un volume Compose |
| Heure courante | `TimeProvider` | Règles métier testables de manière déterministe |
| Tests | xUnit v3 sur Microsoft.Testing.Platform ; PostgreSQL réel pour l'intégration | Conception §5.1 ; modèle par défaut de xUnit v3 ; les filtres globaux et le verrouillage doivent être testés sur le vrai moteur |
| Hébergement | Images Web, Worker et migration orchestrées par Docker Compose sur Linux | Configuration unique, volumes persistants, contrôles de santé et mise à jour reproductible |
| Communication Web ↔ Worker | Uniquement par la base (`WorkerHeartbeats`, `WorkerControls`) | Pas de port ni de canal supplémentaire à sécuriser ; fonctionne sur une ou plusieurs machines |
| Redémarrage du Worker | Arrêt du processus sur ordre, relance par Compose (`restart: unless-stopped`) | Évite de donner au Web le droit de piloter Docker ou l'hôte |
| Administration du serveur | Pages Web réservées à l'administrateur du compte propriétaire ; ordres écrits en base | Un seul outil d'administration, sans console locale ni API de contrôle de l'hôte |
| HTTPS | Délégué à Nginx Proxy Manager, ou certificat PEM fourni et monté en lecture seule | CertSight ne génère ni ne renouvelle de certificats ; le renouvellement reste à l'outil de l'exploitant |
| Note globale des domaines | Calculée à l'affichage dans `Core` (`DomainGrader`), non stockée | Toujours cohérente avec les derniers résultats et les règles en vigueur, sans migration de données |
