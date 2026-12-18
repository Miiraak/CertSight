# CertSight

[![CI](https://github.com/Miiraak/CertSight/actions/workflows/ci.yml/badge.svg)](https://github.com/Miiraak/CertSight/actions/workflows/ci.yml)
[![Documentation](https://github.com/Miiraak/CertSight/actions/workflows/docs.yml/badge.svg)](https://github.com/Miiraak/CertSight/actions/workflows/docs.yml)

Plateforme **self-hosted** de supervision des certificats SSL/TLS, du DNS, des noms de domaine et des sites web, conçue pour les MSP, prestataires informatiques et hébergeurs qui gèrent l'infrastructure de plusieurs clients.

CertSight regroupe les contrôles, alertes et notifications dans une interface Web. Une installation comprend un Web, un Worker et PostgreSQL, déployés et mis à jour avec Docker Compose. Les processus Web et Worker partagent leurs données et ordres uniquement par la base de données.

## Fonctionnalités

- SSL/TLS : validité, expiration, chaîne et intermédiaires, protocole et suite négociés, clés et signatures faibles, Certificate Transparency, changement d'autorité, toutes les adresses du nom et STARTTLS pour la messagerie.
- DNS : A, AAAA, CNAME, MX, NS, TXT, CAA, SOA et DNSSEC ; sécurité de la messagerie (SPF, DMARC, DKIM, MTA-STS, TLS-RPT), CNAME pendants, cohérence CAA et délégation.
- Noms de domaine : RDAP avec repli WHOIS, expiration, statuts EPP critiques, changement de bureau d'enregistrement ou de serveurs de noms.
- Sites web : disponibilité, temps de réponse, redirections, en-têtes de sécurité et contenu attendu.
- Note globale A à F par domaine, graphiques d'évolution et seuils d'alerte réglables par compte.
- Alertes dédupliquées, tableau de bord, historique et notifications SMTP par organisation.
- Multi-clients : un compte MSP, plusieurs organisations, rôles et isolation des données.
- Recherche, pagination, import et actions groupées sur les domaines ; exports CSV.
- Administration du serveur dans le Web : état du Worker, cycle, pause, purge, redémarrage et diagnostic.

## Déploiement rapide

Prérequis : hôte Linux avec Docker Engine 24 ou plus récent, le plugin Docker Compose v2 et Nginx Proxy Manager.

```bash
mkdir -p ~/certsight && cd ~/certsight
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/compose.yaml
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/compose.secrets.yaml
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/.env.example
cp .env.example .env
chmod 600 .env
```

Dans `.env`, renseigner `POSTGRES_PASSWORD` (`<mot-de-passe-fort>`) et `CERTSIGHT_PROXY_NETWORK`, le réseau Docker externe partagé avec Nginx Proxy Manager. Lancer ensuite les conteneurs :

```bash
docker compose config --quiet
docker compose pull
docker compose up -d --wait
```

Dans Nginx Proxy Manager, publier `certsight-web` sur le port `8080` avec le support WebSocket, puis ouvrir l'URL HTTPS de CertSight pour créer le premier compte MSP. La procédure complète (HTTPS, sauvegardes, mise à jour) est dans [docs/deployment.md](docs/deployment.md).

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
| Recetter une installation | [docs/tester.md](docs/tester.md) |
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
