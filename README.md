# CertSight
## Documentation générale du projet

**Nom du projet :** CertSight  
**Nom de travail précédent :** CertWatch  
**Type de projet :** Application web de supervision et de gestion des certificats, DNS et domaines  
**Public cible :** MSP (Managed Service Providers), prestataires informatiques et hébergeurs  
**Modèle de déploiement :** Self-hosted  
**Statut :** MVP en développement : surveillance SSL/TLS, DNS et noms de domaine, alertes, tableau de bord, gestion des comptes et console serveur livrés ; notifications SMTP à venir  
**Technologies principales :** C#, .NET, Blazor, PostgreSQL

## Documentation du projet

| Document | Contenu |
|---|---|
| [Roadmap POC / MVP](docs/ROADMAP.md) | Jalons, sprints, tâches et Definition of Done |
| [Architecture](docs/architecture.md) | Structure de la solution, modèle de données, décisions techniques |
| [Sécurité](docs/security.md) | Isolation multi-clients, protection SSRF, secrets |
| [Développement](docs/development.md) | Environnement local, tests, intégration continue |
| [Surveillance et administration](docs/surveillance.md) | Fonctionnement du Worker, paramètres, comptes, console serveur, domaines de test |
| [Déploiement](docs/deployment.md) | Installation sous Windows et Linux |
| [Contribuer](CONTRIBUTING.md) | Branches, commits, pull requests, releases |
| [Politique de sécurité](SECURITY.md) | Signalement des vulnérabilités |

---

# 1. Présentation du projet

## 1.1. Contexte

Les entreprises et les prestataires informatiques gèrent aujourd'hui un nombre important de domaines, de certificats SSL/TLS et de configurations DNS pour leurs propres infrastructures et celles de leurs clients.

Ces éléments sont essentiels au fonctionnement des services numériques. Une mauvaise configuration DNS, un certificat expiré ou un nom de domaine arrivant à échéance peut provoquer une interruption de service, rendre un site inaccessible ou compromettre la confiance des utilisateurs.

La surveillance de ces éléments est souvent réalisée à l'aide de plusieurs outils distincts, de scripts internes ou de vérifications manuelles. Cette fragmentation complique le suivi, particulièrement pour les prestataires informatiques qui administrent les infrastructures de plusieurs clients.

CertSight vise à répondre à ce besoin en proposant une solution centralisée permettant de surveiller les certificats SSL/TLS, les enregistrements DNS et les informations d'enregistrement des domaines depuis une interface unique.

## 1.2. Problématique

Les prestataires informatiques doivent pouvoir anticiper les problèmes liés aux certificats, aux domaines et aux configurations DNS.

Les principales difficultés rencontrées sont :

- **Manque de centralisation :** les informations sont réparties entre différents outils et interfaces.
- **Suivi manuel :** les dates d'expiration et les configurations doivent parfois être vérifiées individuellement.
- **Risque d'interruption :** un certificat ou un domaine expiré peut provoquer une indisponibilité de service.
- **Manque de visibilité :** les changements DNS ne sont pas toujours détectés rapidement.
- **Gestion multi-clients :** les MSP doivent surveiller plusieurs infrastructures tout en conservant une séparation claire des données.
- **Réactivité :** sans système d'alerte adapté, les problèmes peuvent être découverts trop tard.

CertSight a pour objectif de centraliser ces contrôles et de permettre aux prestataires informatiques d'identifier les problèmes avant qu'ils ne deviennent critiques.

## 1.3. Solution proposée

CertSight est une application web auto-hébergée permettant aux prestataires informatiques de superviser plusieurs organisations et leurs domaines depuis une seule plateforme.

L'application effectue périodiquement des contrôles techniques, conserve un historique des résultats et génère des alertes lorsqu'une anomalie ou une échéance importante est détectée.

La solution repose sur trois axes principaux :

