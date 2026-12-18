# Sécurité — CertSight

Ce document détaille les exigences de sécurité du [document de conception](conception.md) (§8). Il sert de référence pendant le développement, la revue du Sprint 06 et la refonte Compose du Sprint 07.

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

Les connexions SSL/TLS, HTTP, RDAP, WHOIS et SMTP passent par la garde réseau dans `Infrastructure`. Les requêtes DNS utilisent uniquement les résolveurs du système ou ceux configurés par l'exploitant (§3.3).

### 3.1. Validation des noms d'hôte

- Conversion IDN → punycode (`IdnMapping`), passage en minuscules, suppression du point final.
- Refus des adresses IP littérales, des noms sans point, des libellés invalides et des suffixes publics seuls (ex. `co.uk`).
- Libellés autorisés : lettres, chiffres et tirets, 63 caractères au plus, sans tiret au début ni à la fin ; 253 caractères au plus au total. Le dernier libellé ne peut pas être entièrement numérique.
- Le domaine enregistré est calculé avec la section ICANN de la Public Suffix List, embarquée dans l'application. Une extension absente de la liste (ex. `serveur.local`) est acceptée ; le domaine enregistré est alors formé des deux derniers libellés.
- Ces règles sont appliquées par `HostnameValidator` (`Core`) à chaque création ou modification d'un domaine. Le port est compris entre 1 et 65535 ; aucune liste plus restrictive n'est appliquée (§3.3).

### 3.2. Validation des adresses après résolution

Pour SSL/TLS, HTTP, RDAP, WHOIS et SMTP, le nom d'hôte est résolu, seules les adresses publiques sont retenues (IPv4 de préférence ; toutes les adresses retenues si l'analyse « toutes les adresses » est activée), puis la connexion est établie **sur l'adresse validée** (et non par une nouvelle résolution) afin d'empêcher le DNS rebinding. Le nom d'hôte d'origine reste utilisé pour TLS. Chaque nouvelle connexion RDAP, y compris après redirection, est validée ; RDAP n'utilise pas de proxy HTTP système, qui contournerait cette vérification. Si toutes les adresses sont privées ou réservées, la connexion est refusée.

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

L'autorisation des adresses privées et réservées est désactivée par défaut. Seul l'administrateur MSP du compte propriétaire peut la modifier dans **Paramètres → Fonctionnalités du serveur**, avec confirmation pour l'activation. Le choix est enregistré en base, journalisé et partagé par tous les comptes MSP ; il prévaut sur la valeur initiale `Monitoring__AllowPrivateAddresses` de Compose. La garde résout toujours le nom et connecte l'adresse retenue, mais ne bloque plus ces plages : cette option est réservée aux réseaux de confiance. Une connexion déjà commencée peut se terminer après la désactivation ; chaque nouvelle connexion RDAP, y compris après redirection, relit la politique. Sans réglage enregistré, le Web et le Worker utilisent la même valeur de configuration.

### 3.3. Ports et protocoles

