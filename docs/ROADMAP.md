# Roadmap POC / MVP — CertSight

Ce document traduit le [document de conception](conception.md) (référence du projet) en un plan de livraison concret.
En cas de divergence, la conception fait foi pour le **quoi** ; ce document fait foi pour le **quand** et le **comment**.

- [1. Vue d'ensemble](#1-vue-densemble)
- [2. Jalons](#2-jalons)
- [3. Organisation du travail](#3-organisation-du-travail)
- [4. Détail des sprints](#4-détail-des-sprints)
- [5. Piste parallèle : validation commerciale](#5-piste-parallèle--validation-commerciale)
- [6. Risques et mesures](#6-risques-et-mesures)
- [7. Après le MVP](#7-après-le-mvp)

---

## 1. Vue d'ensemble

```mermaid
flowchart LR
    S00["Sprint 00<br/>Cadrage & outillage"] --> S01["Sprint 01<br/>Fondations & multi-clients"]
    S01 --> S02["Sprint 02<br/>Surveillance SSL/TLS"]
    S02 --> POC{{"Jalon POC<br/>v0.2.0"}}
    POC --> S03["Sprint 03<br/>DNS & RDAP"]
    S03 --> S04["Sprint 04<br/>Worker & planification"]
    S04 --> S05["Sprint 05<br/>Alertes, SMTP & tableau de bord"]
    S05 --> S06["Sprint 06<br/>Sécurité, tests & packaging"]
    S06 --> S07["Sprint 07<br/>Refonte Compose"]
    S07 --> MVP{{"Jalon MVP<br/>v1.0.0"}}
```

| Sprint | Objectif | Version livrée |
|---|---|---|
| 00 | Cadrage, documentation, CI/CD | — |
| 01 | Structure de la solution, PostgreSQL, authentification, gestion multi-clients | `v0.1.0` |
| 02 | Surveillance SSL/TLS (déclenchement manuel) | `v0.2.0` — **POC** |
| 03 | Surveillance DNS et intégration RDAP | `v0.3.0` |
| 04 | Service Worker et moteur de planification | `v0.4.0` |
| 05 | Alertes, notifications SMTP et tableau de bord | `v0.5.0` |
| 06 | Sécurité, tests et démonstration | — |
| 07 | Refonte Docker Compose, fonctionnalités et documentation | `v1.0.0` — **MVP** |

Durée indicative d'un sprint : **2 semaines**.

---

## 2. Jalons

### 2.1. Jalon POC — fin du Sprint 02 (`v0.2.0`)

**But :** prouver la faisabilité technique de bout en bout sur le cas d'usage central (certificats SSL/TLS).

Le POC correspond à la « première version exploitable » de la conception (§10.1). Il est atteint lorsqu'un utilisateur peut :

- [x] Se connecter à l'application.
- [x] Créer un compte MSP.
- [x] Créer des organisations.
- [x] Ajouter des domaines.
- [x] Lancer un contrôle SSL/TLS sur un domaine.
- [x] Consulter le résultat du contrôle (émetteur, dates, SAN, chaîne, correspondance du nom d'hôte).
- [x] Identifier visuellement les certificats arrivant à expiration (seuils 30 / 14 / 7 jours).

Limites assumées du POC : contrôles déclenchés manuellement, pas de DNS ni de RDAP, pas d'alertes ni d'e-mails.

### 2.2. Jalon MVP — fin du Sprint 07 (`v1.0.0`)

**But :** disposer d'un produit installable et démontrable auprès de MSP pilotes.

Le MVP est atteint lorsque l'ensemble des critères de réussite technique de la conception (§11) sont remplis :

- [ ] L'application peut être installée, configurée et mise à jour sur Linux avec Docker Compose à partir des images publiées sur GHCR et des fichiers Compose joints à la release.
- [x] PostgreSQL est correctement configuré via la procédure documentée.
- [x] L'authentification fonctionne, avec les rôles Administrateur MSP, Opérateur MSP et Utilisateur client.
- [x] Un compte MSP peut gérer plusieurs organisations.
- [x] Des domaines peuvent être ajoutés et surveillés (SSL/TLS, DNS, RDAP).
- [x] Les contrôles s'exécutent automatiquement en arrière-plan via le Worker.
- [x] Les résultats sont enregistrés, historisés et consultables.
- [x] Les alertes sont générées, dédupliquées et résolues automatiquement.
- [x] Les notifications SMTP fonctionnent.
- [x] Les données sont isolées entre les comptes MSP (tests automatisés à l'appui).
- [x] Les principaux scénarios sont couverts par des tests automatisés exécutés en CI.

Les cases cochées attestent l'implémentation et sa couverture automatisée,
pas la publication d'une version. Les preuves se trouvent dans
`AccountFlowTests`, `UserManagementTests`, `OrganizationPagesTests`,
`DomainPagesTests`, `SslCertificateCheckerTests`, `DnsCheckerTests`,
`RdapCheckerTests`, `MonitoringFlowTests`, `WorkerSchedulingTests`,
`AlertFlowTests`, `SmtpDeliveryTests` et `TenantQueryFilterTests`.
La recette Compose est décrite dans [deployment.md §9](deployment.md#9-validation-avant-publication).
La relecture sur un hôte Linux vierge à partir des artefacts de la release
et la publication de `v1.0.0` (#50) restent nécessaires pour déclarer le
jalon MVP livré.

Les anciens artefacts de livraison ne correspondent plus au modèle retenu.
La validation automatisée du déploiement de référence est maintenant exécutée
par la CI Compose ; elle ne remplace pas la recette manuelle sur un hôte Linux.

---

## 3. Organisation du travail

### 3.1. Suivi

- Chaque sprint correspond à un **milestone GitHub** (`Sprint 01`, `Sprint 02`, …).
- Chaque tâche de ce document (identifiant `Sxx-yy`) devient une **issue** rattachée au milestone, créée avec le modèle « Fonctionnalité / tâche ».
- Une issue est fermée par la pull request qui la réalise (`Closes #123`).
- La fin d'un sprint est matérialisée par une version `vX.Y.Z`, publiée en lançant manuellement le workflow de release (voir [CONTRIBUTING.md](../CONTRIBUTING.md#3-versions-et-releases)).

### 3.2. Definition of Done (toute tâche)

Une tâche est terminée lorsque :

1. Le code est fusionné dans `main` via une pull request relue.
2. La CI est verte (dépendances vulnérables, format, build, tests unitaires et d'intégration).
3. Les règles métier ajoutées sont couvertes par des tests.
4. Les accès aux données respectent l'isolation multi-clients (voir [security.md](security.md)).
5. La documentation concernée est à jour (`docs/`, README racine, conception si le périmètre change).
6. Aucun secret n'est présent dans le code, les logs ou la configuration versionnée.

### 3.3. Definition of Done (sprint)

Un sprint est terminé lorsque toutes ses tâches sont terminées, que ses critères d'acceptation sont validés par une démonstration, et que la version correspondante est taguée.

---

## 4. Détail des sprints

### Sprint 00 — Cadrage et outillage

**Objectif :** disposer d'un cadre de travail avant d'écrire la première ligne de code.

| ID | Tâche | État |
|---|---|---|
| S00-01 | Roadmap POC/MVP (ce document) | ✅ |
| S00-02 | Documentation d'architecture, de développement, de déploiement et de sécurité | ✅ |
| S00-03 | Guide de contribution, politique de sécurité, modèles d'issues et de pull request | ✅ |
| S00-04 | Workflows GitHub Actions : CI (avec contrôle des dépendances vulnérables), release, documentation ; Dependabot | ✅ |
| S00-05 | Créer les milestones `Sprint 01` à `Sprint 06` et les issues du Sprint 01 (#2 à #13) | ✅ |
| S00-06 | Activer les alertes et mises à jour de sécurité Dependabot (voir [development.md](development.md#4-ci-et-recette-compose)) | ⬜ |

**Critères d'acceptation :** la documentation est publiée sur `main` ; les workflows s'exécutent sans erreur sur un dépôt sans code.

---

### Sprint 01 — Fondations et gestion multi-clients (`v0.1.0`)

**Objectif :** une application web authentifiée, connectée à PostgreSQL, permettant de gérer organisations et domaines dans un cadre multi-clients isolé.

| ID | Tâche |
|---|---|
| S01-01 | Créer la solution `CertSight.slnx` et les projets `Core`, `Infrastructure`, `Web`, `Worker` et leurs projets de tests, selon la structure de [architecture.md](architecture.md#2-structure-de-la-solution) |
| S01-02 | Ajouter `global.json` (SDK .NET 10 et exécuteur de tests Microsoft.Testing.Platform), `Directory.Build.props` (nullable, avertissements bloquants), `Directory.Packages.props` (gestion centralisée des versions), `.editorconfig` et le manifeste d'outils `.config/dotnet-tools.json` (`dotnet-ef`) |
| S01-03 | Ajouter un test d'architecture vérifiant les dépendances autorisées entre projets (`Core` sans dépendance à ASP.NET Core ni EF Core) |
| S01-04 | Configurer EF Core + Npgsql, le `CertSightDbContext` et la première migration |
| S01-05 | Modéliser `MspAccount`, `Organization`, `AppUser`, `OrganizationMembership`, `MonitoredDomain` |
| S01-06 | Intégrer ASP.NET Core Identity ; définir les rôles `MspAdmin`, `MspOperator`, `ClientUser` et les politiques d'autorisation associées |
| S01-07 | Écran d'inscription créant un `MspAccount` et son administrateur (désactivable par configuration ; fermé après le premier compte, réouvrable depuis les paramètres Web du service) |
| S01-08 | Mettre en place le contexte locataire (`ITenantContext`) et les filtres de requête globaux EF Core sur `MspAccountId` |
| S01-09 | CRUD des organisations (Administrateur MSP) |
| S01-10 | Gestion des utilisateurs : création, rôle, rattachement aux organisations |
| S01-11 | CRUD des domaines : validation et normalisation du nom d'hôte (IDN → punycode, minuscules, sans point final), port (443 par défaut), calcul du domaine enregistré |
| S01-12 | Tests d'intégration d'isolation : un MSP ne voit jamais les données d'un autre ; un utilisateur client ne voit que ses organisations |

**Critères d'acceptation :**

- Deux comptes MSP créés sur la même instance ne partagent aucune donnée (vérifié par test automatisé).
- Un utilisateur client connecté ne voit que les domaines des organisations auxquelles il est rattaché.
- Un nom de domaine invalide est refusé avec un message explicite.

---

### Sprint 02 — Surveillance SSL/TLS (`v0.2.0` — POC)

**Objectif :** analyser le certificat présenté par un domaine, conserver le résultat et l'afficher.

| ID | Tâche |
|---|---|
| S02-01 | Définir `ISslCertificateChecker` et le modèle de résultat dans `Core` |
| S02-02 | Implémenter le contrôle dans `Infrastructure` (`SslStream`, SNI, délai d'expiration) : sujet, émetteur, dates de validité, empreinte SHA-256, SAN, validité de la chaîne, correspondance du nom d'hôte. Le certificat est capturé même s'il est invalide |
| S02-03 | Garde réseau anti-SSRF minimale : résolution DNS, blocage des adresses privées/réservées, connexion à l'adresse IP validée (voir [security.md](security.md#3-sécurité-des-contrôles-réseau)) |
| S02-04 | Entités `MonitoringRun` et `SslCertificateSnapshot` ; détection d'un changement de certificat par empreinte |
| S02-05 | Règle métier d'évaluation de l'expiration (valide / 30 / 14 / 7 jours / expiré) dans `Core`, testée unitairement avec `TimeProvider` |
| S02-06 | Page de détail d'un domaine : dernier certificat, historique, bouton « Vérifier maintenant » |
| S02-07 | Liste des domaines avec jours restants et indicateur de gravité |
| S02-08 | Tests d'intégration du contrôle contre un serveur TLS local avec certificats générés par les tests (aucun accès Internet en CI) |
| S02-09 | Scénario de démonstration POC documenté et version `v0.2.0` |

**Critères d'acceptation :** les critères du [jalon POC](#21-jalon-poc--fin-du-sprint-02-v020).

---

### Sprint 03 — Surveillance DNS et RDAP (`v0.3.0`)

**Objectif :** compléter les trois axes de surveillance.

| ID | Tâche |
|---|---|
| S03-01 | Définir `IDnsChecker` ; implémenter la récupération des enregistrements A, AAAA, CNAME, MX, NS (bibliothèque DnsClient.NET) |
| S03-02 | Entité `DnsRecordSnapshot` : jeu d'enregistrements normalisé et trié, empreinte pour la comparaison |
| S03-03 | Détection des changements DNS (ajouts / suppressions par type) et historique consultable ; un changement n'est pas une anomalie par défaut |
| S03-04 | Définir `IDomainRegistrationChecker` ; implémenter le client RDAP avec le fichier d'amorçage IANA mis en cache |
| S03-05 | Entité `DomainRegistrationSnapshot` : registrar, création, expiration, statuts. Une date absente est enregistrée comme `null` et affichée « Non disponible » — jamais estimée |
| S03-06 | Gestion des limites RDAP : délai d'expiration, réponse `429`, TLD sans serveur RDAP |
| S03-07 | Onglets DNS et Enregistrement sur la page de détail du domaine |
| S03-08 | Tests avec résolveur DNS simulé et réponses RDAP enregistrées (fichiers JSON de test) |

**Critères d'acceptation :**

- Une modification DNS entre deux contrôles est visible dans l'historique avec le détail des enregistrements ajoutés et supprimés.
- Un domaine dont le registre ne publie pas la date d'expiration affiche « Non disponible ».

---

### Sprint 04 — Worker et moteur de planification (`v0.4.0`)

**Objectif :** exécuter tous les contrôles automatiquement, de manière fiable, sans utilisateur connecté.

| ID | Tâche |
|---|---|
| S04-01 | Entité `DomainMonitor` : type de contrôle, fréquence, activation, `NextRunAt`, verrou d'exécution |
| S04-02 | Création automatique des moniteurs à l'ajout d'un domaine (SSL 6 h, DNS 6 h, RDAP 24 h — configurables) |
| S04-03 | Boucle de planification du Worker : sélection des contrôles dus avec verrouillage PostgreSQL (`FOR UPDATE SKIP LOCKED` + bail) pour empêcher les exécutions concurrentes |
| S04-04 | Exécution parallèle bornée, délai maximum par contrôle, isolation des erreurs par domaine |
| S04-05 | Gestion des échecs : enregistrement de l'erreur, compteur d'échecs consécutifs, nouvelle tentative différée |
| S04-06 | Exécution du Worker et du Web comme processus d'arrière-plan .NET |
| S04-07 | Signal de vie (heartbeat) du Worker affiché dans l'interface web |
| S04-08 | Politique de rétention de l'historique (durée configurable) |
| S04-09 | Tests : planification avec horloge simulée ; deux Workers simultanés sur PostgreSQL n'exécutent jamais le même contrôle |

> **État :** S04-01 à S04-04 et S04-06 à S04-09 sont implémentées ; S04-05 enregistre les échecs et les échecs consécutifs via les alertes, avec une nouvelle tentative à l'échéance suivante. Les Workers coordonnent leurs contrôles planifiés en base ; les vérifications manuelles peuvent encore coïncider avec un contrôle automatique. Le signal de vie et les ordres de la console restent partagés entre les instances.

**Critères d'acceptation :**

- Les contrôles s'exécutent selon leur fréquence, même lorsque l'application web est arrêtée.
- L'échec d'un domaine (délai dépassé, hôte injoignable) n'empêche pas le contrôle des autres.
- Deux instances du Worker n'exécutent pas le même contrôle simultanément.

---

### Sprint 05 — Alertes, notifications SMTP et tableau de bord (`v0.5.0`)

**Objectif :** transformer les résultats de contrôle en informations exploitables.

| ID | Tâche |
|---|---|
| S05-01 | Entité `Alert` : type, gravité, état (Ouverte / Prise en charge / Résolue), première et dernière occurrence |
| S05-02 | Déduplication : une seule alerte non résolue par couple (domaine, type d'alerte), garantie par un index unique partiel |
| S05-03 | Règles : expiration SSL (30 / 14 / 7 jours / expiré), certificat invalide, chaîne incorrecte, nom d'hôte non couvert, changement de certificat, changement DNS, expiration du domaine, échecs répétés |
| S05-04 | Escalade de gravité sur une alerte existante et résolution automatique lorsque la condition disparaît |
| S05-05 | Interface des alertes : liste filtrable, prise en charge, résolution manuelle |
| S05-06 | Paramètres SMTP par compte MSP (serveur, port, chiffrement, identifiants, expéditeur) ; mot de passe chiffré avec ASP.NET Core Data Protection ; bouton « Envoyer un e-mail de test » |
| S05-07 | Destinataires des notifications par organisation |
| S05-08 | Envoi fiable via une table d'envoi (outbox) traitée par le Worker (bibliothèque MailKit) ; notification à l'ouverture et à l'escalade uniquement |
| S05-09 | Tableau de bord : organisations, domaines, certificats valides, certificats et domaines proches de l'expiration, alertes ouvertes, derniers contrôles, dernières modifications DNS |
| S05-10 | Tests : cycle de vie des alertes, déduplication, envoi SMTP contre un serveur de test |

> **État :** S05-01 à S05-10 sont implémentées : paramètres SMTP protégés, destinataires par organisation, e-mail de test et outbox traitée par le Worker. Les tests couvrent les alertes et l'envoi vers un serveur SMTP TLS local.

**Critères d'acceptation :**

- Un certificat expirant dans 10 jours produit une seule alerte « Important », puis une escalade « Critique » à 7 jours, et un seul e-mail par étape.
- Le renouvellement du certificat résout automatiquement l'alerte.
- Le mot de passe SMTP n'apparaît jamais en clair en base ni dans les logs.

---

### Sprint 06 — Sécurité, tests et démonstration (préparation du MVP)

**Objectif :** rendre le produit sûr, testé et démontrable avant la refonte du déploiement.

| ID | Tâche |
|---|---|
| S06-01 | Revue de sécurité selon [security.md](security.md) : isolation multi-clients, SSRF (IPv4/IPv6, adresses mappées, redirections RDAP, ports autorisés), limites de connexions simultanées |
| S06-02 | Durcissement de l'authentification : verrouillage de compte, politique de mot de passe, cookies sécurisés, antiforgery |
| S06-03 | Compléter les tests des scénarios principaux ; ajouter la couverture de code à la CI (`Microsoft.Testing.Extensions.CodeCoverage`, option `--coverage`) avec un objectif ≥ 80 % sur `CertSight.Core` |
| S06-04 | Bundle de migration EF Core (`certsight-migrate`) inclus dans les artefacts de release |
| S06-05 | Premiers artefacts de déploiement, remplacés par Docker Compose au Sprint 07 |
| S06-06 | Valider [deployment.md](deployment.md) sur un hôte Linux vierge |
| S06-07 | Journalisation structurée des opérations importantes (contrôles, alertes, connexions, modifications d'administration) |
| S06-08 | Jeu de données et scénario de démonstration MVP |
| S06-09 | Publication `v1.0.0`, reportée après la refonte du Sprint 07 |

> **État :** S06-01 à S06-05 et S06-07 sont implémentées ; les constats de la revue de sécurité sont documentés dans [security.md](security.md#34-limites-de-ressources). Le [scénario de démonstration](demo.md) couvre aussi SMTP (S06-08). Les anciens artefacts autonomes sont abandonnés. La validation sur hôte Linux de #47 est reprise par la recette Compose automatisée et par la relecture sur hôte vierge de la publication `v1.0.0` (#50).

**Critères d'acceptation :** les critères de sécurité, de tests et de démonstration ci-dessus ; la livraison produit est validée au jalon MVP du Sprint 07.

### Sprint 07 — Refonte Docker Compose et préparation de la v1.0.0

**Objectif :** livrer une application Linux administrable dans le Web, déployable et exploitable avec Docker Compose, après refonte du code, des analyses et de la documentation.

| Ordre | ID | Issue | Tâche |
|---|---|---|---|
| 1 | S07-01 | [#72](https://github.com/Miiraak/CertSight/issues/72) | Refactoriser le projet pour un déploiement Docker Compose entièrement paramétrable ; supprimer les outils de déploiement spécifiques aux services natifs et remettre l'administration serveur dans le Web |
| 2 | S07-02 | [#73](https://github.com/Miiraak/CertSight/issues/73) | Retirer le certificat auto-signé ; terminer le HTTPS au reverse proxy ou monter les certificats et clés depuis Compose |
| 3 | S07-03 | [#74](https://github.com/Miiraak/CertSight/issues/74) | Optimiser le code, retirer l'inutile et améliorer les fonctionnalités |
| 4 | S07-04 | [#75](https://github.com/Miiraak/CertSight/issues/75) | Améliorer les analyses SSL/TLS, DNS, noms de domaine et sites web |
| 5 | S07-05 | [#76](https://github.com/Miiraak/CertSight/issues/76) | Adapter toute la documentation à la nouvelle version |

> **État :** S07-01 à S07-05 sont implémentées. La recette Compose automatisée couvre le proxy HTTPS, WebSocket, la sauvegarde, la restauration, la rotation du mot de passe PostgreSQL et le certificat monté. La publication `v1.0.0` reste suivie par #50.

**Critères d'acceptation :** la pile Linux démarre et persiste ses données après redémarrage ; ses paramètres sont documentés et configurables ; l'installation, la mise à jour, les sauvegardes et le HTTPS sont validés ; l'administration serveur fonctionne dans le Web ; les analyses et les tests associés sont couverts ; aucun ancien mode de déploiement natif ne subsiste ; la documentation décrit uniquement le fonctionnement livré. La release `v1.0.0` n'est publiée qu'après validation de toutes les issues du Sprint 07.

---

## 5. Piste parallèle : validation commerciale

Conformément à la conception (§9 et §11.1), la viabilité commerciale est validée séparément de la réussite technique.

| Moment | Action | Résultat attendu |
|---|---|---|
| Sprints 01–02 | Entretiens avec 5 MSP : outils actuels, temps consacré, irritants | Liste des besoins confirmés et non confirmés |
| Jalon POC | Démonstration du POC à ces MSP | Priorisation des Sprints 03–05 ajustée |
| Sprints 03–05 | Étude des offres concurrentes et de leurs licences | Grille Community / Professional / Business / Enterprise argumentée |
| Jalon MVP | Installation chez 2 à 3 MSP pilotes | Retours d'usage, temps économisé, disposition à payer |

---

## 6. Risques et mesures

| Risque | Impact | Mesure |
|---|---|---|
| Fuite de données entre comptes MSP | Critique | Filtres de requête globaux, autorisation côté serveur, tests d'isolation dès le Sprint 01 |
| Utilisation du serveur pour des attaques SSRF | Critique | Garde réseau dès le Sprint 02, revue complète au Sprint 06 |
| Couverture RDAP incomplète selon les TLD | Moyen | Affichage « Non disponible », jamais d'estimation |
| Exécutions concurrentes ou en double | Moyen | Verrouillage PostgreSQL et tests multi-Workers au Sprint 04 |
| Bruit d'alertes | Moyen | Déduplication et notification uniquement à l'ouverture et à l'escalade |
| Contrôles réseau lents bloquant la supervision | Moyen | Délais d'expiration, parallélisme borné, isolation des erreurs |
| Délivrabilité des e-mails | Faible | E-mail de test, documentation SPF/DKIM côté client |
| Dérive du périmètre | Moyen | Toute fonctionnalité de §4.2/§4.3 de la conception est reportée après le MVP |

---

## 7. Après le MVP

Les fonctionnalités complémentaires de la conception (§4.2) sont planifiées après `v1.0.0`, dans l'ordre de priorité issu des retours des MSP pilotes :

- Gestion avancée des notifications.
- Historique détaillé des modifications.
- Rapports périodiques par organisation.
- Interface multilingue français / anglais.
- API REST pour les intégrations externes.

Déjà livrés avant `v1.0.0` : les seuils d'alerte réglables par compte et par domaine (S07-04), l'export CSV des domaines et des alertes (S07-03), la note globale et les graphiques d'évolution (S07-04).

Les fonctionnalités hors périmètre initial (§4.3) ne sont pas planifiées.
