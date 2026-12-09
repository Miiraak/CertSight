# Sécurité — CertSight

Ce document détaille les exigences de sécurité du [document de conception](conception.md) (§8). Il sert de référence pendant le développement et de grille pour la revue de sécurité du Sprint 06.

Pour signaler une vulnérabilité, voir [SECURITY.md](../SECURITY.md).

---

## 1. Menaces principales

| Menace | Exemple | Section |
|---|---|---|
| Fuite de données entre clients | Un MSP consulte les domaines d'un autre MSP | [§2](#2-isolation-des-données) |
| SSRF | Un utilisateur ajoute `127.0.0.1` ou `metadata.internal` pour sonder le réseau interne du serveur | [§3](#3-sécurité-des-contrôles-réseau) |
| Vol de secrets | Lecture de la chaîne de connexion ou du mot de passe SMTP dans la base ou les logs | [§4](#4-protection-des-secrets) |
| Usurpation de compte | Attaque par force brute sur la page de connexion | [§5](#5-authentification-et-session) |
| Déni de service | Ajout de milliers de domaines lents à répondre | [§3](#3-sécurité-des-contrôles-réseau) |

---

## 2. Isolation des données

Règles obligatoires :

1. Toute entité appartenant à un client porte un `MspAccountId` et est couverte par un filtre de requête global EF Core (test sur le modèle). Seule exception : `AppUser`, que les services filtrent explicitement (voir [architecture.md §5](architecture.md#5-multi-clients)). Sans locataire, les filtres ne renvoient rien.
2. Un utilisateur `ClientUser` n'accède qu'aux organisations de ses `OrganizationMembership`.
3. L'autorisation est vérifiée côté serveur dans chaque page et service, jamais uniquement par masquage dans l'interface.
4. Les identifiants reçus du navigateur (ex. `organizationId`) sont toujours revérifiés contre le contexte locataire. Une ressource d'un autre MSP est traitée comme inexistante (404 ou refus du formulaire), sans révéler qu'elle existe.
5. `IgnoreQueryFilters()` est interdit en dehors du code de planification du Worker (sélection et verrouillage des moniteurs de tous les comptes) : un test d'architecture le vérifie pour Core, Infrastructure et Web. Toute nouvelle utilisation doit être justifiée en revue.
6. Chaque fonctionnalité exposant des données ajoute un test d'isolation : un utilisateur d'un autre MSP, et un utilisateur client non rattaché, obtiennent un refus ou un résultat vide.

---

## 3. Sécurité des contrôles réseau

Les connexions SSL/TLS, RDAP et SMTP passent par la garde réseau dans `Infrastructure`. Les requêtes DNS utilisent uniquement les résolveurs du système ou ceux configurés par l'exploitant (§3.3).

### 3.1. Validation des noms d'hôte

- Conversion IDN → punycode (`IdnMapping`), passage en minuscules, suppression du point final.
- Refus des adresses IP littérales, des noms sans point, des libellés invalides et des suffixes publics seuls (ex. `co.uk`).
- Libellés autorisés : lettres, chiffres et tirets, 63 caractères au plus, sans tiret au début ni à la fin ; 253 caractères au plus au total. Le dernier libellé ne peut pas être entièrement numérique.
- Le domaine enregistré est calculé avec la section ICANN de la Public Suffix List, embarquée dans l'application. Une extension absente de la liste (ex. `serveur.local`) est acceptée ; le domaine enregistré est alors formé des deux derniers libellés.
- Ces règles sont appliquées par `HostnameValidator` (`Core`) à chaque création ou modification d'un domaine. Le port est compris entre 1 et 65535 ; aucune liste plus restrictive n'est appliquée (§3.3).

### 3.2. Validation des adresses après résolution

Pour SSL/TLS, RDAP et SMTP, le nom d'hôte est résolu, seules les adresses publiques sont retenues (IPv4 de préférence), puis la connexion est établie **sur l'adresse validée** (et non par une nouvelle résolution) afin d'empêcher le DNS rebinding. Le nom d'hôte d'origine reste utilisé pour TLS. Chaque nouvelle connexion RDAP, y compris après redirection, est validée ; RDAP n'utilise pas de proxy HTTP système, qui contournerait cette vérification. Si toutes les adresses sont privées ou réservées, la connexion est refusée.

Plages bloquées par défaut (`Monitoring:AllowPrivateAddresses = false`) :

| IPv4 | IPv6 |
|---|---|
| `0.0.0.0/8` — réseau courant | `::/128` — non spécifiée |
| `10.0.0.0/8` — privé | `::1/128` — boucle locale |
| `100.64.0.0/10` — CGNAT | `::ffff:0:0/96` — IPv4 mappée (l'adresse IPv4 contenue est vérifiée) |
| `127.0.0.0/8` — boucle locale | `2001:db8::/32` — documentation |
| `169.254.0.0/16` — lien local, métadonnées cloud | `fc00::/7` — adresses locales uniques |
| `172.16.0.0/12` — privé | `fe80::/10` — lien local |
| `192.0.0.0/24` — IETF | `fec0::/10` — site local (obsolète) |
| `192.0.2.0/24`, `198.51.100.0/24`, `203.0.113.0/24` — documentation | `ff00::/8` — multicast |
| `192.168.0.0/16` — privé | |
| `198.18.0.0/15` — tests de performance | |
| `224.0.0.0/4` — multicast | |
| `240.0.0.0/4` et `255.255.255.255` — réservé, diffusion | |

En IPv6, seules les adresses de `2000::/3` sont admises, sauf `2001::/23`, `2001:db8::/32` et `2002::/16` qui sont refusées. Cette politique restrictive bloque notamment les adresses de traduction NAT64 et 6to4 ; les adresses IPv4 mappées sont évaluées selon les règles IPv4.

L'autorisation des adresses privées et réservées est désactivée par défaut. Seul l'administrateur Windows local peut la modifier dans l'onglet **Réseau** de `CertSight-Serveur.exe`, avec confirmation pour l'activation ; ce choix est journalisé, partagé par tous les comptes MSP et prend le pas sur `Monitoring:AllowPrivateAddresses`. Aucun formulaire Web ne permet cette modification. La garde résout toujours le nom et connecte l'adresse retenue, mais ne bloque plus ces plages : cette option est réservée au laboratoire et aux réseaux de confiance. Une connexion déjà commencée peut se terminer après la désactivation ; chaque nouvelle connexion RDAP, y compris après redirection, relit la politique. Sans réglage enregistré, configurer `Monitoring:AllowPrivateAddresses` identiquement pour le Web et le Worker.

### 3.3. Ports et protocoles

- Contrôles SSL/TLS : le port est celui saisi pour le domaine (1 à 65535) ; aucune liste de ports autorisés n'est appliquée aujourd'hui. Aucune donnée n'est envoyée sur la connexion : seule la poignée de main TLS est réalisée pour lire le certificat.
- DNS : les requêtes partent vers les résolveurs système ou ceux définis par l'exploitant dans `Monitoring:DnsServers` (adresses IP, port 53 par défaut). Le domaine surveillé ne choisit pas le résolveur ; la collecte des enregistrements n'établit aucune connexion vers les adresses contenues dans les réponses.
- RDAP : HTTPS vers les serveurs listés dans le fichier d'amorçage IANA, avec le serveur de repli `Monitoring:RdapBaseUrl` ; au plus 3 redirections. Les URL d'amorçage et de repli doivent être HTTPS et sans identifiants.
- SMTP : connexion à l'adresse résolue et validée par la garde ; STARTTLS, TLS dès la connexion ou absence de chiffrement selon le paramètre choisi. En mode chiffré, le certificat du serveur est validé. Un compte ne peut demander qu'un e-mail de test par minute, et un message en échec est abandonné après 10 tentatives. Seule la cause d'un échec est conservée, jamais la réponse du serveur.

### 3.4. Limites de ressources

- Délai maximum par contrôle (`Monitoring:CheckTimeout`) et délai global par domaine.
- Nombre maximum de domaines contrôlés simultanément (`Monitoring:MaxParallelChecks`), partagé par toutes les demandes dans chaque processus Web ou Worker. Les types d'un domaine et les requêtes DNS restent parallèles ; la limite n'est donc pas un nombre exact de connexions, ni une limite globale entre processus. Les envois SMTP ont une limite séparée par Worker.
- « Tout vérifier maintenant » contrôle au plus 20 domaines dans la requête ; les suivants sont mis en file pour le Worker.
- Un contrôle qui dépasse son délai est enregistré en échec : il ne bloque ni les autres domaines ni le Worker.

La revue S06-01 a identifié et corrigé l'absence de garde sur les connexions RDAP et leurs redirections, ainsi que l'absence de limite partagée entre demandes manuelles simultanées. Les tests vérifient l'isolation des locataires, les adresses IPv4/IPv6 et mappées, le refus d'une redirection vers une adresse privée, la limite de redirections et le sémaphore de contrôle. Les ports publics 1 à 65535 restent autorisés : filtrer plus strictement les sorties au niveau du pare-feu si nécessaire.

---

## 4. Protection des secrets

- Le mot de passe SMTP est chiffré avec ASP.NET Core Data Protection avant enregistrement et n'est jamais renvoyé à l'interface (champ « inchangé » si vide). Les clés Data Protection sont stockées dans un dossier protégé par les permissions du système de fichiers et, sous Windows, par DPAPI à l'échelle de la machine. L'authentification SMTP n'est effectuée qu'après établissement de TLS.
- La chaîne de connexion PostgreSQL est fournie par variable d'environnement ou fichier de configuration non versionné, lisible uniquement par le compte de service.
- Aucun secret n'est écrit dans les logs ; les objets de configuration sensibles ne sont pas journalisés.
- Journalisation structurée (`LoggerMessage`) des opérations importantes, identifiées par leurs identifiants (utilisateur, compte MSP, domaine, alerte) et jamais par une adresse e-mail ou un mot de passe : tentatives de connexion (réussite, échec, verrouillage, compte désactivé), contrôles de domaine, alertes levées, escaladées, acquittées ou résolues, modifications d'administration (utilisateurs, organisations, domaines, paramètres, console serveur).
- Aucun secret réel n'est versionné ; en développement, utiliser `dotnet user-secrets`.
- En mode HTTPS local optionnel, la clé privée est conservée dans un PFX chiffré,
  hors du dossier public, avec accès limité au compte de service Web
  (nouveaux fichiers `600` sous Linux, ACL à configurer sous Windows).
  Sous Windows, Schannel nécessite aussi une clé importée dans le profil du
  compte de service ; elle est supprimée lors de la libération du certificat.
  Son mot de passe reste dans la configuration protégée. Seul le certificat
  public est exportable par l'interface ; le Worker ne lit pas ce fichier.

---

## 5. Authentification et session

- ASP.NET Core Identity : mots de passe de 12 caractères minimum, verrouillage après 5 échecs pendant 15 minutes.
- Cookies `Secure`, `HttpOnly`, `SameSite=Lax` ; HTTPS obligatoire (HSTS en production).
- Derrière un reverse proxy local, les en-têtes `X-Forwarded-For` et `X-Forwarded-Proto` ne sont acceptés que depuis les adresses de boucle locale ; le proxy doit conserver l'en-tête `Host`.
- Protection antiforgery active sur tous les formulaires.
- Les opérations d'administration (création, désactivation, déverrouillage, réinitialisation de mot de passe, fermeture des sessions, changement de rôle, suppression d'utilisateurs, renommage du compte, paramètres de surveillance) sont réservées au rôle `MspAdmin` et journalisées.
- Toute page exige un utilisateur authentifié (`[Authorize]` sur les pages et politique de repli sur les autres points de terminaison). Seules les pages de connexion, d'inscription, d'accès refusé, de verrouillage et d'erreur sont `[AllowAnonymous]` ; un test fait échouer la CI si une autre page l'est.
- Politiques d'autorisation :

| Politique | Règle |
|---|---|
| `RequireMspAdmin` | Rôle `MspAdmin` |
| `RequireMspOperator` | Rôle `MspAdmin` ou `MspOperator` |
| `RequireServerAdmin` | Rôle `MspAdmin` **et** appartenance au plus ancien compte MSP (propriétaire de l'installation) : état et diagnostic `/admin/server`, inscription au service dans **Paramètres** |
| `RequireOrganizationAccess` | Ressource : identifiant de l'organisation. Rôles MSP : organisation de leur compte MSP. `ClientUser` : organisation d'un de ses `OrganizationMembership` |

- Le cookie d'authentification porte le `MspAccountId` de l'utilisateur (claim `certsight:msp_account_id`) et ses rôles.
- L'inscription publique crée un nouveau compte MSP et son administrateur. Elle n'est ouverte que tant qu'aucun compte MSP n'existe (création du compte propriétaire de l'installation) ; ensuite, seul l'administrateur du compte propriétaire peut la rouvrir depuis **Paramètres** (réglage `ServerSettings.PublicRegistrationEnabled`, fermé par défaut, changement journalisé). Il peut aussi activer ou désactiver l'écran d'inscription ; ce choix enregistré prime sur `Registration:Enabled`. Fermée, la page répond 404 et le lien disparaît de la connexion et du menu.
- L'administrateur MSP crée les autres utilisateurs avec un mot de passe initial. L'utilisateur doit le changer à sa première connexion : tant qu'il ne l'a pas fait, toute page le redirige vers `/Account/ChangePassword`.
- Un utilisateur désactivé ne peut plus se connecter ; la connexion affiche le même message qu'un mot de passe incorrect. Ses sessions ouvertes sont revalidées chaque minute et fermées au plus tard une minute après la désactivation. Un administrateur ne peut pas désactiver son propre compte.
- Une réinitialisation de mot de passe par un administrateur impose un changement à la prochaine connexion. « Fermer les sessions » invalide les cookies existants de l'utilisateur. Un administrateur ne peut pas agir sur son propre compte, ni modifier ou supprimer un autre administrateur.
- Le Web n'expose aucun ordre Worker, réglage réseau, contrôle de service ou
  gestion de certificat, même à l'administrateur du compte propriétaire.
  Les anciens formulaires sont rejetés ; les anciennes routes de certificat
  ne sont plus publiées. L'état synthétique et le diagnostic restent
  protégés par `RequireServerAdmin`, avec antiforgery pour le diagnostic.
- `CertSight-Serveur.exe` exige une élévation UAC et vérifie aussi le rôle
  administrateur Windows au démarrage. Il contrôle uniquement les services
  locaux `CertSightWeb` et `CertSightWorker` ; aucun port d'administration
  supplémentaire n'est ouvert. Les opérations locales sont journalisées
  dans le journal Windows Application avec le SID de l'auteur, sans secrets.
  Les ordres et la politique réseau sont transmis par PostgreSQL, sans
  contournement des filtres de locataire.
- La gestion du certificat HTTPS local et l'export du certificat public sont
  exclusivement locaux. Le Web doit être arrêté pour le renouvellement,
  puis redémarré pour charger le nouveau fichier. La génération exige une
  confirmation du remplacement. Les noms DNS et IP ne sont jamais
  résolus. Un certificat auto-signé ne prouve pas l'identité du serveur :
  vérifier son empreinte par un canal de confiance avant de l'approuver sur
  les postes, et renouveler cette approbation après chaque remplacement.
- Les journaux d'administration indiquent l'utilisateur concerné, l'auteur et le compte MSP par leurs identifiants, sans adresse e-mail ni mot de passe.

---

## 6. Chaîne logicielle

- La CI échoue si un paquet NuGet direct ou transitif présente une vulnérabilité connue.
- Les alertes et mises à jour de sécurité Dependabot doivent être activées dans les paramètres du dépôt ; leur état nécessite une vérification par un administrateur.
- Dependabot met à jour les paquets NuGet et les actions GitHub chaque semaine.
- Les actions GitHub sont épinglées par SHA de commit ; les workflows disposent des permissions minimales.
- Les artefacts de release sont accompagnés de leurs sommes de contrôle SHA-256.