1. **Surveillance SSL/TLS :** contrôle de la validité, de la chaîne de certification et des dates d'expiration des certificats.
2. **Surveillance DNS :** vérification et historisation des enregistrements DNS, avec détection des changements.
3. **Surveillance des domaines :** récupération des informations d'enregistrement et suivi des dates d'expiration lorsque celles-ci sont disponibles.

L'ensemble est accessible depuis une interface web centralisée, avec une gestion multi-clients adaptée aux MSP.

---

# 2. Objectifs du projet

## 2.1. Objectif principal

Développer une solution simple, fiable et auto-hébergée permettant aux prestataires informatiques de surveiller les certificats SSL/TLS, les configurations DNS et les domaines de leurs clients depuis une interface centralisée.

## 2.2. Objectifs fonctionnels

CertSight doit permettre de :

- Créer et gérer plusieurs organisations clientes.
- Associer plusieurs domaines à chaque organisation.
- Surveiller automatiquement les certificats SSL/TLS.
- Contrôler les enregistrements DNS.
- Récupérer les informations d'enregistrement des domaines via RDAP.
- Détecter les anomalies et les changements importants.
- Conserver un historique des contrôles.
- Générer des alertes en fonction de la gravité des problèmes.
- Envoyer des notifications par e-mail.
- Consulter l'état global de l'ensemble des domaines surveillés.
- Gérer les accès des utilisateurs selon leurs rôles et leurs autorisations.

## 2.3. Objectifs techniques

Le projet doit également répondre aux objectifs suivants :

- Utiliser une architecture modulaire et maintenable.
- Exploiter l'écosystème .NET et C#.
- Utiliser PostgreSQL comme système de gestion de base de données.
- Permettre un déploiement autonome sur Windows et Linux.
- Exécuter les contrôles en arrière-plan, indépendamment de l'interface web.
- Limiter les dépendances externes au strict nécessaire.
- Prévoir une architecture évolutive pour de futures fonctionnalités.
- Garantir l'isolation des données entre les différents comptes MSP.

## 2.4. Objectifs commerciaux

CertSight est également envisagé comme un produit pouvant être commercialisé.

Les objectifs commerciaux sont :

- Proposer une alternative centralisée aux vérifications manuelles et aux outils dispersés.
- Cibler principalement les petits et moyens MSP.
- Proposer une solution auto-hébergée, sans obligation de confier les données à un service cloud tiers.
- Réduire le temps consacré à la surveillance des infrastructures clientes.
- Permettre une commercialisation sous forme de licence annuelle.

Le modèle économique et les tarifs devront être validés par une étude de marché.

---

# 3. Public cible

## 3.1. Utilisateurs principaux

La cible principale de CertSight est constituée des entreprises qui administrent plusieurs infrastructures informatiques.

| Public cible | Besoin |
|---|---|
| MSP | Superviser les domaines et services de plusieurs clients |
| Prestataires informatiques | Centraliser les contrôles techniques de leurs clients |
| Hébergeurs | Surveiller les domaines et certificats de leurs infrastructures |
| Agences web | Suivre les domaines et certificats des sites qu'elles gèrent |
| Services informatiques internes | Surveiller les domaines et services de leur organisation |

## 3.2. Types d'utilisateurs

L'application prévoit plusieurs niveaux d'accès.

**Administrateur MSP**
- Gestion du compte MSP.
- Gestion des organisations clientes.
- Gestion des utilisateurs et des autorisations.
- Configuration générale de la plateforme.

**Opérateur MSP**
- Consultation des organisations.
- Ajout et gestion des domaines.
- Consultation des contrôles et des alertes.
- Gestion opérationnelle de la supervision.

**Utilisateur client**
- Consultation des domaines de son organisation.
- Consultation des résultats de surveillance.
- Consultation des alertes associées à son organisation.

Les autorisations devront être contrôlées côté serveur et pas uniquement au niveau de l'interface.

---

# 4. Périmètre fonctionnel

Le périmètre est divisé en trois niveaux : fonctionnalités principales, fonctionnalités complémentaires et évolutions futures.

## 4.1. Fonctionnalités principales

### Gestion multi-clients

