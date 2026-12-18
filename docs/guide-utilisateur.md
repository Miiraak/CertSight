# Guide utilisateur — CertSight

Ce guide explique comment utiliser CertSight au quotidien : surveiller SSL/TLS, DNS et nom de domaine, lire les alertes, gérer les comptes et administrer le serveur depuis le Web. Pour installer l'application, suivre [deployment.md](deployment.md) ; pour vérifier les contrôles, voir [tester.md](tester.md).

- [1. Principe de fonctionnement](#1-principe-de-fonctionnement)
- [2. Piloter la surveillance](#2-piloter-la-surveillance)
- [3. Alertes](#3-alertes)
- [4. Gestion des comptes](#4-gestion-des-comptes)
- [5. Administration du serveur](#5-administration-du-serveur)
- [6. Dépannage](#6-dépannage)
- [7. Limites connues](#7-limites-connues)

---

## 1. Principe de fonctionnement

Deux processus partagent la même base PostgreSQL :

| Processus | Rôle |
|---|---|
| **CertSight.Web** | Interface : gestion des organisations, domaines et utilisateurs, affichage des résultats, déclenchement de vérifications immédiates |
| **CertSight.Worker** | Surveillance automatique : contrôle les domaines à échéance, calcule les alertes et traite les ordres Web |
| **PostgreSQL** | Stockage partagé des domaines, résultats, paramètres et ordres du Worker |

Pour chaque domaine actif, quatre types de contrôle existent :

| Contrôle | Ce qui est vérifié | Cadence |
|---|---|---|
| **SSL/TLS** | Connexion au nom d'hôte et au port du domaine : sujet, émetteur, dates de validité, empreinte SHA-256, noms alternatifs, chaîne de certification, correspondance avec le nom d'hôte | Intervalle du compte (6 h par défaut) |
| **DNS** | Enregistrements `A`, `AAAA`, `CNAME`, `MX`, `NS`, `TXT` et `CAA` du nom d'hôte, `SOA` et `DS` de la zone, interrogés en parallèle ; comparaison avec le contrôle précédent | Intervalle du compte (6 h par défaut) |
| **Nom de domaine** | Registrar, création, date d'expiration, statuts et serveurs de noms du domaine enregistré (RDAP, ou WHOIS en option) | Intervalle du compte, mais au plus une fois par 24 h |
| **Site web** (désactivé par défaut) | Code HTTP, temps de réponse, redirections, redirection HTTP vers HTTPS, en-têtes de sécurité et contenu attendu de la page | Intervalle du compte (6 h par défaut) |

Le **domaine enregistré** (ex. `client.ch`) est déduit du nom d'hôte (ex. `www.client.ch`) avec la Public Suffix List. Le contrôle du nom de domaine porte sur ce domaine ; les contrôles SSL/TLS, DNS et site web portent sur le nom d'hôte. Plusieurs sous-domaines d'un même domaine partagent donc le même résultat RDAP : un contrôle réutilise pendant une heure le résultat d'un autre domaine du compte ayant le même domaine enregistré.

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
| Surveiller le site web | activé / désactivé | désactivé |
| Surveiller l'enregistrement du nom de domaine (RDAP) | activé / désactivé | activé |
| Contrôler le certificat sur toutes les adresses IPv4 et IPv6 du nom | activé / désactivé | désactivé |
| Détecter les protocoles obsolètes TLS 1.0 et TLS 1.1 encore acceptés | activé / désactivé | désactivé |
| Interroger directement les serveurs DNS faisant autorité | activé / désactivé | désactivé |
| Interroger WHOIS (port 43) pour les extensions sans service RDAP | activé / désactivé | désactivé |
| Seuils d'alerte d'expiration : information / avertissement / critique | 1 à 365 jours, critique < avertissement < information | 30 / 14 / 7 jours |
| Échecs consécutifs avant une alerte | 1 à 20 | 3 |
| Notifications d'alerte par e-mail | activées / désactivées | activées |
| Purge automatique de l'historique | configuration du serveur / durée personnalisée / désactivée | configuration du serveur |

Les analyses optionnelles ouvrent des connexions supplémentaires vers les serveurs contrôlés ; elles sont donc désactivées par défaut. Dans **Domaines → Modifier → Analyses**, un domaine peut :

- les exclure ;
- choisir l'ouverture de la session TLS : TLS direct (HTTPS, SMTPS, IMAPS…) ou SMTP avec STARTTLS pour un serveur de messagerie sur le port 25 ou 587 ;
- indiquer jusqu'à 10 sélecteurs DKIM à vérifier (par exemple `selector1, google`) ;
- ignorer les changements d'adresses A et AAAA, utile derrière un CDN ou un répartiteur de charge ;
- fixer son propre nombre d'échecs consécutifs avant une alerte (1 à 20 ; vide : seuil du compte), par exemple pour un serveur instable ;
- pour le site web : choisir le chemin contrôlé (`/` par défaut, par ex. `/sante`), un contenu attendu dans la page, ou exclure le domaine. Le site web n'est contrôlé que pour un domaine en TLS direct sur le port 443 ou 8443 : un serveur de messagerie ou un autre service (IMAPS, LDAPS…) n'en a pas. Les alertes du site se ferment dès que le contrôle ne s'applique plus.

La même page permet de **renommer le compte MSP** et de lancer **Tout vérifier maintenant**.

Si les notifications d'alerte sont désactivées, les nouvelles alertes ne produisent pas d'e-mail et les messages déjà en attente sont suspendus jusqu'à réactivation ; un envoi déjà commencé peut se terminer. Les e-mails de test restent disponibles. La rétention peut être désactivée ou réglée en jours pour le compte ; la dernière mesure de chaque type reste conservée.

Dans **Notifications → Configurer le serveur SMTP**, renseigner le serveur, son port (habituellement 587 avec STARTTLS, 465 avec TLS dès la connexion, ou 25 sans chiffrement pour des usages contrôlés comme des tests locaux), le mode de chiffrement, l'adresse et, si souhaité, le nom affiché de l'expéditeur (« CertSight » par défaut), puis les identifiants si nécessaire. Un mot de passe vide conserve le secret déjà enregistré ; effacer l'identifiant le supprime. Enregistrer relance aussitôt les messages en échec.

Saisir une adresse de test, cliquer sur **Envoyer un e-mail de test**, puis actualiser la page. Un test au plus par minute est accepté. L'envoi nécessite un Worker actif et non mis en pause.

La section **Derniers envois** liste les 20 derniers messages (tests et alertes) : en attente, envoyé, en échec avec la cause et l'heure de la prochaine tentative, ou abandonné. Un message est abandonné après 10 tentatives (environ quatre heures) ou dès que le serveur refuse définitivement le destinataire ; **Réessayer maintenant** relance tous les messages en échec ou abandonnés. **Supprimer la configuration** efface les paramètres et le mot de passe : les alertes ne produisent alors plus d'e-mail.

Dans **Organisations → Destinataires**, l'administrateur définit les adresses de chaque organisation. Un message est mis en file à l'ouverture ou à l'escalade d'une alerte, pas à chaque contrôle. Les envois en échec sont réessayés automatiquement ; un doublon reste possible après une panne survenant juste après l'acceptation par le serveur SMTP.

### 2.2. Vérifications immédiates

| Où | Bouton | Effet |
|---|---|---|
| Page d'un domaine | **Tout vérifier** | Exécute tout de suite les contrôles activés |
| Page d'un domaine | **Vérifier le SSL/TLS**, **Vérifier le DNS**, **Vérifier le nom de domaine**, **Vérifier le site web** | Exécute un seul contrôle |
| Liste des domaines ou Paramètres | **Tout vérifier maintenant** | Contrôle immédiatement jusqu'à 20 domaines actifs du compte ; les suivants sont mis en file et traités par le Worker à son prochain passage |

Un domaine peut être désactivé (modification du domaine) : il n'est plus contrôlé, mais son historique est conservé.

Dans **Accueil**, **Domaines** ou **Alertes**, choisir une organisation puis **Afficher**, ou **Toutes les organisations** pour retrouver la vue globale du compte. Les utilisateurs clients ne voient que leurs organisations. Dans **Domaines**, rechercher un nom d'hôte ou une organisation, filtrer la surveillance ou l'échéance du certificat, puis choisir **Trier par** et cliquer sur **Afficher**. Le tri porte sur tous les résultats, pas seulement sur la page visible. **Domaines** et **Alertes** affichent 25 résultats par page et conservent les filtres lors de la navigation. **Vérifier cette organisation** contrôle tous ses domaines actifs, indépendamment des autres filtres.

Cliquer sur **Exporter les domaines (CSV)** ou **Exporter les alertes (CSV)** pour télécharger les données de l'organisation sélectionnée, ou de toutes les organisations accessibles si aucune n'est sélectionnée. L'export inclut toutes les pages et ne tient pas compte des autres filtres.

Pour ajouter plusieurs domaines, sélectionner **Domaines → Importer**. Coller jusqu'à 100 lignes sans en-tête, par exemple `www.client.ch;Client A` et `api.client.ch:8443;Client A`. Utiliser le nom exact de l'organisation et omettre le port pour utiliser 443. Cliquer sur **Vérifier les lignes**, corriger les erreurs signalées puis confirmer l'import. Rien n'est ajouté si une ligne est invalide ou en double.

Dans la liste, cocher les domaines de la page et choisir **Activer**, **Suspendre**, **Vérifier maintenant** ou **Supprimer**. La vérification des domaines actifs est mise en file pour le Worker. La suppression exige une confirmation et efface aussi l'historique associé.

Dans **Organisations**, l'administrateur peut renseigner la raison sociale, l'identifiant légal, le contact, le site web, l'adresse et des notes. Cliquer sur le nom d'une organisation pour consulter sa fiche ; ces informations sont visibles par les utilisateurs ayant accès à cette organisation.

### 2.3. Bannière d'état du Worker

La bannière affichée sur l'accueil, la liste des domaines et les paramètres reflète l'état réel du Worker et se met à jour seule toutes les 15 secondes, sans recharger la page.

| Bannière | Signification | Disparaît quand |
|---|---|---|
| Rien (pastille verte **Worker actif** avec l'heure du dernier passage sur la page Paramètres) | Le Worker a donné signe de vie récemment et son dernier cycle a réussi | — |
| **Surveillance automatique inactive** | Le Worker n'a jamais démarré, ou n'a plus donné signe de vie depuis 3 battements (30 secondes au minimum) | Le Worker est relancé |
| **Surveillance en pause** | L'administrateur du compte propriétaire l'a suspendue dans **Serveur** | La surveillance est reprise |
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

Les badges de statut et le tableau de bord gardent les paliers fixes de 30, 14 et 7 jours ; les seuils du compte ne changent que les alertes.

### 2.5. Note globale et évolution

Chaque domaine reçoit une **note de A à F**, affichée dans la liste des domaines, sur sa page et en répartition sur l'accueil. Elle part de 100 points, retire des points pour chaque problème relevé dans les derniers résultats, puis donne A à partir de 90, B à partir de 80, C à partir de 70, D à partir de 60, E à partir de 50 et F en dessous :

| Domaine | Points retirés |
|---|---|
| Certificat | Injoignable 40, invalide 50, expiré 60, expiration sous 7 / 14 / 30 jours 30 / 15 / 5, configuration TLS faible 10 par point (30 au plus), intermédiaire expirant avant le certificat 10, adresses incohérentes 10 |
| DNS | Illisible 20, CNAME pendant 40, DNSSEC rompu 30, messagerie 5 par point (15 au plus), CAA incompatible 10, délégation incohérente 10 |
| Nom de domaine | Statut critique 50, expiré 60, expiration sous 7 / 14 / 30 jours 30 / 15 / 5, verrou de transfert absent 5 |
| Site web | Indisponible 30, en-tête ou redirection à améliorer 3 par point (15 au plus), contenu attendu absent 10 |

Un certificat ou un nom de domaine expiré, un statut critique du nom ou un CNAME pendant donne **F** quel que soit le score. Un résultat du site web de plus de 7 jours est ignoré. La page du domaine détaille les points retirés.

La section **Évolution** de la page d'un domaine trace, sur les 20 derniers contrôles, les jours restants avant l'expiration du certificat, le temps de réponse du site web et le nombre de changements DNS détectés.

La section **Analyse DNS** du détail d'un domaine affiche les types non lus lors du dernier contrôle, la série SOA, l'état DNSSEC, la politique CAA et sa compatibilité avec l'autorité du certificat. Elle affiche aussi les enregistrements SPF, DMARC, DKIM, MTA-STS et TLS-RPT du domaine enregistré, et, si l'analyse est active, la série SOA de chaque serveur faisant autorité.

La section **Enregistrement du nom de domaine** indique la source (RDAP ou WHOIS), le bureau d'enregistrement, les dates, les statuts, le verrou de transfert et les serveurs de noms déclarés. Un badge « Modifié » signale un changement depuis le contrôle précédent ; un statut critique est affiché en rouge.

La section **Site web** affiche le code et le temps de réponse, l'adresse finale, les redirections suivies, la redirection HTTP vers HTTPS, la présence du contenu attendu et les en-têtes de sécurité, avec les points à améliorer.

La section **Analyse TLS** du détail d'un domaine indique le protocole et la suite négociés, les protocoles obsolètes encore acceptés (si l'analyse est active), la clé, la signature, la présence de preuves Certificate Transparency (SCT) et la chaîne de certification. L'intermédiaire qui expire avant le certificat est surligné. Si toutes les adresses sont contrôlées, le tableau **Adresses contrôlées** signale celles qui échouent ou présentent un autre certificat.

---

## 3. Alertes

Menu **Alertes**, tuile et tableau de l'accueil. Après chaque contrôle, les alertes sont recalculées à partir des derniers résultats :

- Il existe **au plus une alerte non résolue par domaine et par type**.
- Une alerte **monte en gravité** si la situation s'aggrave (une alerte « prise en charge » est alors rouverte).
- Elle **se résout toute seule** quand la condition disparaît.
- Les administrateurs et opérateurs MSP peuvent la **prendre en charge** ou la **résoudre** ; les utilisateurs clients la consultent seulement.

| Type | Déclencheur | Gravité |
|---|---|---|
| Expiration du certificat | Dans 30 / 14 / 7 jours (seuils du compte), ou expiré | Information / Avertissement / Critique |
| Certificat invalide | Chaîne non fiable ou nom d'hôte non couvert | Critique |
| Certificat modifié | L'empreinte diffère du contrôle précédent | Information |
| Modification DNS | Les enregistrements diffèrent du contrôle précédent | Information |
| Expiration du nom de domaine | Dans 30 / 14 / 7 jours (seuils du compte), ou expiré | Information / Avertissement / Critique |
| Échecs répétés | 3 contrôles SSL ou 3 contrôles DNS consécutifs en échec (seuil du compte ou du domaine) | Avertissement |
| Configuration TLS faible | Protocole TLS 1.0/1.1 négocié ou encore accepté, clé RSA de moins de 2048 bits ou ECDSA de moins de 256 bits, signature SHA-1 ou MD5 (certificat ou intermédiaire), certificat de confiance sans SCT | Avertissement |
| Intermédiaire expirant avant le certificat | Un certificat intermédiaire expire avant le certificat du serveur | Avertissement, Critique sous le seuil critique |
| Autorité émettrice changée | Le certificat renouvelé provient d'une autre autorité (organisation de l'émetteur différente) | Avertissement |
| Adresses incohérentes | Avec le contrôle de toutes les adresses, une adresse échoue ou présente un autre certificat | Avertissement |
| Sécurité de la messagerie | Domaine qui reçoit du courrier sans SPF ou DMARC, SPF invalide, « +all » ou plus de 10 requêtes, DMARC `p=none`, sélecteur DKIM introuvable, révoqué ou de moins de 1024 bits, MTA-STS ou TLS-RPT invalide | Avertissement |
| Politique CAA incompatible | La politique CAA n'autorise pas l'autorité du certificat actuel : son renouvellement sera refusé | Avertissement |
| CNAME pendant | Le CNAME de l'hôte pointe vers un nom inexistant (risque de prise de contrôle du sous-domaine) | Critique |
| Délégation incohérente | Un serveur faisant autorité ne répond pas, répond sans autorité ou annonce une autre série SOA | Avertissement |
| DNSSEC rompu | Zone signée rejetée par le résolveur validant | Critique |
| Statut critique du nom de domaine | Statut `clientHold` ou `serverHold` (domaine retiré du DNS), `redemptionPeriod`, `pendingDelete` ou `pendingRestore` | Critique |
| Bureau d'enregistrement changé | Le bureau d'enregistrement diffère du contrôle précédent (transfert) | Avertissement |
| Serveurs de noms changés | Les serveurs de noms déclarés au registre diffèrent du contrôle précédent | Avertissement |
| Site indisponible | 3 contrôles du site consécutifs (seuil d'échecs) sans réponse ou avec un code 400 ou plus | Critique |
| Temps de réponse dégradé | Plus de trois fois la médiane des 10 derniers contrôles réussis, et au moins une seconde de plus | Avertissement |
| En-tête de sécurité retiré | Un en-tête (HSTS, CSP, `X-Content-Type-Options`, `Referrer-Policy`, `X-Frame-Options`) présent au contrôle précédent a disparu | Avertissement |
| Contenu attendu absent | Le texte configuré pour le domaine ne figure pas dans la page | Avertissement |
| Verrou de transfert absent | Registre ICANN (extensions génériques) sans statut `clientTransferProhibited` | Information |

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

## 5. Administration du serveur

Le menu **État du service** ouvre la page **Serveur** (`/admin/server`), réservée aux administrateurs MSP du compte créé en premier (propriétaire de l'installation). Elle se rafraîchit automatiquement et présente l'état du Worker, PostgreSQL, les migrations, les vérifications en file, les données et le dernier cycle.

| Action | Effet |
|---|---|
| **Lancer un cycle maintenant** | Demande au Worker de lancer un cycle |
| **Mettre en pause / Reprendre la surveillance** | Suspend ou reprend les contrôles périodiques |
| **Purger l'historique maintenant** | Demande une purge selon la rétention configurée ; confirmation requise |
| **Redémarrer le Worker** | Arrête le processus ; Docker Compose relance le conteneur selon sa politique de redémarrage |
| **Lancer le diagnostic** | Teste PostgreSQL, DNS, TLS sortant et RDAP depuis le serveur |

Les ordres sont enregistrés dans PostgreSQL et traités par le Worker. En pause, les contrôles périodiques sont suspendus ; les vérifications manuelles restent disponibles. Le Web ne permet pas de démarrer ou d'arrêter les conteneurs ni de modifier la configuration de l'hôte.

Dans **Paramètres → Fonctionnalités du serveur**, le propriétaire gère l'ouverture de l'inscription publique et l'autorisation des adresses privées. Cette dernière est désactivée par défaut, demande une confirmation et s'applique à tous les comptes MSP. Ne l'activer que sur un réseau de confiance.

Le fonctionnement HTTPS, la configuration, les journaux et la sauvegarde sont décrits dans [deployment.md](deployment.md).

---

## 6. Dépannage

| Symptôme | Cause probable | Action |
|---|---|---|
| Bannière « Surveillance automatique inactive » | Le conteneur Worker est arrêté, en échec, ou n'appartient pas au même projet Compose que le Web | Vérifier `docker compose ps -a` et `docker compose logs worker`, puis `docker compose up -d --wait` |
| Bannière « Dernier cycle en échec » | Base de données indisponible ou erreur répétée | Lancer le diagnostic dans **Serveur**, puis consulter `docker compose logs worker` |
| Le statut d'un domaine reste « Non vérifié » | Contrôle désactivé dans les paramètres, domaine désactivé ou Worker arrêté | Vérifier les paramètres, puis cliquer sur **Tout vérifier** |
| Tout est « Injoignable » | Pas d'accès Internet sortant, pare-feu ou DNS | Lancer le diagnostic dans **Serveur** |
| Un domaine interne est « Injoignable » (adresse privée) | Garde anti-SSRF | Voir [tester.md §7](tester.md#7-tester-un-domaine-interne) |
| Contrôle du nom de domaine en échec : limite de requêtes | Le serveur RDAP limite le débit | Réessayer plus tard ; le Worker ne l'interroge qu'une fois par 24 h |
| Pas de date d'expiration du nom de domaine | Certains registres (par ex. `.ch` et `.li`) ne la publient pas par RDAP | Comportement attendu |
| « Aucun serveur RDAP ni WHOIS n'est publié » | L'extension n'a pas de registre RDAP et l'IANA n'indique pas de serveur WHOIS | Comportement attendu ; l'échéance n'est pas estimée |
| E-mail de test en attente ou en échec | Worker arrêté, serveur SMTP inaccessible, certificat non reconnu ou paramètres incorrects | Lire la cause affichée dans **Derniers envois** ; vérifier le Worker, le réseau et les paramètres SMTP, puis enregistrer les paramètres ou cliquer sur **Réessayer maintenant** |
| Cause « mot de passe illisible par le Worker » | Le Worker ne monte pas le même volume de clés Data Protection que le Web | Vérifier le volume `certsight-keys` dans Compose, puis enregistrer à nouveau le mot de passe SMTP |
| Enregistrement SMTP refusé : dossier de clés Data Protection non configuré | Clés absentes ou volume non accessible en écriture | Vérifier le montage `certsight-keys` et les journaux Web ; voir [deployment.md §8](deployment.md#8-référence-de-configuration) |
| La page **Serveur** n'apparaît pas | Le compte n'est pas administrateur du compte MSP propriétaire | Se connecter avec l'administrateur du premier compte MSP |

---

## 7. Limites connues

- Les notifications sont livrées au moins une fois : une panne après acceptation SMTP peut produire un doublon ; les messages en attente sont conservés jusqu'à leur envoi, leur abandon (purgé ensuite par la rétention) ou la suppression de leur organisation.
- La révocation des certificats (CRL, OCSP) n'est pas vérifiée : un certificat révoqué mais valide par ailleurs (par exemple `revoked.badssl.com`) n'est pas détecté. Ces vérifications et le téléchargement des intermédiaires manquants (AIA) ouvriraient des connexions hors de la garde anti-SSRF ; ils sont désactivés.
- Seuls les SCT intégrés au certificat sont comptés ; ceux transmis par l'extension TLS ou l'agrafage OCSP ne sont pas lus.
- Après la mise à jour, le premier contrôle DNS de chaque domaine sert de nouvelle référence : il ne déclenche pas d'alerte « Modification DNS », car les contrôles précédents lisaient moins de types d'enregistrements.
- DNSSEC n'est validé que si le résolveur configuré valide les signatures (bit AD) ; sinon l'état affiché est « le résolveur utilisé ne valide pas les signatures ». Le résolveur intégré à Docker relaie celui de l'hôte.
- La politique MTA-STS publiée en HTTPS n'est pas téléchargée : seul l'enregistrement `_mta-sts` est vérifié. Les enregistrements SRV ne sont pas lus.
- WHOIS n'a pas de format normalisé : seuls les champs courants sont lus et une date ambiguë (`01/02/2027`) reste « Non disponible ». Les changements entre un résultat RDAP et un résultat WHOIS ne sont pas comparés.
- Le contrôle du site web lit au plus 256 Kio de la page pour chercher le contenu attendu ; le texte est comparé tel quel, sans exécuter de script ni décoder les entités HTML. Un certificat refusé fait échouer le contrôle.
- La compatibilité CAA n'est vérifiée que pour les principales autorités publiques (Let's Encrypt, DigiCert, Sectigo, GlobalSign, Google Trust Services, Amazon…). Pour une autre autorité, aucune alerte CAA n'est produite.
- Avec plusieurs Workers, la page **Serveur** affiche leur dernier état partagé et non un état détaillé par instance. Une vérification manuelle peut coïncider avec un contrôle automatique.
- Le Worker ne redémarre pas lui-même : le conteneur est relancé par la politique de redémarrage de Docker Compose.
