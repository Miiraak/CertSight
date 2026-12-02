# CertSight

[![CI](https://github.com/Miiraak/CertSight/actions/workflows/ci.yml/badge.svg)](https://github.com/Miiraak/CertSight/actions/workflows/ci.yml)
[![Documentation](https://github.com/Miiraak/CertSight/actions/workflows/docs.yml/badge.svg)](https://github.com/Miiraak/CertSight/actions/workflows/docs.yml)

Plateforme **self-hosted** de supervision des certificats SSL/TLS, des enregistrements DNS et des noms de domaine, conçue pour les MSP, prestataires informatiques et hébergeurs qui gèrent l'infrastructure de plusieurs clients.

**Statut : fonctionnalités du MVP implémentées, validation de livraison en cours.** La publication `v1.0.0` reste conditionnée à la validation du déploiement Windows/Linux (voir [roadmap §2.2](docs/ROADMAP.md#22-jalon-mvp--fin-du-sprint-06-v100)). Le but est d'être alerté avant qu'un certificat ou un domaine n'expire, depuis une interface unique et avec une séparation stricte des données entre clients.

## Fonctionnalités

Livré :

- Surveillance **SSL/TLS** : validité, expiration, chaîne de confiance, correspondance du nom d'hôte.
- Surveillance **DNS** : enregistrements A, AAAA, CNAME, MX, NS, comparaison avec le contrôle précédent.
- Surveillance des **noms de domaine** (RDAP) : registrar, date d'expiration.
- **Alertes** avec sévérités, tableau de bord et historique (rétention configurable).
- **Notifications par e-mail** : serveur SMTP par MSP et destinataires par organisation.
- **Multi-clients** : un compte MSP, plusieurs organisations, rôles et isolation des données.
- **Worker** de surveillance autonome, avec bannière d'état en direct.
- **Administration locale Windows** : `CertSight-Serveur.exe`, tableau de bord en temps réel, démarrage/arrêt des services, ordres Worker, configuration technique, réseau, HTTPS et journaux. Le Web conserve uniquement l'état synthétique et le diagnostic des modules.
- Vérifications immédiates et paramètres par compte.

À venir : la suite de la [roadmap](docs/ROADMAP.md).

## Démarrage rapide

Prérequis : SDK .NET 10, Docker (pour PostgreSQL).

```bash
git clone https://github.com/Miiraak/CertSight.git
cd CertSight
docker compose up -d                 # PostgreSQL 18 (certsight / certsight)
dotnet tool restore
dotnet dev-certs https --trust
CS="Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight"
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Web
dotnet user-secrets set "ConnectionStrings:CertSight" "$CS" --project src/CertSight.Worker
KEYS="$HOME/.certsight/keys"
mkdir -p "$KEYS" && chmod 700 "$KEYS"
dotnet user-secrets set "DataProtection:KeysPath" "$KEYS" --project src/CertSight.Web
dotnet user-secrets set "DataProtection:KeysPath" "$KEYS" --project src/CertSight.Worker
dotnet run --project src/CertSight.Web      # terminal 1
dotnet run --project src/CertSight.Worker   # terminal 2
```

Ouvrir `https://localhost:7117/Account/Register` pour créer le compte MSP, puis suivre [docs/tester.md](docs/tester.md) pour ajouter des domaines de démonstration (`badssl.com`, `unknown.nothere.no`…) et vérifier chaque contrôle.

Les commandes ci-dessus utilisent Bash sous Linux. Sous Windows, suivre les commandes PowerShell de [development.md §2.3](docs/development.md#23-configurer-la-chaîne-de-connexion-et-les-clés-partagées). Le dossier de clés doit être identique pour les deux projets : sans lui, l'enregistrement SMTP est refusé pour éviter un mot de passe indéchiffrable par le Worker.

## Tests

```bash
dotnet test --filter-not-trait "Category=Integration" --ignore-exit-code 8   # unitaires
dotnet test --ignore-exit-code 8                                              # tous (PostgreSQL requis)
```

## Documentation

L'index complet est dans [docs/README.md](docs/README.md).

| Je veux… | Document |
|---|---|
| Installer et tester pas à pas | [docs/tester.md](docs/tester.md) |
| Utiliser l'application | [docs/guide-utilisateur.md](docs/guide-utilisateur.md) |
| Déployer en production | [docs/deployment.md](docs/deployment.md) |
| Comprendre l'architecture | [docs/architecture.md](docs/architecture.md) |
| Connaître les exigences de sécurité | [docs/security.md](docs/security.md) |
| Développer et lancer les tests | [docs/development.md](docs/development.md) |
| Voir ce qui est prévu | [docs/ROADMAP.md](docs/ROADMAP.md) |
| Lire le cahier de conception | [docs/conception.md](docs/conception.md) |

## Contribuer et sécurité

- [CONTRIBUTING.md](CONTRIBUTING.md) : branches, commits, pull requests, releases.
- [SECURITY.md](SECURITY.md) : signaler une vulnérabilité (ne pas ouvrir d'issue publique).

## Technologies

C#, .NET 10, Blazor (rendu serveur), Entity Framework Core, PostgreSQL 18, xUnit v3.