L'application doit permettre à un MSP de gérer plusieurs organisations clientes.

Chaque organisation possède ses propres domaines surveillés et ses propres informations de suivi.

Fonctionnalités :
- Création, modification et suppression d'organisations.
- Association de domaines à une organisation.
- Gestion des utilisateurs et des accès.
- Séparation des données entre organisations.

### Surveillance SSL/TLS

CertSight doit pouvoir établir une connexion TLS vers un domaine et analyser le certificat présenté par le serveur.

Informations contrôlées :
- Sujet du certificat.
- Autorité de certification.
- Date de début de validité.
- Date d'expiration.
- Empreinte du certificat.
- Noms alternatifs (SAN).
- Validité de la chaîne de certification.
- Correspondance entre le nom d'hôte et le certificat.

Le système doit pouvoir signaler :
- Un certificat expiré.
- Un certificat arrivant prochainement à expiration.
- Un certificat invalide.
- Une chaîne de certification incorrecte.
- Un changement de certificat.

### Surveillance DNS

CertSight doit interroger les serveurs DNS afin de récupérer les enregistrements associés aux domaines surveillés.

Types d'enregistrements prévus :
- A
- AAAA
- CNAME
- MX
- NS

Les résultats doivent être historisés afin de détecter les changements entre deux contrôles.

Un changement DNS ne doit pas être considéré automatiquement comme une anomalie : il peut être volontaire. Le système doit donc permettre à l'utilisateur de consulter les modifications et de les interpréter.

### Surveillance des domaines

CertSight doit récupérer les informations d'enregistrement des domaines via le protocole RDAP (Registration Data Access Protocol).

Informations recherchées, selon leur disponibilité :
- Registrar.
- Date de création.
- Date d'expiration.
- Statut du domaine.
- Informations disponibles sur l'enregistrement.

Certaines extensions ne fournissent pas toutes les informations. Une date d'expiration indisponible doit être affichée comme telle et ne doit jamais être estimée ou inventée.

### Système d'alertes

Les contrôles doivent pouvoir générer des alertes lorsqu'un problème est détecté.

Exemples :
- Certificat SSL expirant dans 30 jours.
- Certificat SSL expirant dans 7 jours.
- Certificat SSL expiré.
- Modification d'un enregistrement DNS.
- Domaine proche de son expiration.
- Échec répété d'un contrôle.

Les alertes doivent disposer d'un état :
- Ouverte.
- Prise en charge.
- Résolue.

Le système doit éviter de générer une nouvelle alerte identique à chaque contrôle périodique.

### Notifications e-mail

Les alertes importantes doivent pouvoir être envoyées par e-mail.

L'application doit permettre de configurer :
- Le serveur SMTP.
- Le port.
- Le mode de chiffrement.
- L'identifiant et le mot de passe.
- L'adresse d'expédition.
- Les destinataires des notifications.

Les secrets de connexion SMTP doivent être protégés.

### Tableau de bord

Le tableau de bord doit présenter une vue synthétique de l'état de la supervision.

Informations envisagées :
- Nombre d'organisations.
- Nombre de domaines surveillés.
- Nombre de certificats valides.
- Certificats proches de l'expiration.
- Domaines proches de l'expiration.
- Alertes ouvertes.
- Derniers contrôles effectués.
- Dernières modifications DNS détectées.

## 4.2. Fonctionnalités complémentaires

Ces fonctionnalités pourront être ajoutées après la première version fonctionnelle :

- Rapports périodiques par organisation.
- Export des résultats.
- Historique détaillé des modifications.
- Gestion avancée des notifications.
- Seuils d'alerte personnalisables.
- Interface multilingue français / anglais.
- API REST pour les intégrations externes.

## 4.3. Fonctionnalités hors périmètre initial

Pour éviter de disperser le développement, les fonctionnalités suivantes ne sont pas prévues dans la première version :

