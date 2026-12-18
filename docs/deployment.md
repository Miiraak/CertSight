# Guide de déploiement — CertSight

CertSight se déploie sur un hôte Linux avec Docker Compose. La pile comprend PostgreSQL 18, un service de migration EF Core, le Web Blazor et le Worker. PostgreSQL est sur un réseau interne ; le Web et le Worker ont chacun un accès sortant pour leurs contrôles. La migration a son propre réseau de sortie isolé ; elle est éphémère et n'expose aucun port.

## 1. Prérequis

- Docker Engine 24 ou plus récent et le plugin Docker Compose v2.
- Accès sortant depuis l'hôte pour récupérer les images GHCR (`ghcr.io`, HTTPS 443).
- Accès sortant depuis les conteneurs Web et Worker : DNS (UDP/TCP 53), TLS vers les ports des domaines surveillés, HTTPS 443 pour RDAP, SMTP du serveur configuré (587, 465 ou 25), et, si les analyses correspondantes sont activées, HTTP 80 et HTTPS 443 ou 8443 pour les sites web et TCP 43 pour WHOIS.
- Aucun port entrant n'est publié en mode Nginx Proxy Manager ; en mode certificat monté, le port HTTPS choisi (`8443` par défaut, sur la boucle locale).
- Un nom DNS pointant vers l'hôte et un point de terminaison HTTPS : Nginx Proxy Manager (recommandé) ou un certificat PEM fourni pour le mode direct.
- Au moins 2 Go de mémoire disponibles ; ajuster les limites selon le nombre de domaines et de contrôles.

Les images publiées sont `ghcr.io/miiraak/certsight-web`, `ghcr.io/miiraak/certsight-worker` et `ghcr.io/miiraak/certsight-migrate`. Une release contient aussi `compose.yaml`, `compose.secrets.yaml`, `compose.tls.yaml`, `.env.example` et `upgrade-from-beta.sql`.

## 2. Préparer la configuration

```bash
mkdir -p /opt/certsight
cd /opt/certsight
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/compose.yaml
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/compose.secrets.yaml
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/compose.tls.yaml
curl -fsSLO https://github.com/Miiraak/CertSight/releases/latest/download/.env.example
cp .env.example .env
chmod 600 .env
```

Dans `.env`, choisir un mot de passe PostgreSQL long et aléatoire, puis sélectionner la version de CertSight. La configuration complète est décrite au §8. Le fichier contient un secret : limiter son accès à l'administrateur système et ne pas le joindre aux journaux.

Pour conserver le mot de passe PostgreSQL dans un fichier de secret plutôt que dans `.env`, créer un fichier protégé, puis ajouter `POSTGRES_PASSWORD_FILE=./secrets/postgres_password` dans `.env` :

```bash
mkdir -p secrets && chmod 700 secrets
(umask 077; openssl rand -hex 32 > secrets/postgres_password)
sudo chown root:1654 secrets/postgres_password
sudo chmod 640 secrets/postgres_password
export POSTGRES_PASSWORD=unused
docker compose -f compose.yaml -f compose.secrets.yaml config --quiet
```

Utiliser systématiquement les deux fichiers et garder cette variable d'environnement définie avec le mode secrets :
`docker compose -f compose.yaml -f compose.secrets.yaml ...`.
La valeur `unused` satisfait la validation Compose et est remplacée par une chaîne vide dans les quatre conteneurs ; elle n'est pas le mot de passe utilisé par PostgreSQL. Le groupe `1654` permet aux applications non root de lire le fichier monté par Compose.

## 3. Démarrer l'installation

```bash
docker compose config --quiet
docker compose pull
docker compose up -d --wait
docker compose ps
```

Compose attend que PostgreSQL soit sain, exécute ensuite le bundle de migrations, puis démarre le Web et le Worker. Les mises à jour d'image relancent le service `migrate` avant les deux applications. L'inscription est ouverte pour créer le premier compte MSP ; après la création du compte propriétaire, son administrateur contrôle l'inscription publique dans **Paramètres**.

Pour importer une base d'une bêta (v0.8.0-beta à v0.9.2-beta), la mettre d'abord à jour avec la v0.9.2-beta, puis la sauvegarder au format custom (`pg_dump -Fc`). Configurer `.env` et démarrer uniquement le nouveau PostgreSQL. Restaurer le dump dans `certsight-db`, puis exécuter `upgrade-from-beta.sql`, joint à la release. La v1 regroupe les migrations en une migration unique. Le script remplace l'historique uniquement si la base correspond exactement à la v0.9.2-beta ; sinon, il échoue sans rien modifier. Appliquer ensuite les migrations et démarrer les applications :

