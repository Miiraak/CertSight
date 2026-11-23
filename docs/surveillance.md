# Surveillance et administration — CertSight

Ce guide explique comment fonctionne la surveillance (SSL/TLS, DNS, nom de domaine), comment la piloter depuis l'interface, comment administrer les comptes et le serveur, et comment la tester avec des domaines de démonstration.

- [1. Principe de fonctionnement](#1-principe-de-fonctionnement)
- [2. Mise en route locale](#2-mise-en-route-locale)
- [3. Piloter la surveillance](#3-piloter-la-surveillance)
- [4. Alertes](#4-alertes)
- [5. Gestion des comptes](#5-gestion-des-comptes)
- [6. Console serveur](#6-console-serveur)
- [7. Réglages techniques](#7-réglages-techniques)
- [8. Tester avec des domaines de démonstration](#8-tester-avec-des-domaines-de-démonstration)
- [9. Dépannage](#9-dépannage)
- [10. Limites connues](#10-limites-connues)

---

## 1. Principe de fonctionnement

Deux processus partagent la même base PostgreSQL :

| Processus | Rôle |
|---|---|
| **CertSight.Web** | Interface : gestion des organisations, domaines et utilisateurs, affichage des résultats, déclenchement de vérifications immédiates |
| **CertSight.Worker** | Surveillance automatique : contrôle les domaines à échéance, calcule les alertes, applique les ordres de la console serveur |

Pour chaque domaine actif, trois types de contrôle existent :

| Contrôle | Ce qui est vérifié | Cadence |
|---|---|---|
| **SSL/TLS** | Connexion au nom d'hôte et au port du domaine : sujet, émetteur, dates de validité, empreinte SHA-256, noms alternatifs, chaîne de certification, correspondance avec le nom d'hôte | Intervalle du compte (6 h par défaut) |
| **DNS** | Enregistrements `A`, `AAAA`, `CNAME`, `MX` et `NS` du nom d'hôte, interrogés en parallèle ; comparaison avec le contrôle précédent | Intervalle du compte (6 h par défaut) |
| **Nom de domaine** | Registrar, création, date d'expiration et statuts du domaine enregistré (RDAP) | Intervalle du compte, mais au plus une fois par 24 h |

Le **domaine enregistré** (ex. `client.ch`) est déduit du nom d'hôte (ex. `www.client.ch`) avec la Public Suffix List. Le contrôle RDAP porte sur ce domaine, le contrôle SSL et DNS sur le nom d'hôte. Plusieurs sous-domaines d'un même domaine partagent donc le même résultat RDAP (mis en cache 10 minutes).

Le Worker passe en revue les domaines toutes les 15 secondes (`PollInterval`) et ne lance que les contrôles arrivés à échéance, jusqu'à 8 à la fois. Chaque contrôle a un délai maximum (15 secondes par défaut, `CheckTimeout`) : un domaine lent ou injoignable ne retarde pas les autres. Un échec est enregistré comme résultat « échec » avec son message d'erreur.

Tous les contrôles sortants passent par la garde anti-SSRF (voir [security.md](security.md#3-sécurité-des-contrôles-réseau)) : un nom d'hôte qui se résout vers une adresse privée ou réservée est refusé.

---

## 2. Mise en route locale

1. Démarrer PostgreSQL et définir `ConnectionStrings__CertSight` pour le Web et le Worker (voir [development.md](development.md#2-mise-en-place)).
2. Lancer le Web en environnement `Development` : il applique les migrations au démarrage. Ailleurs, appliquer la migration avec `dotnet ef database update --project src/CertSight.Infrastructure --startup-project src/CertSight.Web`.

   ```bash
   dotnet run --project src/CertSight.Web
   ```

3. Dans un second terminal, lancer le Worker :

   ```bash
   dotnet run --project src/CertSight.Worker
   ```

4. Ouvrir `https://localhost:7117/Account/Register` et créer le compte MSP et son administrateur.
5. Créer une organisation (menu **Organisations**), puis ajouter un domaine (menu **Domaines → Nouveau domaine**).
6. Ouvrir la page du domaine et cliquer sur **Tout vérifier** : les trois panneaux (certificat, nom de domaine, DNS) se remplissent.

Le Web et le Worker doivent pouvoir joindre les domaines surveillés (TCP sur le port du domaine) et disposer d'un résolveur DNS. Le Worker doit tourner en permanence : sans lui, aucune vérification automatique n'a lieu (seules les vérifications immédiates depuis l'interface fonctionnent).

---

## 3. Piloter la surveillance

### 3.1. Paramètres du compte

Menu **Paramètres** (administrateur MSP). Les réglages s'appliquent à tous les domaines du compte :

| Réglage | Valeurs | Défaut |
|---|---|---|
| Intervalle entre deux contrôles | 15 minutes à 7 jours | 6 heures |
| Surveiller les certificats SSL/TLS | activé / désactivé | activé |
| Surveiller le DNS | activé / désactivé | activé |
| Surveiller l'enregistrement du nom de domaine (RDAP) | activé / désactivé | activé |

La même page permet de **renommer le compte MSP** et de lancer **Tout vérifier maintenant**.

### 3.2. Vérifications immédiates

| Où | Bouton | Effet |
|---|---|---|
| Page d'un domaine | **Tout vérifier** | Exécute les trois contrôles activés tout de suite |
| Page d'un domaine | **Vérifier le SSL/TLS**, **Vérifier le DNS**, **Vérifier le nom de domaine** | Exécute un seul contrôle |
| Liste des domaines ou Paramètres | **Tout vérifier maintenant** | Contrôle immédiatement jusqu'à 20 domaines actifs du compte ; les suivants sont mis en file et traités par le Worker à son prochain passage |

Un domaine peut être désactivé (modification du domaine) : il n'est plus contrôlé, mais son historique est conservé.

### 3.3. Bannière d'état du Worker

La bannière affichée sur l'accueil, la liste des domaines et les paramètres reflète l'état réel du Worker et se met à jour seule toutes les 15 secondes, sans recharger la page.

| Bannière | Signification | Disparaît quand |
|---|---|---|
| Rien (pastille verte **Worker actif** avec l'heure du dernier passage sur la page Paramètres) | Le Worker a donné signe de vie récemment et son dernier cycle a réussi | — |
| **Surveillance automatique inactive** | Le Worker n'a jamais démarré, ou n'a plus donné signe de vie depuis 3 battements (30 secondes au minimum) | Le Worker est relancé |
| **Surveillance en pause** | Un administrateur du serveur l'a suspendue | La surveillance est reprise |
| **Le dernier cycle du Worker a échoué** (alerte rouge avec le message d'erreur) | Le Worker tourne mais son dernier cycle a échoué (base indisponible, par exemple) | Un cycle réussit |

Le Worker écrit un signe de vie toutes les 10 secondes (`HeartbeatInterval`), y compris pendant un cycle long : un cycle lent ne déclenche donc pas de fausse alerte.

### 3.4. Statuts SSL

| Statut | Cause |
|---|---|
| **Valide** | Certificat de confiance, nom d'hôte couvert, expiration dans plus de 30 jours |
| **Expire sous 30 j / 14 j / 7 j** | Seuils d'avertissement |
| **Expiré** | La date de fin de validité est dépassée |
| **Invalide** | Chaîne de certification non fiable (auto-signé, racine inconnue…) ou nom d'hôte non couvert |
| **Injoignable** | Aucun certificat obtenu : nom introuvable, connexion refusée, délai dépassé, adresse refusée par la garde anti-SSRF |
| **Non vérifié** | Aucun contrôle effectué pour l'instant |

---

## 4. Alertes

Menu **Alertes**, tuile et tableau de l'accueil. Après chaque contrôle, les alertes sont recalculées à partir des derniers résultats :

- Il existe **au plus une alerte non résolue par domaine et par type**.
- Une alerte **monte en gravité** si la situation s'aggrave (une alerte « prise en charge » est alors rouverte).
- Elle **se résout toute seule** quand la condition disparaît.
- Les administrateurs et opérateurs MSP peuvent la **prendre en charge** ou la **résoudre** ; les utilisateurs clients la consultent seulement.

| Type | Déclencheur | Gravité |
|---|---|---|
| Expiration du certificat | Dans 30 / 14 / 7 jours, ou expiré | Information / Avertissement / Critique |
| Certificat invalide | Chaîne non fiable ou nom d'hôte non couvert | Critique |
| Certificat modifié | L'empreinte diffère du contrôle précédent | Information |
| Modification DNS | Les enregistrements diffèrent du contrôle précédent | Information |
| Expiration du nom de domaine | Dans 30 / 14 / 7 jours, ou expiré | Information / Avertissement / Critique |
| Échecs répétés | 3 contrôles SSL ou 3 contrôles DNS consécutifs en échec | Avertissement |

**Rétention.** Chaque heure, le Worker supprime l'historique et les alertes résolues plus anciens que `RetentionPeriod` (90 jours par défaut ; `00:00:00` désactive la purge). Le dernier résultat de chaque domaine est toujours conservé.

---

## 5. Gestion des comptes

Menu **Utilisateurs** (administrateur MSP). Les opérations sont limitées aux utilisateurs du compte MSP et journalisées.

**Liste.** Recherche par adresse e-mail, filtre par rôle, date de la dernière connexion, badges **Désactivé** et **Verrouillé**.

**Création.** Un administrateur crée des opérateurs MSP (gestion des organisations, des domaines et des alertes) ou des utilisateurs clients (lecture seule, limités aux organisations choisies) avec un mot de passe initial. L'utilisateur doit le changer à sa première connexion.

**Page d'un utilisateur :**

| Section | Action |
|---|---|
| Organisations | Choisir les organisations d'un utilisateur client |
| Accès | **Désactiver** (connexion impossible, sessions fermées en une minute au plus) ou **Réactiver** |
| Verrouillage | **Déverrouiller** un compte bloqué après 5 échecs de connexion (blocage de 15 minutes) |
| Mot de passe | **Réinitialiser le mot de passe** : nouveau mot de passe initial, à changer à la prochaine connexion |
| Sessions | **Fermer les sessions** : déconnecte l'utilisateur de tous ses appareils |
| Rôle | **Changer le rôle** entre opérateur MSP et utilisateur client |
| Suppression | **Supprimer l'utilisateur** (case de confirmation obligatoire) |

Garde-fous : on ne peut pas agir sur son propre compte (désactivation, rôle, suppression), et le rôle ou l'existence d'un administrateur ne peuvent pas être modifiés depuis cette page.

**Compte MSP.** Le nom du compte se change dans **Paramètres → Compte MSP → Renommer**.

---

## 6. Console serveur

Menu **Serveur** (`/admin/server`). Le Worker est partagé par tous les comptes MSP de l'installation : la console est donc réservée aux administrateurs du **plus ancien compte MSP** (le propriétaire de l'installation). Les autres utilisateurs obtiennent un refus d'accès et ne voient pas le menu.

**Cartes d'état** : Worker, base de données (latence), migrations (à jour ou en attente), file de vérifications demandées mais pas encore traitées. La page se rafraîchit toute seule toutes les 30 secondes.

**Panneau Worker** : état, hôte et version, heure de démarrage, intervalle de passage, dernier cycle (heure, nombre de contrôles, durée), dernière erreur, dernière purge.

**Panneau Application et données** : version de l'application, puis le nombre de comptes MSP, d'utilisateurs, d'organisations, de domaines surveillés, de contrôles enregistrés (SSL, DNS, nom de domaine) et d'alertes. La carte Migrations indique aussi la taille de la base.

**Actions sur le Worker** : le Worker prend un ordre en compte en 10 secondes au plus.

| Bouton | Effet |
|---|---|
| **Lancer un cycle maintenant** | Contrôle immédiatement tous les domaines échus, sans attendre le prochain passage |
| **Mettre en pause** / **Reprendre la surveillance** | Suspend ou reprend les cycles de contrôle (le signe de vie continue) |
| **Purger l'historique maintenant** | Applique la rétention tout de suite |
| **Redémarrer le Worker** | Arrête le processus du Worker |

**Redémarrer le Worker** ne fait que l'arrêter. Il repart seul s'il est géré par un service qui redémarre les processus arrêtés : systemd avec `Restart=always` ou service Windows avec une action de reprise (voir [deployment.md](deployment.md)). Avec `dotnet run`, il faut le relancer à la main.

**Diagnostic des modules** (**Lancer le diagnostic**) : teste la base de données, la résolution DNS, la connexion TLS sortante et l'accès au registre RDAP en interrogeant `iana.org`, et affiche le résultat de chaque module. À utiliser en premier quand tous les contrôles échouent.

---

## 7. Réglages techniques

Section `Monitoring` de la configuration du Worker (variable d'environnement `Monitoring__<Clé>`). Le Web lit `CheckTimeout`, `RdapBootstrapUrl`, `RdapBaseUrl` et `AllowPrivateAddresses` pour les vérifications immédiates.

| Clé | Défaut | Rôle |
|---|---|---|
| `PollInterval` | `00:00:15` | Fréquence de recherche des domaines à contrôler et des vérifications demandées |
| `HeartbeatInterval` | `00:00:10` | Signe de vie du Worker, y compris pendant un cycle ; délai de prise en compte des ordres de la console |
| `CheckTimeout` | `00:00:15` | Délai maximum d'un contrôle |
| `MaxParallelChecks` | `8` | Nombre de contrôles simultanés |
| `RdapBootstrapUrl` | `https://data.iana.org/rdap/dns.json` | Liste IANA des serveurs RDAP par extension (cache 24 h) |
| `RdapBaseUrl` | `https://rdap.org/domain/` | Serveur RDAP de repli si le registre de l'extension ne répond pas |
| `RetentionPeriod` | `90.00:00:00` | Durée de conservation de l'historique (`00:00:00` = illimitée) |
| `AllowPrivateAddresses` | `false` | Désactive la garde anti-SSRF : tests et laboratoire uniquement |

Section `Registration` du Web : `Registration__Enabled=false` désactive l'inscription publique (la page répond 404).

---

## 8. Tester avec des domaines de démonstration

Le site [badssl.com](https://badssl.com) publie volontairement des serveurs HTTPS aux certificats défectueux. Ils servent à vérifier que chaque statut et chaque alerte s'affiche correctement. Le Web et le Worker doivent avoir accès à Internet.

### 8.1. Procédure

1. Créer une organisation de test (ex. « Démo »).
2. Ajouter chacun des domaines du tableau ci-dessous avec le port **443** (**Domaines → Nouveau domaine**).
3. Dans la liste des domaines, cliquer sur **Tout vérifier maintenant**.
4. Attendre quelques secondes, puis recharger la liste, l'accueil et la page **Alertes**.
5. Comparer avec les résultats attendus.

### 8.2. Domaines à ajouter

| Nom d'hôte | Situation simulée | Résultat SSL attendu | Alerte attendue |
|---|---|---|---|
| `badssl.com` | Certificat valide (référence) | **Valide** | Aucune alerte SSL |
| `expired.badssl.com` | Certificat expiré | **Expiré** | Expiration du certificat (Critique) et certificat invalide (Critique) |
| `wrong.host.badssl.com` | Certificat émis pour un autre nom d'hôte | **Invalide** (nom d'hôte non couvert) | Certificat invalide (Critique) |
| `self-signed.badssl.com` | Certificat auto-signé | **Invalide** (chaîne non fiable) | Certificat invalide (Critique) |
| `untrusted-root.badssl.com` | Autorité de certification racine inconnue | **Invalide** (chaîne non fiable) | Certificat invalide (Critique) |
| `unknown.nothere.no` | Domaine inexistant : hôte injoignable | **Injoignable** | Échecs répétés (Avertissement) après 3 contrôles consécutifs |

### 8.3. Ce que l'on observe pour chaque contrôle

- **DNS** : les cinq domaines `badssl.com` affichent leurs enregistrements `A` (et `AAAA` selon le cas). Pour `unknown.nothere.no`, le DNS répond « domaine inexistant » : le contrôle réussit avec **0 enregistrement**, c'est normal.
- **Nom de domaine (RDAP)** : les cinq domaines `badssl.com` partagent le même domaine enregistré (`badssl.com`) : une seule interrogation RDAP, avec le registrar et la date d'expiration. Pour `unknown.nothere.no`, le contrôle est en **échec** (« Le registre RDAP… ne connaît pas nothere.no ») : un message d'erreur clair remplace les dates.
- **Injoignable** : le SSL de `unknown.nothere.no` échoue avec un message d'erreur sur la page du domaine. L'alerte « Échecs répétés » n'apparaît qu'au troisième échec consécutif : cliquer trois fois sur **Tout vérifier** sur la page du domaine.

### 8.4. Tester l'automatisme du Worker

1. Ajouter un nouveau domaine (par exemple `sha256.badssl.com`) sans cliquer sur un bouton de vérification : le Worker le contrôle de lui-même à son prochain passage (15 secondes au plus) puisqu'il n'a jamais été vérifié.
2. Arrêter le Worker : la bannière **Surveillance automatique inactive** apparaît en 30 secondes au moins, 45 au plus. Le relancer : elle disparaît seule.
3. Dans **Serveur**, lancer le diagnostic, un cycle, une mise en pause puis une reprise, et observer la bannière.

### 8.5. Tester un domaine interne ou un domaine à vous

Un nom d'hôte qui se résout vers une adresse privée (`192.168.x.x`, `10.x.x.x`, `127.0.0.1`…) est refusé par la garde anti-SSRF et apparaît **Injoignable** avec le message « adresse privée ou réservée ». Pour surveiller des services internes ou tester avec un serveur local, définir `Monitoring__AllowPrivateAddresses=true` pour le Web et le Worker, puis les redémarrer. Cette option est réservée au laboratoire.

---

## 9. Dépannage

| Symptôme | Cause probable | Action |
|---|---|---|
| Bannière « Surveillance automatique inactive » | Le Worker n'est pas lancé, ou il utilise une autre base que le Web | Lancer le Worker ; vérifier que `ConnectionStrings__CertSight` est identique pour les deux |
| Bannière « Dernier cycle en échec » | Base de données indisponible ou erreur répétée | Ouvrir **Serveur**, lancer le diagnostic, lire le message de la dernière erreur |
| Le statut d'un domaine reste « Non vérifié » | Contrôle désactivé dans les paramètres, domaine désactivé ou Worker arrêté | Vérifier les paramètres, puis cliquer sur **Tout vérifier** |
| Tout est « Injoignable » | Pas d'accès Internet sortant, pare-feu ou DNS | Lancer le diagnostic de la console serveur |
| Un domaine interne est « Injoignable » (adresse privée) | Garde anti-SSRF | Voir §8.5 |
| Contrôle du nom de domaine en échec : limite de requêtes | Le serveur RDAP limite le débit | Réessayer plus tard ; le Worker ne l'interroge qu'une fois par 24 h |
| Pas de date d'expiration du nom de domaine | Certains registres (par ex. `.ch` et `.li`) ne la publient pas par RDAP | Comportement attendu |
| « Redémarrer le Worker » l'arrête sans le relancer | Il n'est pas géré par un service | Le relancer à la main ou l'installer en service (voir [deployment.md](deployment.md)) |
| Le menu **Serveur** n'apparaît pas | Le compte n'est pas administrateur du premier compte MSP | Se connecter avec l'administrateur du compte propriétaire |

---

## 10. Limites connues

- Les notifications par e-mail (SMTP) ne sont pas encore livrées : les alertes sont consultables dans l'interface (voir [ROADMAP.md](ROADMAP.md), Sprint 05).
- La révocation des certificats (CRL, OCSP) n'est pas vérifiée : un certificat révoqué mais valide par ailleurs (par exemple `revoked.badssl.com`) n'est pas détecté.
- Le Worker planifie à partir du dernier résultat de chaque domaine : une seule instance du Worker par base est prise en charge.
- Le Worker ne redémarre pas lui-même : le redémarrage repose sur le gestionnaire de services.