- Gestion complète de certificats et de leur renouvellement.
- Installation automatique de certificats sur des serveurs distants.
- Gestion de l'infrastructure réseau.
- Supervision complète des serveurs et des applications.
- Monitoring de disponibilité HTTP avancé.
- Gestion des sauvegardes.
- Gestion des tickets et du support client.
- Agent installé sur les infrastructures clientes.

Ces fonctionnalités pourraient éventuellement faire l'objet d'évolutions indépendantes.

---

# 5. Architecture technique

## 5.1. Technologies retenues

| Élément | Technologie |
|---|---|
| Langage principal | C# |
| Framework | .NET 10 |
| Interface web | Blazor Web App – Interactive Server |
| Serveur web | ASP.NET Core |
| Base de données | PostgreSQL |
| Accès aux données | Entity Framework Core |
| Fournisseur PostgreSQL | Npgsql |
| Authentification | ASP.NET Core Identity |
| Tâches en arrière-plan | .NET BackgroundService |
| Notifications | SMTP |
| Tests | xUnit |
| Environnement de développement | Visual Studio 2022 ou version compatible .NET 10 |

Les versions exactes des dépendances devront être alignées et vérifiées au moment de la création de la solution.

## 5.2. Architecture applicative

CertSight sera organisé en plusieurs projets afin de séparer les responsabilités.

**CertSight.Web**

Application web principale :
- Interface Blazor.
- Authentification.
- Gestion des utilisateurs.
- Gestion des organisations.
- Gestion des domaines.
- Consultation des alertes et des historiques.

**CertSight.Worker**

Service indépendant chargé de la supervision :
- Recherche des contrôles à effectuer.
- Exécution périodique des contrôles.
- Enregistrement des résultats.
- Détection des anomalies.
- Déclenchement des alertes et notifications.

**CertSight.Core**

Contient les éléments métier indépendants :
- Entités.
- Énumérations.
- Interfaces.
- Modèles métier.
- Règles métier.

Ce projet ne doit pas dépendre d'ASP.NET Core ou d'Entity Framework Core.

**CertSight.Infrastructure**

Contient les implémentations techniques :
- Accès PostgreSQL.
- Entity Framework Core.
- Configuration de la base de données.
- Contrôles SSL/TLS.
- Contrôles DNS.
- Intégration RDAP.
- Notifications SMTP.
- Accès aux données.

## 5.3. Principe de fonctionnement

L'interface web et le service Worker fonctionnent indépendamment, mais utilisent la même base de données.

Le Worker continue ainsi à effectuer les contrôles même lorsqu'aucun utilisateur n'est connecté à l'application.

Les résultats sont enregistrés dans PostgreSQL et peuvent ensuite être consultés depuis l'interface web.

## 5.4. Déploiement

CertSight est conçu pour être auto-hébergé.

Les modes de déploiement prévus sont :

**Windows**
- Application .NET publiée en version autonome.
- Exécution du Worker en tant que service Windows.
- Hébergement de l'application web via ASP.NET Core.

**Linux**
- Application .NET publiée en version autonome.
- Exécution du Worker via systemd.
- Hébergement de l'application web via ASP.NET Core.

PostgreSQL constitue le service de stockage partagé.

Docker n'est pas une dépendance obligatoire du projet.

---

# 6. Modèle de données conceptuel

La structure des données repose sur une hiérarchie multi-clients.

```text
MspAccount
│
├── Organizations
│   │
│   └── MonitoredDomains
│       │
│       ├── DomainMonitors
│       │
│       ├── MonitoringRuns
│       │
│       ├── SslCertificateSnapshots
│       │
│       ├── DnsRecordSnapshots
│       │
│       ├── DomainRegistrationSnapshots
│       │
│       └── Alerts
│
├── Users
│
└── OrganizationMemberships
```

Principales entités :

