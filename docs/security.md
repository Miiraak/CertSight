# Sécurité — CertSight

Ce document détaille les exigences de sécurité du [README](../README.md) (§8). Il sert de référence pendant le développement et de grille pour la revue de sécurité du Sprint 06.

Pour signaler une vulnérabilité, voir [SECURITY.md](../SECURITY.md).

---

## 1. Menaces principales

| Menace | Exemple | Section |
|---|---|---|
| Fuite de données entre clients | Un MSP consulte les domaines d'un autre MSP | [§2](#2-isolation-des-données) |
| SSRF | Un utilisateur ajoute `127.0.0.1` ou `metadata.internal` pour sonder le réseau interne du serveur | [§3](#3-sécurité-des-contrôles-réseau) |
| Vol de secrets | Lecture du mot de passe SMTP dans la base ou les logs | [§4](#4-protection-des-secrets) |
| Usurpation de compte | Attaque par force brute sur la page de connexion | [§5](#5-authentification-et-session) |
| Déni de service | Ajout de milliers de domaines lents à répondre | [§3](#3-sécurité-des-contrôles-réseau) |

---

## 2. Isolation des données

Règles obligatoires :

1. Toute entité appartenant à un client porte un `MspAccountId` et est couverte par un filtre de requête global EF Core (test sur le modèle). Seule exception : `AppUser`, que les services filtrent explicitement (voir [architecture.md §5](architecture.md#5-multi-clients)). Sans locataire, les filtres ne renvoient rien.
2. Un utilisateur `ClientUser` n'accède qu'aux organisations de ses `OrganizationMembership`.
3. L'autorisation est vérifiée côté serveur dans chaque page et service, jamais uniquement par masquage dans l'interface.
4. Les identifiants reçus du navigateur (ex. `organizationId`) sont toujours revérifiés contre le contexte locataire. Une ressource d'un autre MSP est traitée comme inexistante (404 ou refus du formulaire), sans révéler qu'elle existe.
5. `IgnoreQueryFilters()` est interdit en dehors du code de planification du Worker : un test d'architecture le vérifie pour Core, Infrastructure et Web. Toute nouvelle utilisation doit être justifiée en revue.
6. Chaque fonctionnalité exposant des données ajoute un test d'isolation : un utilisateur d'un autre MSP, et un utilisateur client non rattaché, obtiennent un refus ou un résultat vide.

---

## 3. Sécurité des contrôles réseau

Tous les contrôles sortants (SSL/TLS, DNS, RDAP) passent par une garde réseau unique dans `Infrastructure`.

### 3.1. Validation des noms d'hôte

- Conversion IDN → punycode (`IdnMapping`), passage en minuscules, suppression du point final.
- Refus des adresses IP littérales, des noms sans point, des libellés invalides et des suffixes publics seuls (ex. `co.uk`).
- Libellés autorisés : lettres, chiffres et tirets, 63 caractères au plus, sans tiret au début ni à la fin ; 253 caractères au plus au total. Le dernier libellé ne peut pas être entièrement numérique.
- Le domaine enregistré est calculé avec la section ICANN de la Public Suffix List, embarquée dans l'application. Une extension absente de la liste (ex. `serveur.local`) est acceptée ; le domaine enregistré est alors formé des deux derniers libellés.
- Ces règles sont appliquées par `HostnameValidator` (`Core`) à chaque création ou modification d'un domaine. Le port est compris entre 1 et 65535 ; la liste des ports autorisés (§3.3) est appliquée par la garde réseau, au moment du contrôle.

### 3.2. Validation des adresses après résolution

Le nom d'hôte est résolu, **chaque** adresse obtenue est vérifiée, puis la connexion est établie **sur l'adresse validée** (et non par une nouvelle résolution) afin d'empêcher le DNS rebinding. L'indication SNI conserve le nom d'hôte d'origine.

Plages bloquées par défaut (`NetworkSecurity:AllowPrivateNetworks = false`) :

| IPv4 | IPv6 |
|---|---|
| `0.0.0.0/8` — réseau courant | `::/128` — non spécifiée |
| `10.0.0.0/8` — privé | `::1/128` — boucle locale |
| `100.64.0.0/10` — CGNAT | `::ffff:0:0/96` — IPv4 mappée (vérifier l'adresse IPv4 contenue) |
| `127.0.0.0/8` — boucle locale | `64:ff9b::/96` — NAT64 (vérifier l'adresse IPv4 contenue) |
| `169.254.0.0/16` — lien local, métadonnées cloud | `100::/64` — rejet |
| `172.16.0.0/12` — privé | `2001:db8::/32` — documentation |
| `192.0.0.0/24` — IETF | `fc00::/7` — adresses locales uniques |
| `192.0.2.0/24`, `198.51.100.0/24`, `203.0.113.0/24` — documentation | `fe80::/10` — lien local |
| `192.168.0.0/16` — privé | `ff00::/8` — multicast |
| `198.18.0.0/15` — tests de performance | |
| `224.0.0.0/4` — multicast | |
| `240.0.0.0/4` et `255.255.255.255` — réservé, diffusion | |

`AllowPrivateNetworks = true` est destiné aux MSP qui surveillent des services internes ; cette option est désactivée par défaut et son activation est journalisée au démarrage.

### 3.3. Ports et protocoles

- Contrôles SSL/TLS limités aux ports de `NetworkSecurity:AllowedPorts` (par défaut `443`).
- RDAP : HTTPS uniquement, vers les serveurs listés dans le fichier d'amorçage IANA ; au plus 3 redirections, chacune revalidée par la garde réseau ; taille de réponse limitée à 1 Mo.

### 3.4. Limites de ressources

- Délai maximum par contrôle (`Monitoring:CheckTimeout`).
- Nombre maximum de contrôles simultanés (`Monitoring:MaxConcurrency`).
- Le déclenchement manuel « Vérifier maintenant » est limité en fréquence par utilisateur.

---

## 4. Protection des secrets

- Le mot de passe SMTP est chiffré avec ASP.NET Core Data Protection avant enregistrement ; il n'est jamais renvoyé à l'interface (champ « inchangé » si vide).
- Les clés Data Protection sont stockées dans `DataProtection:KeysPath`, protégées par les permissions du système de fichiers et, sous Windows, par DPAPI.
- La chaîne de connexion PostgreSQL est fournie par variable d'environnement ou fichier de configuration non versionné, lisible uniquement par le compte de service.
- Aucun secret n'est écrit dans les logs ; les objets de configuration sensibles ne sont pas journalisés.
- Aucun secret réel n'est versionné ; en développement, utiliser `dotnet user-secrets`.

---

## 5. Authentification et session

- ASP.NET Core Identity : mots de passe de 12 caractères minimum, verrouillage après 5 échecs pendant 15 minutes.
- Cookies `Secure`, `HttpOnly`, `SameSite=Lax` ; HTTPS obligatoire (HSTS en production).
- Protection antiforgery active sur tous les formulaires.
- Les opérations d'administration (utilisateurs, rôles, paramètres SMTP) sont réservées au rôle `MspAdmin` et journalisées.
- Toute page exige un utilisateur authentifié (`[Authorize]` sur les pages et politique de repli sur les autres points de terminaison). Seules les pages de connexion, d'inscription, d'accès refusé, de verrouillage et d'erreur sont `[AllowAnonymous]` ; un test fait échouer la CI si une autre page l'est.
- Politiques d'autorisation :

| Politique | Règle |
|---|---|
| `RequireMspAdmin` | Rôle `MspAdmin` |
| `RequireMspOperator` | Rôle `MspAdmin` ou `MspOperator` |
| `RequireOrganizationAccess` | Ressource : identifiant de l'organisation. Rôles MSP : organisation de leur compte MSP. `ClientUser` : organisation d'un de ses `OrganizationMembership` |

- Le cookie d'authentification porte le `MspAccountId` de l'utilisateur (claim `certsight:msp_account_id`) et ses rôles.
- L'inscription publique crée un nouveau compte MSP et son administrateur. Elle se désactive avec `Registration:Enabled=false` : la page répond alors 404.
- L'administrateur MSP crée les autres utilisateurs avec un mot de passe initial. L'utilisateur doit le changer à sa première connexion : tant qu'il ne l'a pas fait, toute page le redirige vers `/Account/ChangePassword`.
- Un utilisateur désactivé ne peut plus se connecter ; la connexion affiche le même message qu'un mot de passe incorrect. Ses sessions ouvertes sont revalidées chaque minute et fermées au plus tard une minute après la désactivation. Un administrateur ne peut pas désactiver son propre compte.
- Les journaux d'administration indiquent l'utilisateur concerné, l'auteur et le compte MSP par leurs identifiants, sans adresse e-mail ni mot de passe.

---

## 6. Chaîne logicielle

- La CI échoue si un paquet NuGet direct ou transitif présente une vulnérabilité connue.
- Les alertes et mises à jour de sécurité Dependabot sont activées.
- Dependabot met à jour les paquets NuGet et les actions GitHub chaque semaine.
- Les actions GitHub sont épinglées par SHA de commit ; les workflows disposent des permissions minimales.
- Les artefacts de release sont accompagnés de leurs sommes de contrôle SHA-256.
