# CertSight

[![CI](https://github.com/Miiraak/CertSight/actions/workflows/ci.yml/badge.svg)](https://github.com/Miiraak/CertSight/actions/workflows/ci.yml)
[![Documentation](https://github.com/Miiraak/CertSight/actions/workflows/docs.yml/badge.svg)](https://github.com/Miiraak/CertSight/actions/workflows/docs.yml)

Plateforme **self-hosted** de supervision des certificats SSL/TLS, des enregistrements DNS et des noms de domaine, conçue pour les MSP, prestataires informatiques et hébergeurs qui gèrent l'infrastructure de plusieurs clients.

CertSight regroupe les contrôles, alertes et notifications dans une interface Web. Une installation comprend un Web, un Worker et PostgreSQL, déployés et mis à jour avec Docker Compose. Les processus Web et Worker partagent leurs données et ordres uniquement par la base de données.

## Fonctionnalités

- Surveillance SSL/TLS : validité, expiration, chaîne de confiance, correspondance du nom d'hôte.
- Surveillance DNS : enregistrements A, AAAA, CNAME, MX, NS et comparaison avec le contrôle précédent.
- Surveillance des noms de domaine (RDAP) : bureau d'enregistrement et date d'expiration.
- Alertes avec sévérités, tableau de bord et historique.
- Notifications par e-mail : serveur SMTP par MSP et destinataires par organisation.
- Multi-clients : un compte MSP, plusieurs organisations, rôles et isolation des données.
- Worker autonome, avec état en direct et commandes d'administration dans le Web.
- Contrôles immédiats et paramètres par compte.

## Déploiement rapide

Prérequis : hôte Linux avec Docker Engine et le plugin Docker Compose v2.

```bash
mkdir -p ~/certsight && cd ~/certsight
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/compose.yaml
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/compose.secrets.yaml
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/.env.example
cp .env.example .env
chmod 600 .env
```

Modifier le mot de passe PostgreSQL dans `.env`, puis lancer les conteneurs :

```bash
docker compose config --quiet
docker compose pull
docker compose up -d --wait
```

Avant le démarrage, définir `CERTSIGHT_PROXY_NETWORK` dans `.env` sur le réseau Docker externe partagé avec Nginx Proxy Manager. Configurer le proxy HTTPS puis ouvrir l'URL de CertSight pour créer le premier compte MSP. La procédure complète, y compris les sauvegardes et la mise à jour, est dans [docs/deployment.md](docs/deployment.md).

## Développement

Prérequis : SDK .NET 10, Docker Engine et Docker Compose v2.

```bash
git clone https://github.com/Miiraak/CertSight.git
cd CertSight
docker compose -p certsight-dev -f compose.dev.yaml up -d
dotnet tool restore
dotnet user-secrets set "ConnectionStrings:CertSight" "Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight" --project src/CertSight.Web
dotnet user-secrets set "ConnectionStrings:CertSight" "Host=localhost;Port=5432;Database=certsight;Username=certsight;Password=certsight" --project src/CertSight.Worker
ASPNETCORE_URLS=http://localhost:5136 dotnet run --no-launch-profile --project src/CertSight.Web
dotnet run --project src/CertSight.Worker
```

Le Web est disponible sur `http://localhost:5136`. Les instructions de développement et les tests sont dans [docs/development.md](docs/development.md).

## Tests

```bash
dotnet test --filter-not-trait "Category=Integration" --ignore-exit-code 8
dotnet test --ignore-exit-code 8
```

Les tests d'intégration ont besoin de PostgreSQL avec le droit `CREATEDB`. La procédure complète est dans [docs/development.md](docs/development.md).

## Documentation

| Je veux… | Document |
|---|---|
| Déployer et mettre à jour | [docs/deployment.md](docs/deployment.md) |
| Utiliser l'application | [docs/guide-utilisateur.md](docs/guide-utilisateur.md) |
| Tester les contrôles | [docs/tester.md](docs/tester.md) |
| Comprendre l'architecture | [docs/architecture.md](docs/architecture.md) |
| Connaître les exigences de sécurité | [docs/security.md](docs/security.md) |
| Développer et lancer les tests | [docs/development.md](docs/development.md) |
| Voir ce qui est prévu | [docs/ROADMAP.md](docs/ROADMAP.md) |
| Lire le cahier de conception | [docs/conception.md](docs/conception.md) |

L'index complet se trouve dans [docs/README.md](docs/README.md).

## Contribuer et sécurité

- [CONTRIBUTING.md](CONTRIBUTING.md) : branches, commits, pull requests et releases.
- [SECURITY.md](SECURITY.md) : signaler une vulnérabilité (ne pas ouvrir d'issue publique).

## Technologies

C#, .NET 10, Blazor (rendu serveur), Entity Framework Core, PostgreSQL 18, Docker Compose, xUnit v3.