- Contrôles SSL/TLS : le port est celui saisi pour le domaine (1 à 65535) ; aucune liste de ports autorisés n'est appliquée aujourd'hui. Aucune donnée applicative n'est envoyée : seule la poignée de main TLS est réalisée pour lire le certificat. En mode SMTP STARTTLS, le contrôle envoie seulement `EHLO certsight.invalid` puis `STARTTLS` ; les lignes de réponse sont bornées à 1000 caractères et 50 lignes.
- Chaîne de certificats : elle est construite sans télécharger les certificats manquants (AIA) et sans vérification de révocation en ligne (OCSP, CRL). Ces téléchargements ouvriraient des connexions HTTP hors de la garde ; une chaîne incomplète est donc signalée comme invalide.
- Analyses optionnelles, désactivées par défaut : le contrôle de toutes les adresses ouvre une connexion par adresse retenue par la garde (16 au plus) ; le test des protocoles obsolètes ouvre deux connexions vers l'adresse déjà validée et n'envoie qu'un `ClientHello` TLS 1.0 puis TLS 1.1, sans terminer l'échange de clés.
- Site web : contrôle désactivé par défaut, activé par compte et excluable par domaine ; exécuté seulement pour un domaine en TLS direct sur le port 443 ou 8443. Une requête `GET` HTTPS vers le nom d'hôte, le port et le chemin du domaine, sans proxy, avec validation du certificat. Les redirections sont suivies une à une (5 au plus, HTTP ou HTTPS seulement) et chaque connexion, redirection comprise, est validée par la garde. Pour le port 443, une requête `GET http://nom/` sur le port 80 vérifie la redirection vers HTTPS, sans la suivre et avec un tiers du délai. Les en-têtes de réponse sont limités à 64 Kio ; la page n'est lue que si un contenu attendu est configuré, jusqu'à 256 Kio, sans exécuter de script. Seuls le code, le temps de réponse, les redirections et cinq en-têtes de sécurité sont conservés.
- DNS : les requêtes partent vers les résolveurs système ou ceux définis par l'exploitant dans `Monitoring:DnsServers` (adresses IP, port 53 par défaut). Le domaine surveillé ne choisit pas le résolveur ; la collecte des enregistrements n'établit aucune connexion vers les adresses contenues dans les réponses. Le comptage SPF suit au plus 10 inclusions ; chaque contrôle lit au plus 50 enregistrements par type et 1000 caractères par texte. Seule l'analyse optionnelle des serveurs faisant autorité (désactivée par défaut) interroge d'autres serveurs : au plus 4 serveurs de noms de la zone, sur le port 53, après validation de leur adresse par la garde, sans récursion ni cache.
- RDAP : HTTPS vers les serveurs listés dans le fichier d'amorçage IANA, avec le serveur de repli `Monitoring:RdapBaseUrl` ; au plus 3 redirections. Les URL d'amorçage et de repli doivent être HTTPS et sans identifiants. Les statuts et serveurs de noms reçus sont bornés (20 statuts, 13 serveurs).
- WHOIS : uniquement si l'analyse optionnelle est activée (désactivée par défaut) et pour une extension absente du fichier d'amorçage RDAP. TCP port 43 vers `whois.iana.org`, puis vers le serveur WHOIS que l'IANA indique pour l'extension ; chaque adresse est validée par la garde. La réponse est lue jusqu'à 64 Kio dans le délai `CheckTimeout`, et n'est ni conservée ni affichée : seuls les champs reconnus sont enregistrés.
- SMTP : connexion à l'adresse résolue et validée par la garde ; STARTTLS, TLS dès la connexion ou absence de chiffrement selon le paramètre choisi. En mode chiffré, le certificat du serveur est validé. Un compte ne peut demander qu'un e-mail de test par minute, et un message en échec est abandonné après 10 tentatives. Seule la cause d'un échec est conservée, jamais la réponse du serveur.

### 3.4. Limites de ressources

- Délai maximum par contrôle (`Monitoring:CheckTimeout`) et délai global par domaine. Les connexions supplémentaires d'un contrôle SSL/TLS (adresses multiples, protocoles obsolètes, STARTTLS) partagent ce même délai, comme les deux requêtes WHOIS d'un contrôle du nom de domaine et les requêtes (redirections comprises) d'un contrôle du site web.
- Nombre maximum de domaines contrôlés simultanément (`Monitoring:MaxParallelChecks`), partagé par toutes les demandes dans chaque processus Web ou Worker. Les types d'un domaine et les requêtes DNS restent parallèles ; la limite n'est donc pas un nombre exact de connexions, ni une limite globale entre processus. Les envois SMTP ont une limite séparée par Worker.
- « Tout vérifier maintenant » contrôle au plus 20 domaines dans la requête ; les suivants sont mis en file pour le Worker.
- Un contrôle qui dépasse son délai est enregistré en échec : il ne bloque ni les autres domaines ni le Worker.