```bash
mkdir -p /var/backups/certsight && chmod 700 /var/backups/certsight
pg_dump -Fc -h "$OLD_PGHOST" -U "$OLD_PGUSER" "$OLD_PGDATABASE" > /var/backups/certsight/ancienne-base.dump
docker compose up -d --wait db
docker compose exec -T db sh -c 'pg_restore --no-owner --clean --if-exists -U "$POSTGRES_USER" -d "$POSTGRES_DB"' \
  < /var/backups/certsight/ancienne-base.dump
docker compose exec -T db sh -c 'psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < upgrade-from-beta.sql
docker compose run --rm migrate
docker compose up -d --wait
```

Le volume Data Protection démarre vide : les sessions existantes sont invalidées et il faut ressaisir les mots de passe SMTP. Pour les conserver, copier les anciennes clés dans `certsight-keys` uniquement si elles sont lisibles dans le conteneur Linux. Sauvegarder la base et les clés avant toute migration.

## 4. HTTPS avec Nginx Proxy Manager

Le mode recommandé termine le HTTPS dans Nginx Proxy Manager (NPM). Le Web écoute en HTTP sur le port 8080 dans son conteneur ; aucun port du Web n'est publié sur l'hôte. Compose rejoint le réseau Docker externe nommé par `CERTSIGHT_PROXY_NETWORK` (par défaut `certsight-proxy`). Ce réseau doit déjà exister. Si NPM possède déjà un réseau partagé, indiquer son nom dans `.env`; sinon, créer le réseau `certsight-proxy` et y connecter NPM avant de démarrer CertSight :

```bash
docker network create certsight-proxy
```

