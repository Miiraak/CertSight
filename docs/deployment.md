# Guide de déploiement — CertSight

> Procédure cible du MVP. Elle sera validée sur des machines vierges au Sprint 06 (tâche S06-06 de la [roadmap](ROADMAP.md)).

CertSight est auto-hébergé. Une installation comprend :

- **PostgreSQL 18** : stockage partagé.
- **CertSight Web** : interface Blazor (ASP.NET Core / Kestrel).
- **CertSight Worker** : service de supervision en arrière-plan.
- **certsight-migrate** : outil de création et de mise à jour du schéma de base de données.

Docker n'est pas requis.

---

## 1. Télécharger une version

Chaque version publiée sur la page [Releases](https://github.com/Miiraak/CertSight/releases) contient :

| Fichier | Plateforme |
|---|---|
| `certsight-<version>-linux-x64.tar.gz` | Linux x64 |
| `certsight-<version>-win-x64.zip` | Windows x64 |
| `SHA256SUMS.txt` | Sommes de contrôle |

Les applications sont publiées en mode autonome : aucun runtime .NET n'est à installer.

Contenu d'une archive :

```text
web/                     # CertSight Web
worker/                  # CertSight Worker
migrate/certsight-migrate(.exe)
deploy/                  # Unités systemd (Linux) ou script d'installation des services (Windows)
```

Vérifier l'intégrité de l'archive avant installation :

```bash
sha256sum --check --ignore-missing SHA256SUMS.txt
```

---

## 2. Préparer PostgreSQL

Sur le serveur PostgreSQL :

```sql
CREATE ROLE certsight LOGIN PASSWORD '<mot-de-passe-fort>';
CREATE DATABASE certsight OWNER certsight;
```

Chaîne de connexion utilisée dans la suite :

```text
Host=<serveur>;Port=5432;Database=certsight;Username=certsight;Password=<mot-de-passe-fort>
```

---

## 3. Installation sous Linux (systemd)

### 3.1. Fichiers et compte de service

```bash
sudo useradd --system --home /opt/certsight --shell /usr/sbin/nologin certsight
sudo mkdir -p /opt/certsight /etc/certsight /var/lib/certsight/keys
sudo tar -xzf certsight-<version>-linux-x64.tar.gz -C /opt/certsight
sudo chown -R certsight:certsight /var/lib/certsight
```

### 3.2. Configuration

Créer `/etc/certsight/certsight.env` (lisible uniquement par root et le service) :

```bash
ConnectionStrings__CertSight=Host=<serveur>;Port=5432;Database=certsight;Username=certsight;Password=<mot-de-passe-fort>
DataProtection__KeysPath=/var/lib/certsight/keys
ASPNETCORE_URLS=http://127.0.0.1:5000
```

```bash
sudo chown root:certsight /etc/certsight/certsight.env
sudo chmod 640 /etc/certsight/certsight.env
```

### 3.3. Base de données

```bash
sudo -u certsight bash -c 'set -a; source /etc/certsight/certsight.env; /opt/certsight/migrate/certsight-migrate --connection "$ConnectionStrings__CertSight"'
```

### 3.4. Services

L'archive fournit les unités `certsight-web.service` et `certsight-worker.service` (compte `certsight`, configuration lue dans `/etc/certsight/certsight.env`, redémarrage automatique après 5 s, durcissement systemd) :

```bash
sudo cp /opt/certsight/deploy/certsight-*.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now certsight-web certsight-worker
sudo systemctl status certsight-web certsight-worker
```

### 3.5. HTTPS

Placer un reverse proxy HTTPS (Nginx, Caddy ou Apache) devant `http://127.0.0.1:5000`, en transmettant les en-têtes `X-Forwarded-For` et `X-Forwarded-Proto`. Le support des connexions WebSocket est requis par Blazor Interactive Server.

---

## 4. Installation sous Windows (services)

Dans une console PowerShell administrateur :

### 4.1. Fichiers

```powershell
New-Item -ItemType Directory -Force C:\CertSight, C:\ProgramData\CertSight\keys | Out-Null
Expand-Archive .\certsight-<version>-win-x64.zip -DestinationPath C:\CertSight
```

### 4.2. Configuration

Les variables sont définies au niveau machine, donc lisibles par les services :

```powershell
$cs = "Host=<serveur>;Port=5432;Database=certsight;Username=certsight;Password=<mot-de-passe-fort>"
[Environment]::SetEnvironmentVariable("ConnectionStrings__CertSight", $cs, "Machine")
[Environment]::SetEnvironmentVariable("DataProtection__KeysPath", "C:\ProgramData\CertSight\keys", "Machine")
```

Restreindre l'accès au dossier `C:\ProgramData\CertSight\keys` aux administrateurs et au compte des services.

### 4.3. Base de données

```powershell
C:\CertSight\migrate\certsight-migrate.exe --connection $cs
```

### 4.4. Services

Le script fourni crée (ou met à jour) les services `CertSightWeb` et `CertSightWorker` en démarrage automatique, configure leur redémarrage après 5 s en cas d'arrêt inattendu ou de redémarrage du Worker demandé depuis la console **Serveur**, puis les démarre :

```powershell
C:\CertSight\deploy\install-services.ps1 -InstallDir C:\CertSight -Urls https://0.0.0.0:443
```

Le script est réexécutable après une mise à jour ; `-Uninstall` supprime les deux services sans toucher aux fichiers ni à la base.

### 4.5. HTTPS

Configurer le certificat HTTPS de Kestrel dans `C:\CertSight\web\appsettings.Production.json` (section `Kestrel:Certificates:Default`), ou placer CertSight derrière IIS / un reverse proxy existant.

---

## 5. Premier démarrage

1. Ouvrir l'URL de CertSight dans un navigateur.
2. Créer le compte MSP et son administrateur via l'écran d'inscription. Ce premier compte est le propriétaire de l'installation : dès sa création, l'écran d'inscription disparaît et les autres utilisateurs se créent depuis **Utilisateurs**.
3. Seulement si l'instance doit héberger plusieurs MSP indépendants : ouvrir la création de comptes MSP depuis la console **Serveur** (`/admin/server`). `Registration__Enabled=false` ferme l'inscription définitivement, y compris pour le premier compte.
4. Configurer le serveur SMTP dans les paramètres du compte et envoyer un e-mail de test.

---

## 6. Mise à jour

1. Sauvegarder la base de données (voir §7).
2. Arrêter les services Web et Worker.
3. Remplacer les dossiers `web/`, `worker/`, `migrate/` et `deploy/` par ceux de la nouvelle version.
4. Exécuter `certsight-migrate` (voir §3.3 ou §4.3).
5. Redémarrer les services.

---

## 7. Sauvegarde

À sauvegarder régulièrement :

- La base PostgreSQL : `pg_dump -Fc -U certsight certsight > certsight-<date>.dump`
- Le dossier des clés Data Protection (`/var/lib/certsight/keys` ou `C:\ProgramData\CertSight\keys`). **Sans ces clés, les mots de passe SMTP enregistrés ne peuvent plus être déchiffrés.**
- Le fichier de configuration (`/etc/certsight/certsight.env` ou les variables d'environnement machine).

---

## 8. Référence de configuration

Configuration standard ASP.NET Core : `appsettings.json`, puis `appsettings.{Environment}.json`, puis variables d'environnement (`Section__Cle`, par exemple `Monitoring__PollInterval`). Les services Web et Worker doivent partager la **même** chaîne de connexion.

| Clé | Projet | Défaut | Rôle |
|---|---|---|---|
| `ConnectionStrings:CertSight` | Web, Worker | — | Chaîne de connexion PostgreSQL (obligatoire) |
| `Registration:Enabled` | Web | `true` | Autorise l'écran d'inscription : création du premier compte MSP, puis d'autres comptes si la console **Serveur** l'ouvre (`false` : la page d'inscription répond 404 dans tous les cas) |
| `DataProtection:KeysPath` | Web, Worker | — | Dossier des clés de chiffrement, prévu avec les notifications SMTP ; sans effet aujourd'hui |
| `Monitoring:PollInterval` | Worker | `00:00:15` | Fréquence de recherche des domaines à contrôler et des vérifications demandées |
| `Monitoring:HeartbeatInterval` | Worker | `00:00:10` | Signe de vie du Worker, y compris pendant un cycle long ; délai de prise en compte des ordres de la console |
| `Monitoring:CheckTimeout` | Web, Worker | `00:00:15` | Délai maximum d'un contrôle |
| `Monitoring:DnsServers` | Web, Worker | `[]` | Résolveurs des contrôles DNS : adresses IP, avec port facultatif (`1.1.1.1`, `192.168.1.1:53`, `[2606:4700:4700::1111]:53`). Liste vide : résolveurs du système |
| `Monitoring:MaxParallelChecks` | Web, Worker | `8` | Nombre de domaines contrôlés simultanément |
| `Monitoring:RdapBootstrapUrl` | Web, Worker | `https://data.iana.org/rdap/dns.json` | Liste IANA des serveurs RDAP par extension (cache 24 h) |
| `Monitoring:RdapBaseUrl` | Web, Worker | `https://rdap.org/domain/` | Serveur RDAP de repli si le registre de l'extension ne répond pas |
| `Monitoring:RetentionPeriod` | Worker | `90.00:00:00` | Durée de conservation de l'historique (`00:00:00` = illimitée) |
| `Monitoring:AllowPrivateAddresses` | Web, Worker | `false` | Désactive la garde anti-SSRF : tests et laboratoire uniquement (voir [security.md](security.md#32-validation-des-adresses-après-résolution)) |

L'intervalle entre deux contrôles d'un domaine et l'activation de chaque type de contrôle se règlent par compte MSP dans l'interface (menu **Paramètres**). Le Worker doit pouvoir joindre les domaines surveillés (TCP, port du domaine), un résolveur DNS et les serveurs RDAP en HTTPS.

Une erreur DNS « timed out or is a transient error » indique qu'une requête n'a
pas obtenu de réponse exploitable du résolveur indiqué ; elle ne prouve pas une
panne du domaine surveillé. Vérifier l'accès à ce résolveur depuis les machines
ou conteneurs du Web et du Worker (UDP et TCP, port 53 par défaut). Si les
résolveurs du système ne conviennent pas, définir les mêmes résolveurs joignables
dans les deux services, par exemple `Monitoring__DnsServers__0=1.1.1.1`, puis les
redémarrer. Une liste explicite remplace les résolveurs système, sans repli
automatique vers d'autres serveurs. Ce réglage concerne la collecte des
enregistrements DNS, pas la résolution système utilisée par TLS et RDAP.
Un contrôle DNS incomplet reste en échec pour ne pas signaler de fausses
suppressions d'enregistrements.