La revue S06-01 a identifié et corrigé l'absence de garde sur les connexions RDAP et leurs redirections, ainsi que l'absence de limite partagée entre demandes manuelles simultanées. Les tests vérifient l'isolation des locataires, les adresses IPv4/IPv6 et mappées, le refus d'une redirection vers une adresse privée, la limite de redirections et le sémaphore de contrôle. Les ports publics 1 à 65535 restent autorisés : filtrer plus strictement les sorties au niveau du pare-feu si nécessaire.

---

## 4. Protection des secrets

- Le mot de passe SMTP est chiffré avec ASP.NET Core Data Protection avant enregistrement et n'est jamais renvoyé à l'interface (champ « inchangé » si vide). Le volume persistant `certsight-keys` est monté en lecture-écriture au même chemin par le Web et le Worker ; protéger ce volume et ses sauvegardes. Les clés ne sont pas chiffrées au repos par Compose.
- La chaîne de connexion PostgreSQL est construite au démarrage depuis les variables de configuration Compose. Le mot de passe se configure dans `.env` ou dans un fichier de secret monté par `compose.secrets.yaml`. Restreindre l'accès au fichier `.env`, au secret et aux sauvegardes.
- Aucun secret n'est écrit dans les logs ; les objets de configuration sensibles ne sont pas journalisés.
- Journalisation structurée (`LoggerMessage`) des opérations importantes, identifiées par leurs identifiants (utilisateur, compte MSP, domaine, alerte) et jamais par une adresse e-mail ou un mot de passe : tentatives de connexion (réussite, échec, verrouillage, compte désactivé), contrôles de domaine, alertes levées, escaladées, acquittées ou résolues, modifications d'administration.
- Aucun secret réel n'est versionné ; en développement, utiliser `dotnet user-secrets`.
- En production, terminer le HTTPS dans Nginx Proxy Manager (mode recommandé) ou monter un certificat PEM et sa clé privée en lecture seule avec `compose.tls.yaml`. CertSight ne crée ni ne renouvelle de certificats. Dans le mode PEM, limiter les permissions sur les fichiers hôte et les rendre lisibles uniquement par l'UID du Web ; redémarrer Web après chaque renouvellement. Le mode NPM n'expose aucun port Web sur l'hôte. En mode PEM, l'adresse de publication est limitée à la boucle locale par défaut ; toute exposition réseau doit être réservée au proxy par le pare-feu.

---

## 5. Authentification et session

- ASP.NET Core Identity : mots de passe de 12 caractères minimum, verrouillage après 5 échecs pendant 15 minutes.
- Cookies `Secure`, `HttpOnly`, `SameSite=Lax` ; HTTPS obligatoire (HSTS en production).
- Derrière un reverse proxy, les en-têtes `X-Forwarded-For` et `X-Forwarded-Proto` ne sont acceptés que depuis les adresses déclarées par `ForwardedHeaders__KnownProxies__0` ou `ForwardedHeaders__KnownNetworks__0`. Seules les adresses de boucle locale sont approuvées par défaut ; le proxy doit conserver l'en-tête `Host`.
- Protection antiforgery active sur tous les formulaires.
- Les opérations d'administration (création, désactivation, déverrouillage, réinitialisation de mot de passe, fermeture des sessions, changement de rôle, suppression d'utilisateurs, renommage du compte, paramètres de surveillance) sont réservées au rôle `MspAdmin` et journalisées.
- Toute page exige un utilisateur authentifié (`[Authorize]` sur les pages et politique de repli sur les autres points de terminaison). Seules les pages de connexion, d'inscription, d'accès refusé, de verrouillage et d'erreur sont `[AllowAnonymous]` ; un test fait échouer la CI si une autre page l'est.
- Politiques d'autorisation :