| Entité | Rôle |
|---|---|
| MspAccount | Compte du prestataire informatique |
| Organization | Organisation cliente |
| AppUser | Utilisateur de la plateforme |
| OrganizationMembership | Association entre un utilisateur et une organisation |
| MonitoredDomain | Domaine ou nom d'hôte surveillé |
| DomainMonitor | Configuration d'un contrôle |
| MonitoringRun | Exécution d'un contrôle |
| SslCertificateSnapshot | Historique des certificats |
| DnsRecordSnapshot | Historique des enregistrements DNS |
| DomainRegistrationSnapshot | Historique des informations RDAP |
| Alert | Anomalies et événements détectés |

Un nom d'hôte surveillé et son domaine enregistré doivent être distingués : les contrôles SSL et DNS concernent généralement un nom d'hôte, tandis que les informations RDAP concernent le domaine enregistré.

---

# 7. Fonctionnement de la supervision

## 7.1. Planification

Chaque contrôle dispose de sa propre configuration et de sa propre fréquence d'exécution.

Fréquences initiales envisagées :

| Contrôle | Fréquence indicative |
|---|---:|
| SSL/TLS | Toutes les 6 heures |
| DNS | Toutes les 6 heures |
| RDAP | Toutes les 24 heures |

Ces fréquences devront être configurables.

## 7.2. Exécution

Le Worker recherche périodiquement les contrôles arrivés à échéance.

Pour chaque contrôle :
1. Récupération de la configuration.
2. Exécution du contrôle correspondant.
3. Analyse du résultat.
4. Enregistrement de l'exécution.
5. Comparaison avec les résultats précédents.
6. Création, mise à jour ou résolution d'une alerte si nécessaire.
7. Mise à jour de la prochaine date d'exécution.

Les erreurs d'un domaine ne doivent pas empêcher la supervision des autres domaines.

## 7.3. Gestion des alertes

Les alertes doivent être dédupliquées afin d'éviter l'envoi répété de notifications pour un même incident.

Exemple de seuils SSL initiaux :

| Situation | Niveau |
|---|---|
| Certificat valide | Aucun incident |
| Expiration dans 30 jours | Avertissement |
| Expiration dans 14 jours | Important |
| Expiration dans 7 jours | Critique |
| Certificat expiré | Critique |

Ces seuils sont indicatifs et pourront être personnalisés.

---

# 8. Sécurité et fiabilité

La sécurité constitue un élément important du projet, notamment parce que CertSight doit gérer plusieurs clients sur une même instance.

Les principes suivants devront être respectés :

## 8.1. Isolation des données

Chaque compte MSP doit uniquement accéder à ses propres organisations.

Les utilisateurs clients ne doivent pouvoir consulter que les informations des organisations auxquelles ils sont associés.

Les restrictions doivent être appliquées côté serveur et dans les requêtes à la base de données.

## 8.2. Sécurité des contrôles réseau

Les domaines fournis par les utilisateurs doivent être validés avant toute connexion.

Le système doit notamment se protéger contre les attaques SSRF (Server-Side Request Forgery).

Mesures prévues :
- Validation et normalisation des noms de domaine.
- Blocage des adresses IP locales, privées et réservées, sauf fonctionnalité explicitement autorisée.
- Vérification des adresses IP après résolution DNS.
- Contrôle des redirections.
- Délais d'expiration des connexions.
- Limitation du nombre de connexions simultanées.

## 8.3. Protection des secrets

Les mots de passe SMTP et autres secrets ne doivent pas être stockés en clair.

Les informations sensibles doivent être protégées à l'aide de mécanismes adaptés à l'environnement de déploiement.

## 8.4. Fiabilité

Le système doit prévoir :
- Des délais d'exécution maximum pour chaque contrôle.
- Une gestion des erreurs indépendante par domaine.
- Une journalisation des opérations importantes.
- Une conservation contrôlée de l'historique.
- Des mécanismes évitant les exécutions concurrentes non maîtrisées.

---

# 9. Modèle économique envisagé

## 9.1. Positionnement

CertSight est envisagé comme un produit commercial destiné principalement aux MSP et prestataires informatiques.

Le positionnement repose sur :
- Une solution auto-hébergée.
- Une gestion centralisée de plusieurs clients.
- Une supervision automatisée.
- Des alertes exploitables.
- Une interface simple et accessible.
- Une maîtrise de l'hébergement et des données.