Dans NPM, créer un *Proxy Host* pour le nom DNS de CertSight et définir *Forward Hostname / IP* sur `certsight-web`, *Forward Port* sur `8080`. Activer *Websockets Support* (requis par Blazor Interactive Server) et *Block Common Exploits*, sélectionner le certificat TLS (par exemple Let's Encrypt), puis activer *Force SSL*, *HTTP/2* et *HSTS*. Le proxy doit conserver l'en-tête `Host` et transmettre `X-Forwarded-For` et `X-Forwarded-Proto`.

Configurer `ForwardedHeaders__KnownProxies__0` avec l'adresse source du proxy, ou `ForwardedHeaders__KnownNetworks__0` avec le sous-réseau dédié au réseau NPM. À défaut, seule la boucle locale est approuvée et le Web ne reconnaît pas le HTTPS terminé par NPM. Ne jamais approuver tous les réseaux (`0.0.0.0/0`). Le proxy doit être le seul point d'entrée public vers le Web.

Vérifier `curl -I https://<nom-dns>`, créer le compte propriétaire, se connecter et parcourir une page interactive pour confirmer que WebSockets fonctionnent.

### HTTPS direct avec des fichiers PEM montés

Utiliser ce mode uniquement si CertSight doit terminer lui-même le HTTPS. Le technicien fournit et renouvelle le certificat et la clé privée ; CertSight ne génère ni ne gère de certificats. Les anciennes options de gestion HTTPS locale ne sont plus lues et peuvent être supprimées. Placer les deux fichiers sur l'hôte, avec une clé privée lisible par l'UID `1654` du conteneur et inaccessible aux autres comptes. Ajouter dans `.env` :

```dotenv
CERTSIGHT_TLS_CERT_FILE=./tls/fullchain.pem
CERTSIGHT_TLS_KEY_FILE=./tls/privkey.pem
CERTSIGHT_HTTPS_BIND_ADDRESS=0.0.0.0
CERTSIGHT_HTTPS_PORT=8443
```

Laisser `CERTSIGHT_HTTPS_BIND_ADDRESS=127.0.0.1` si seul un proxy installé sur le même hôte doit accéder au port. Démarrer et mettre à jour ce mode en incluant l'overlay TLS à chaque commande Compose :

```bash
docker compose -f compose.yaml -f compose.tls.yaml config --quiet
docker compose -f compose.yaml -f compose.tls.yaml up -d --wait
```

Le certificat et la clé sont montés en lecture seule comme secrets Compose ; Kestrel les charge au démarrage. Inclure d'abord le certificat du serveur, puis les intermédiaires dans `fullchain.pem`. Pour une clé chiffrée, définir `CERTSIGHT_TLS_PASSWORD` dans `.env` et protéger ce fichier comme un secret. Après renouvellement, redémarrer le Web avec les mêmes fichiers Compose. Si le renouvellement a remplacé les fichiers par renommage ou a modifié un lien symbolique, recréer le conteneur avec `up -d --force-recreate web` pour rafraîchir les montages. Ne pas activer simultanément le mode TLS direct et la terminaison TLS dans NPM.

## 5. Mise à jour et retour arrière

Avant chaque mise à jour, sauvegarder la base et le volume des clés (§6). Ensuite :

```bash
docker compose pull
docker compose up -d --wait
docker compose ps
```

Pour épingler une version précise, modifier `CERTSIGHT_VERSION` dans `.env` puis relancer ces commandes. Les migrations sont appliquées avant le Web et le Worker. En cas d'échec après une migration, arrêter l'installation sans supprimer ses volumes, puis restaurer la sauvegarde et le tag précédent dans un nouveau projet Compose (§6). Ne pas démarrer une ancienne image sur un schéma plus récent.

Pour faire tourner le mot de passe PostgreSQL, arrêter les applications, puis ouvrir la console SQL :

```bash
docker compose stop web worker
docker compose exec db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
```

Dans `psql`, utiliser `\password certsight` (remplacer `certsight` par `POSTGRES_USER`) et saisir le nouveau mot de passe aux invites. Mettre ensuite à jour `POSTGRES_PASSWORD` dans `.env` ou le fichier indiqué par `POSTGRES_PASSWORD_FILE`, puis recréer les services pour qu'ils chargent la nouvelle valeur :

```bash
docker compose up -d --force-recreate db migrate web worker --wait
```

Avec l'overlay secrets, garder `POSTGRES_PASSWORD=unused` exporté dans le terminal pendant toutes les commandes Compose ; la valeur utilisée par PostgreSQL est celle du fichier secret.

## 6. Sauvegarde et restauration

Sauvegarder régulièrement **la base, le volume `certsight-keys` et `.env`**, dans un emplacement protégé. La base et le trousseau doivent être restaurés ensemble : les clés Data Protection protègent les mots de passe SMTP et les cookies.

```bash
cd /opt/certsight
mkdir -p /var/backups/certsight
chmod 700 /var/backups/certsight
umask 077
docker compose exec -T db sh -c 'pg_dump -Fc -U "$POSTGRES_USER" "$POSTGRES_DB"' > "/var/backups/certsight/certsight-$(date +%F).dump"
docker compose run --no-deps --rm -T --entrypoint tar web -czf - -C /var/lib/certsight/keys . \
  > "/var/backups/certsight/certsight-keys-$(date +%F).tar.gz"
cp .env "/var/backups/certsight/certsight-$(date +%F).env"
```

Si l'overlay secrets est utilisé, conserver une copie protégée du fichier PostgreSQL avec cette sauvegarde. Pour restaurer, arrêter l'ancien projet avec `docker compose stop` (sans effacer ses volumes). Dans un nouveau projet aux volumes vides, restaurer le fichier `.env` de la sauvegarde, son secret éventuel et le tag d'image correspondant. Restaurer ensuite la base et les clés :

```bash
export COMPOSE_PROJECT_NAME=certsight-restore
docker compose up -d --wait db
docker compose exec -T db sh -c 'pg_restore --exit-on-error --single-transaction --no-owner -U "$POSTGRES_USER" -d "$POSTGRES_DB"' \
  < /var/backups/certsight/certsight-AAAA-MM-JJ.dump
docker compose run --no-deps --rm -T --entrypoint tar web -xzf - -C /var/lib/certsight/keys \
  < /var/backups/certsight/certsight-keys-AAAA-MM-JJ.tar.gz
docker compose up -d --wait
```

Remplacer `AAAA-MM-JJ` par la date de la sauvegarde. Garder le nouveau nom de projet pour les commandes suivantes ; l'ancien projet doit rester arrêté pour éviter que deux conteneurs Web répondent au même alias du proxy. Vérifier la connexion et les données restaurées avant de retirer l'ancienne installation. Garder les copies hors du répertoire servi par le proxy.

## 7. Diagnostic

```bash
docker compose ps
docker compose logs --tail=100 web worker migrate db
docker compose exec db sh -c 'pg_isready -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
```

- Web non sain : consulter `docker compose logs web`, puis vérifier `/healthz/ready`.
- Migrations en échec : consulter `docker compose logs migrate` et vérifier la connexion PostgreSQL.
- Worker non sain : vérifier le signe de vie dans **État du service** (page **Serveur**), puis les journaux Worker et la disponibilité de PostgreSQL. Un conteneur arrêté par **Redémarrer le Worker** est relancé par Compose (`restart: unless-stopped`).
- DNS incomplet : vérifier l'accès UDP/TCP 53 des conteneurs ; au besoin configurer `Monitoring__DnsServers__0`.
- Mot de passe SMTP illisible : vérifier que Web et Worker montent le même volume `certsight-keys` et que l'UID `1654` des conteneurs peut le lire et l'écrire (`docker compose run --no-deps --rm --entrypoint ls web -ln /var/lib/certsight/keys`).
- Contrôle de santé en échec : `docker inspect --format '{{json .State.Health}}' <conteneur>` affiche les dernières sondes ; le Web répond sur `/healthz/ready`, le Worker vérifie son signe de vie.
- Site inaccessible par HTTPS : vérifier le certificat et le proxy, l'accès WebSocket, les en-têtes transférés et la liste des proxys de confiance.

## 8. Référence de configuration

Les paramètres sont définis dans `.env` et transmis aux conteneurs par Compose ; la colonne **Service** indique les conteneurs qui les utilisent (« Compose » : lu par Compose lui-même). L'alias PostgreSQL est propre au projet (`<projet>-db`) et écoute sur le port interne `5432`. La chaîne de connexion est construite à partir de ces variables pour le Web, le Worker et le bundle de migration. La valeur de configuration enregistrée en base prévaut pour l'inscription et la politique réseau.

| Variable | Défaut | Service | Rôle |
|---|---|---|---|
| `CERTSIGHT_VERSION` | `latest` | Compose | Tag commun des images Web, Worker et migration |
| `CERTSIGHT_PROXY_NETWORK` | `certsight-proxy` | Compose (web) | Réseau Docker externe partagé avec Nginx Proxy Manager ; doit exister avant le démarrage |
| `CERTSIGHT_TLS_CERT_FILE` | — | web | Chemin hôte vers le certificat PEM, avec `compose.tls.yaml` |
| `CERTSIGHT_TLS_KEY_FILE` | — | web | Chemin hôte vers la clé privée PEM correspondante, avec `compose.tls.yaml` |
| `CERTSIGHT_TLS_PASSWORD` | — | web | Mot de passe d'une clé PEM chiffrée, avec `compose.tls.yaml` |
| `CERTSIGHT_HTTPS_BIND_ADDRESS` | `127.0.0.1` | web | Adresse hôte de publication HTTPS en mode TLS direct |
| `CERTSIGHT_HTTPS_PORT` | `8443` | web | Port hôte de publication HTTPS en mode TLS direct |
| `POSTGRES_DB` | `certsight` | db, migrate, web, worker | Nom de la base PostgreSQL |
| `POSTGRES_USER` | `certsight` | db, migrate, web, worker | Rôle PostgreSQL |
| `POSTGRES_PASSWORD` | — | db, migrate, web, worker | Mot de passe PostgreSQL ; requis sauf mode secrets |
| `POSTGRES_PASSWORD_FILE` | — | db, migrate, web, worker | Chemin vers le fichier secret, avec `compose.secrets.yaml` |
| `Registration__Enabled` | `true` | web | Valeur initiale de l'écran d'inscription |
| `Monitoring__PollInterval` | `00:00:15` | worker | Intervalle de planification du Worker |
| `Monitoring__HeartbeatInterval` | `00:00:10` | worker | Intervalle de signe de vie et délai de prise en compte des ordres |
| `Monitoring__CheckTimeout` | `00:00:15` | web, worker | Délai maximal d'un contrôle ou d'une tentative SMTP |
| `Monitoring__DnsServers__0` | `127.0.0.11` | web, worker | Adresse du résolveur DNS intégré à Docker ; remplacer par l'adresse IP d'un résolveur personnalisé. Un résolveur validant DNSSEC est nécessaire pour valider les zones signées |
| `Monitoring__RdapBootstrapUrl` | `https://data.iana.org/rdap/dns.json` | web, worker | Fichier IANA de correspondance des extensions RDAP |
| `Monitoring__RdapBaseUrl` | `https://rdap.org/domain/` | web, worker | Serveur RDAP de repli |
| `Monitoring__RetentionPeriod` | `90.00:00:00` | web, worker | Rétention par défaut ; `00:00:00` signifie illimitée |
| `Monitoring__MaxParallelChecks` | `8` | web, worker | Contrôles simultanés par processus |
| `Monitoring__AllowPrivateAddresses` | `false` | web, worker | Valeur initiale de la politique réseau ; la valeur enregistrée en base prévaut |
| `ForwardedHeaders__KnownProxies__0` | Aucun | web | Adresse IP d'un proxy approuvé ; seules les adresses de boucle locale sont approuvées par défaut |
| `ForwardedHeaders__KnownNetworks__0` | Aucun | web | Sous-réseau CIDR dédié à un proxy approuvé |
| `Logging__LogLevel__Default` | `Information` | migrate, web, worker | Niveau de journalisation par défaut |
| `Logging__LogLevel__Microsoft` | `Warning` | migrate, web, worker | Niveau de journalisation Microsoft |
| `Logging__Console__FormatterName` | `simple` | migrate, web, worker | Format console lisible ; utiliser `json` pour les journaux JSON |
| `TZ` | `Etc/UTC` | tous | Fuseau horaire d'affichage et des journaux |
| `CERTSIGHT_DB_MEMORY_LIMIT` / `CERTSIGHT_DB_CPUS` | `1g` / `1.0` | db | Limites mémoire et CPU de PostgreSQL |
| `CERTSIGHT_MIGRATE_MEMORY_LIMIT` / `CERTSIGHT_MIGRATE_CPUS` | `1g` / `1.0` | migrate | Limites mémoire et CPU du service de migration |
| `CERTSIGHT_WEB_MEMORY_LIMIT` / `CERTSIGHT_WEB_CPUS` | `1g` / `2.0` | web | Limites mémoire et CPU du Web |
| `CERTSIGHT_WORKER_MEMORY_LIMIT` / `CERTSIGHT_WORKER_CPUS` | `1g` / `2.0` | worker | Limites mémoire et CPU du Worker |
| `CERTSIGHT_LOG_MAX_SIZE` | `10m` | tous | Taille maximale d'un fichier de journal Docker |
| `CERTSIGHT_LOG_MAX_FILES` | `3` | tous | Nombre de fichiers de journal conservés |

L'intervalle de contrôle, les types de contrôle, les destinataires et la rétention personnalisée se règlent par compte MSP dans **Paramètres**. Les clés Data Protection sont persistées dans le volume nommé `certsight-keys` monté en lecture-écriture au même chemin dans le Web et le Worker. Sous Linux, elles ne sont pas chiffrées au repos : protéger le volume et ses sauvegardes.

Les valeurs `Monitoring__AllowPrivateAddresses` sont identiques dans les deux processus. L'administrateur du serveur peut ensuite modifier la politique dans **Paramètres** ; l'état enregistré est partagé à l'installation et journalisé. Autoriser les adresses privées expose les réseaux internes à tous les comptes MSP.

## 9. Validation avant publication

La CI exécute les tests unitaires et d'intégration, construit les images Web, Worker et migration, analyse les vulnérabilités corrigibles élevées et critiques, valide la configuration Compose, puis démarre l'ensemble de la pile derrière un proxy Nginx HTTPS. La recette vérifie la redirection HTTPS et HSTS, le cookie `Secure`, la connexion WebSocket Blazor, la création du premier MSP, l'enregistrement d'un mot de passe SMTP protégé par Data Protection et le signe de vie du Worker. Elle valide ensuite le redémarrage idempotent, l'arrêt propre du Worker, la sauvegarde et la restauration dans un autre projet, la rotation du mot de passe PostgreSQL avec `compose.secrets.yaml`, puis le HTTPS direct avec une chaîne PEM et le refus d'une clé absente ou illisible. La procédure locale équivalente est décrite dans [development.md §4](development.md#4-ci-et-recette-compose).

La release publie les trois images multi-architecture `linux/amd64` et `linux/arm64` sur GHCR, avec SBOM et attestation de provenance. `compose.yaml`, `compose.secrets.yaml`, `compose.tls.yaml`, `.env.example` et `upgrade-from-beta.sql` sont joints à la release. La version `v1.0.0` sera publiée après la refonte complète.