| Politique | Règle |
|---|---|
| `RequireMspAdmin` | Rôle `MspAdmin` |
| `RequireMspOperator` | Rôle `MspAdmin` ou `MspOperator` |
| `RequireServerAdmin` | Rôle `MspAdmin` **et** appartenance au plus ancien compte MSP (propriétaire de l'installation) : état, diagnostic et actions Worker `/admin/server`, paramètres globaux dans **Paramètres** |
| `RequireOrganizationAccess` | Ressource : identifiant de l'organisation. Rôles MSP : organisation de leur compte MSP. `ClientUser` : organisation d'un de ses `OrganizationMembership` |

- Le cookie d'authentification porte le `MspAccountId` de l'utilisateur (claim `certsight:msp_account_id`) et ses rôles.
- L'inscription publique crée un nouveau compte MSP et son administrateur. Elle n'est ouverte que tant qu'aucun compte MSP n'existe (création du compte propriétaire de l'installation) ; ensuite, seul l'administrateur du compte propriétaire peut la rouvrir depuis **Paramètres** (réglage `ServerSettings.PublicRegistrationEnabled`, fermé par défaut, changement journalisé). Il peut aussi activer ou désactiver l'écran d'inscription ; ce choix enregistré prime sur `Registration:Enabled`. Fermée, la page répond 404 et le lien disparaît de la connexion et du menu.
- L'administrateur MSP crée les autres utilisateurs avec un mot de passe initial. L'utilisateur doit le changer à sa première connexion : tant qu'il ne l'a pas fait, toute page le redirige vers `/Account/ChangePassword`.
- Un utilisateur désactivé ne peut plus se connecter ; la connexion affiche le même message qu'un mot de passe incorrect. Ses sessions ouvertes sont revalidées chaque minute et fermées au plus tard une minute après la désactivation. Un administrateur ne peut pas désactiver son propre compte.
- Une réinitialisation de mot de passe par un administrateur impose un changement à la prochaine connexion. « Fermer les sessions » invalide les cookies existants de l'utilisateur. Un administrateur ne peut pas agir sur son propre compte, ni modifier ou supprimer un autre administrateur.
- Les routes d'administration et les formulaires sont protégés par `RequireServerAdmin` et antiforgery. Les ordres Worker sont écrits en base ; aucune API de contrôle de l'hôte ou des conteneurs n'est exposée.
- Le TLS de production est terminé au reverse proxy, sauf si l'exploitant choisit le mode PEM direct. Les adresses de proxy de confiance sont configurées explicitement ; ne pas approuver tous les réseaux (`0.0.0.0/0`). Le reverse proxy doit être le seul accès public au Web.
- Les journaux d'administration indiquent l'utilisateur concerné, l'auteur et le compte MSP par leurs identifiants, sans adresse e-mail ni mot de passe.

---

## 6. Chaîne logicielle

- La CI échoue si un paquet NuGet direct ou transitif présente une vulnérabilité connue ; les images publiées sont analysées pour les vulnérabilités corrigibles élevées et critiques.
- Les alertes et mises à jour de sécurité Dependabot doivent être activées dans les paramètres du dépôt ; leur état nécessite une vérification par un administrateur.
- Dependabot met à jour les paquets NuGet et les actions GitHub chaque semaine.
- Les actions GitHub sont épinglées par SHA de commit ; les workflows disposent des permissions minimales.
- Les images de release sont publiées avec SBOM et attestation de provenance.
- Conteneurs durcis (`compose.yaml`) : applications exécutées sous l'utilisateur non root `1654`, système de fichiers racine en lecture seule avec un `/tmp` en mémoire (`noexec` pour le Web et le Worker), `cap_drop: ALL`, `no-new-privileges`, limites de mémoire et de CPU, journaux Docker bornés. PostgreSQL n'est joignable que par le réseau interne, sans port publié, et le Web ne publie aucun port en mode Nginx Proxy Manager.