## 9.2. Modèle de commercialisation

Le modèle envisagé est celui d'une licence annuelle.

Une première réflexion pourrait être :

| Offre | Positionnement |
|---|---|
| Community | Version gratuite avec fonctionnalités limitées |
| Professional | Version destinée aux petits prestataires |
| Business | Version destinée aux MSP gérant davantage de clients |
| Enterprise | Offre personnalisée |

Les prix, limites et fonctionnalités de chaque offre restent à définir.

Il faudra notamment étudier les modèles de licences des solutions concurrentes, les besoins réels des MSP et leur disposition à payer pour une solution auto-hébergée.

---

# 10. Roadmap prévisionnelle

Le développement sera organisé en plusieurs étapes afin de disposer rapidement d'une première version fonctionnelle. Le détail des sprints, des jalons POC et MVP et des critères d'acceptation figure dans la [roadmap POC / MVP](docs/ROADMAP.md).

| Phase | Objectif |
|---|---|
| Sprint 01 | Structure du projet, PostgreSQL, authentification et gestion multi-clients |
| Sprint 02 | Première implémentation de la surveillance SSL/TLS |
| Sprint 03 | Surveillance DNS et intégration RDAP |
| Sprint 04 | Moteur de supervision et service Worker |
| Sprint 05 | Système d'alertes, notifications SMTP et tableau de bord |
| Sprint 06 | Sécurité, tests, packaging et préparation de la démonstration |

## 10.1. Première version exploitable

La première version doit permettre de :
- Se connecter à l'application.
- Créer un compte MSP.
- Créer des organisations.
- Ajouter des domaines.
- Effectuer des contrôles SSL/TLS.
- Consulter les résultats.
- Identifier les certificats arrivant à expiration.

Les contrôles DNS, RDAP, les alertes avancées et les rapports pourront être intégrés progressivement.

---

# 11. Critères de réussite

Le projet sera considéré comme techniquement fonctionnel lorsque les critères suivants seront remplis :

- L'application peut être installée et démarrée sur un environnement cible.
- PostgreSQL est correctement configuré.
- L'authentification fonctionne.
- Un compte MSP peut gérer plusieurs organisations.
- Des domaines peuvent être ajoutés et surveillés.
- Les contrôles s'exécutent automatiquement en arrière-plan.
- Les résultats sont enregistrés et consultables.
- Les alertes sont générées correctement.
- Les notifications SMTP fonctionnent.
- Les données sont isolées entre les comptes MSP.
- Les principaux scénarios sont couverts par des tests.

## 11.1. Critères de réussite commerciale

La réussite commerciale devra être évaluée séparément de la réussite technique.

Les indicateurs à étudier comprennent :
- L'intérêt de MSP pour la solution.
- Le nombre de prestataires prêts à tester le produit.
- Les fonctionnalités réellement considérées comme utiles.
- Le temps économisé par rapport aux méthodes actuelles.
- La disposition des utilisateurs à payer une licence.
- Les coûts de développement, de support et de maintenance.

Une validation auprès de professionnels du secteur sera nécessaire avant de considérer le modèle économique comme viable.

---

# 12. Conclusion

CertSight a pour ambition de proposer une solution de supervision centralisée, accessible et auto-hébergée pour les prestataires informatiques.

En regroupant le suivi des certificats SSL/TLS, des enregistrements DNS et des informations d'enregistrement des domaines, le projet vise à simplifier le travail quotidien des MSP et à réduire les risques liés aux expirations et aux changements non détectés.

Le choix de technologies basées sur .NET et PostgreSQL permet de construire une application cohérente avec l'environnement technique du projet, tout en conservant une architecture modulaire et évolutive.

Le développement sera réalisé progressivement, en privilégiant une première version fonctionnelle avant d'intégrer des fonctionnalités plus avancées.

**CertSight : centraliser la surveillance, anticiper les problèmes et garder le contrôle sur les infrastructures de ses clients.**
