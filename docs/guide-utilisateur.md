# Guide utilisateur — CertSight

Ce guide explique comment utiliser CertSight au quotidien : surveiller SSL/TLS, DNS et nom de domaine, lire les alertes et gérer les comptes depuis le Web. L'administration technique du serveur Windows se fait uniquement dans l'application locale **CertSight Serveur**. Pour installer et vérifier l'application pas à pas, suivre [tester.md](tester.md) ; pour les réglages du Worker, voir [deployment.md §8](deployment.md#8-référence-de-configuration).

- [1. Principe de fonctionnement](#1-principe-de-fonctionnement)
- [2. Piloter la surveillance](#2-piloter-la-surveillance)
- [3. Alertes](#3-alertes)
- [4. Gestion des comptes](#4-gestion-des-comptes)
- [5. Console serveur](#5-console-serveur)
- [6. Dépannage](#6-dépannage)
- [7. Limites connues](#7-limites-connues)

---

## 1. Principe de fonctionnement

Deux processus partagent la même base PostgreSQL :

| Processus | Rôle |
|---|---|
| **CertSight.Web** | Interface : gestion des organisations, domaines et utilisateurs, affichage des résultats, déclenchement de vérifications immédiates |
| **CertSight.Worker** | Surveillance automatique : contrôle les domaines à échéance, calcule les alertes, applique les ordres de l'application locale |
| **CertSight Serveur** | Application Windows locale élevée : services, configuration technique, réseau, HTTPS et journaux |

Pour chaque domaine actif, trois types de contrôle existent :

| Contrôle | Ce qui est vérifié | Cadence |
|---|---|---|
| **SSL/TLS** | Connexion au nom d'hôte et au port du domaine : sujet, émetteur, dates de validité, empreinte SHA-256, noms alternatifs, chaîne de certification, correspondance avec le nom d'hôte | Intervalle du compte (6 h par défaut) |
| **DNS** | Enregistrements `A`, `AAAA`, `CNAME`, `MX` et `NS` du nom d'hôte, interrogés en parallèle ; comparaison avec le contrôle précédent | Intervalle du compte (6 h par défaut) |
| **Nom de domaine** | Registrar, création, date d'expiration et statuts du domaine enregistré (RDAP) | Intervalle du compte, mais au plus une fois par 24 h |

Le **domaine enregistré** (ex. `client.ch`) est déduit du nom d'hôte (ex. `www.client.ch`) avec la Public Suffix List. Le contrôle RDAP porte sur ce domaine, le contrôle SSL et DNS sur le nom d'hôte. Plusieurs sous-domaines d'un même domaine partagent donc le même résultat RDAP (mis en cache 10 minutes).

Le fonctionnement détaillé du Worker est décrit dans [architecture.md §6](architecture.md#6-moteur-de-supervision). En bref, il passe en revue les domaines toutes les 15 secondes (`PollInterval`) et ne lance que les contrôles arrivés à échéance, jusqu'à 8 à la fois. Chaque contrôle a un délai maximum (15 secondes par défaut, `CheckTimeout`) : un domaine lent ou injoignable ne retarde pas les autres. Un échec est enregistré comme résultat « échec » avec son message d'erreur.

Tous les contrôles sortants passent par la garde anti-SSRF (voir [security.md](security.md#3-sécurité-des-contrôles-réseau)) : un nom d'hôte qui se résout vers une adresse privée ou réservée est refusé.

---

## 2. Piloter la surveillance

### 2.1. Paramètres du compte

Menu **Paramètres** (administrateur MSP). Les réglages s'appliquent à tous les domaines du compte :

| Réglage | Valeurs | Défaut |
|---|---|---|
| Intervalle entre deux contrôles | 15 minutes à 7 jours | 6 heures |
| Surveiller les certificats SSL/TLS | activé / désactivé | activé |
| Surveiller le DNS | activé / désactivé | activé |
| Surveiller l'enregistrement du nom de domaine (RDAP) | activé / désactivé | activé |
| Notifications d'alerte par e-mail | activées / désactivées | activées |
| Purge automatique de l'historique | configuration du serveur / durée personnalisée / désactivée | configuration du serveur |

La même page permet de **renommer le compte MSP** et de lancer **Tout vérifier maintenant**.

Si les notifications d'alerte sont désactivées, les nouvelles alertes ne produisent pas d'e-mail et les messages déjà en attente sont suspendus jusqu'à réactivation ; un envoi déjà commencé peut se terminer. Les e-mails de test restent disponibles. La rétention peut être désactivée ou réglée en jours pour le compte ; la dernière mesure de chaque type reste conservée.

Dans **Notifications → Configurer le serveur SMTP**, renseigner le serveur, son port (habituellement 587 avec STARTTLS, 465 avec TLS dès la connexion, ou 25 sans chiffrement pour des usages contrôlés comme des tests locaux), le mode de chiffrement, l'adresse et, si souhaité, le nom affiché de l'expéditeur (« CertSight » par défaut), puis les identifiants si nécessaire. Un mot de passe vide conserve le secret déjà enregistré ; effacer l'identifiant le supprime. Enregistrer relance aussitôt les messages en échec.

Saisir une adresse de test, cliquer sur **Envoyer un e-mail de test**, puis actualiser la page. Un test au plus par minute est accepté. L'envoi nécessite un Worker actif et non mis en pause.

La section **Derniers envois** liste les 20 derniers messages (tests et alertes) : en attente, envoyé, en échec avec la cause et l'heure de la prochaine tentative, ou abandonné. Un message est abandonné après 10 tentatives (environ quatre heures) ou dès que le serveur refuse définitivement le destinataire ; **Réessayer maintenant** relance tous les messages en échec ou abandonnés. **Supprimer la configuration** efface les paramètres et le mot de passe : les alertes ne produisent alors plus d'e-mail.

Dans **Organisations → Destinataires**, l'administrateur définit les adresses de chaque organisation. Un message est mis en file à l'ouverture ou à l'escalade d'une alerte, pas à chaque contrôle. Les envois en échec sont réessayés automatiquement ; un doublon reste possible après une panne survenant juste après l'acceptation par le serveur SMTP.

### 2.2. Vérifications immédiates

| Où | Bouton | Effet |
|---|---|---|
| Page d'un domaine | **Tout vérifier** | Exécute les trois contrôles activés tout de suite |
| Page d'un domaine | **Vérifier le SSL/TLS**, **Vérifier le DNS**, **Vérifier le nom de domaine** | Exécute un seul contrôle |
| Liste des domaines ou Paramètres | **Tout vérifier maintenant** | Contrôle immédiatement jusqu'à 20 domaines actifs du compte ; les suivants sont mis en file et traités par le Worker à son prochain passage |

Un domaine peut être désactivé (modification du domaine) : il n'est plus contrôlé, mais son historique est conservé.

Dans **Accueil**, **Domaines** ou **Alertes**, choisir une organisation puis **Afficher**, ou **Toutes les organisations** pour retrouver la vue globale du compte. Les utilisateurs clients ne voient que leurs organisations. Sur la liste filtrée des domaines, **Vérifier cette organisation** ne contrôle que ses domaines. Cliquer sur un en-tête de tableau pour trier dans l'ordre croissant, puis à nouveau pour inverser l'ordre.

Dans **Organisations**, l'administrateur peut renseigner la raison sociale, l'identifiant légal, le contact, le site web, l'adresse et des notes. Cliquer sur le nom d'une organisation pour consulter sa fiche ; ces informations sont visibles par les utilisateurs ayant accès à cette organisation.

### 2.3. Bannière d'état du Worker

La bannière affichée sur l'accueil, la liste des domaines et les paramètres reflète l'état réel du Worker et se met à jour seule toutes les 15 secondes, sans recharger la page.

| Bannière | Signification | Disparaît quand |
|---|---|---|
| Rien (pastille verte **Worker actif** avec l'heure du dernier passage sur la page Paramètres) | Le Worker a donné signe de vie récemment et son dernier cycle a réussi | — |
| **Surveillance automatique inactive** | Le Worker n'a jamais démarré, ou n'a plus donné signe de vie depuis 3 battements (30 secondes au minimum) | Le Worker est relancé |
| **Surveillance en pause** | Un administrateur du serveur l'a suspendue | La surveillance est reprise |
| **Le dernier cycle du Worker a échoué** (alerte rouge avec le message d'erreur) | Le Worker tourne mais son dernier cycle a échoué (base indisponible, par exemple) | Un cycle réussit |

Le Worker écrit un signe de vie toutes les 10 secondes (`HeartbeatInterval`), y compris pendant un cycle long : un cycle lent ne déclenche donc pas de fausse alerte.

### 2.4. Statuts SSL

| Statut | Cause |
|---|---|
| **Valide** | Certificat de confiance, nom d'hôte couvert, expiration dans plus de 30 jours |
| **Expire sous 30 j / 14 j / 7 j** | Seuils d'avertissement |
| **Expiré** | La date de fin de validité est dépassée |
| **Invalide** | Chaîne de certification non fiable (auto-signé, racine inconnue…) ou nom d'hôte non couvert |
| **Injoignable** | Aucun certificat obtenu : nom introuvable, connexion refusée, délai dépassé, adresse refusée par la garde anti-SSRF |
| **Non vérifié** | Aucun contrôle effectué pour l'instant |

---

## 3. Alertes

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

**Rétention.** Chaque heure, le Worker applique la durée choisie dans **Paramètres** ou, à défaut, `RetentionPeriod` (90 jours par défaut ; `00:00:00` désactive la purge). Le dernier résultat de chaque domaine est toujours conservé.

**Destinataires.** Un administrateur MSP peut définir jusqu'à 50 adresses par organisation dans **Organisations → Destinataires**, une adresse par ligne.

---

## 4. Gestion des comptes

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

## 5. Console serveur

Le menu Web **État du service** (`/admin/server`) est réservé aux administrateurs du **plus ancien compte MSP** (le propriétaire de l'installation). Il affiche uniquement l'état du Worker, la durée de son dernier cycle, la latence PostgreSQL et la mémoire du Web. La page se rafraîchit automatiquement toutes les 30 secondes.

**Diagnostic des modules** (**Lancer le diagnostic**) : teste la base de données, la résolution DNS, TLS et RDAP avec `iana.org`, sans modifier le serveur. Les paramètres métier, les utilisateurs, les organisations, SMTP et l'inscription au service restent dans le Web. L'inscription est réservée au compte propriétaire dans **Paramètres**.

Pour l'administration technique, lancer le raccourci de bureau **CertSight Serveur**, ou `server\CertSight-Serveur.exe`, directement sur le serveur Windows. Accepter l'élévation administrateur Windows. Aucune connexion MSP n'est demandée ; aucun accès distant d'administration n'est ouvert.

| Rubrique locale | Usage |
|---|---|
| **Tableau de bord** | Suivre en temps réel les services, leur processeur et leur mémoire, l'activité du Worker, la latence PostgreSQL et le volume de données |
| **Services** | Démarrer/arrêter le serveur ou redémarrer séparément le Web et le Worker |
| **Worker** | Demander un cycle, mettre en pause, reprendre ou purger l'historique selon les règles de rétention |
| **Réseau** | Consulter, bloquer ou autoriser les adresses privées ; l'activation exige une confirmation de risque |
| **HTTPS** | Consulter, renouveler et exporter le certificat public local ; arrêter le Web avant le renouvellement, puis le redémarrer |
| **Configuration** | Modifier les paramètres techniques des services et les adresses d'écoute du Web, services arrêtés |
| **Journaux** | Lire le résultat des actions et ouvrir les journaux Windows Application |

Fermer la fenêtre locale ne stoppe pas les services. Le Worker doit être démarré pour appliquer les ordres stockés en base (environ 10 secondes). Une pause suspend les contrôles périodiques, mais pas les vérifications manuelles métier.

La procédure complète et les sauvegardes figurent dans [deployment.md §4.6](deployment.md#46-installeur). Sous Linux, utiliser les commandes locales de déploiement et systemd ; le navigateur n'offre pas de commandes système.

---

## 6. Dépannage

| Symptôme | Cause probable | Action |
|---|---|---|
| Bannière « Surveillance automatique inactive » | Le Worker n'est pas lancé, ou il utilise une autre base que le Web | Lancer le Worker ; vérifier que `ConnectionStrings__CertSight` est identique pour les deux |
| Bannière « Dernier cycle en échec » | Base de données indisponible ou erreur répétée | Lancer le diagnostic dans **État du service**, puis consulter les détails dans l'application locale |
| Le statut d'un domaine reste « Non vérifié » | Contrôle désactivé dans les paramètres, domaine désactivé ou Worker arrêté | Vérifier les paramètres, puis cliquer sur **Tout vérifier** |
| Tout est « Injoignable » | Pas d'accès Internet sortant, pare-feu ou DNS | Lancer le diagnostic dans **État du service** |
| Un domaine interne est « Injoignable » (adresse privée) | Garde anti-SSRF | Voir [tester.md §7](tester.md#7-tester-un-domaine-interne) |
| Contrôle du nom de domaine en échec : limite de requêtes | Le serveur RDAP limite le débit | Réessayer plus tard ; le Worker ne l'interroge qu'une fois par 24 h |
| Pas de date d'expiration du nom de domaine | Certains registres (par ex. `.ch` et `.li`) ne la publient pas par RDAP | Comportement attendu |
| E-mail de test en attente ou en échec | Worker arrêté, serveur SMTP inaccessible, certificat non reconnu ou paramètres incorrects | Lire la cause affichée dans **Derniers envois** ; vérifier le Worker, le réseau et les paramètres SMTP, puis enregistrer les paramètres ou cliquer sur **Réessayer maintenant** |
| Cause « mot de passe illisible par le Worker » | Le Worker n'utilise pas le même dossier de clés Data Protection que le Web | Configurer le même `DataProtection:KeysPath` dans les deux services, redémarrer, puis enregistrer à nouveau le mot de passe |
| Enregistrement SMTP refusé : dossier de clés Data Protection non configuré | `DataProtection:KeysPath` absent de la configuration du Web | Configurer le même chemin absolu dans le Web et le Worker, protéger le dossier puis redémarrer les deux ; [production §8](deployment.md#8-référence-de-configuration), [développement §2.3](development.md#23-configurer-la-chaîne-de-connexion-et-les-clés-partagées) |
| **CertSight-Serveur.exe** ne trouve pas les services | Web et Worker ne sont pas installés en services Windows | Relancer l'installeur ou `install-services.ps1` (voir [deployment.md §4.4](deployment.md#44-services)) |
| Le menu **État du service** n'apparaît pas | Le compte n'est pas administrateur du premier compte MSP | Se connecter avec l'administrateur du compte propriétaire |

---

## 7. Limites connues

- Les notifications sont livrées au moins une fois : une panne après acceptation SMTP peut produire un doublon ; les messages en attente sont conservés jusqu'à leur envoi, leur abandon (purgé ensuite par la rétention) ou la suppression de leur organisation.
- La révocation des certificats (CRL, OCSP) n'est pas vérifiée : un certificat révoqué mais valide par ailleurs (par exemple `revoked.badssl.com`) n'est pas détecté.
- Avec plusieurs Workers, la console affiche leur dernier état partagé et non un état détaillé par instance. Une vérification manuelle peut coïncider avec un contrôle automatique.
- Le Worker ne redémarre pas lui-même : le redémarrage repose sur le gestionnaire de services.
