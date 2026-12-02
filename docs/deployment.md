# Guide de déploiement — CertSight

> Procédure du MVP. Le contrôle automatisé des archives et la recette manuelle
> sur machines vierges sont distingués en §9 ; la tâche S06-06 reste ouverte
> tant que la recette Windows et Linux n'est pas consignée.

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
| `certsight-<version>-win-x64-setup.exe` | Windows x64 : installeur (§4.6) |
| `SHA256SUMS.txt` | Sommes de contrôle |

Les applications sont publiées en mode autonome : aucun runtime .NET n'est à installer.

Contenu d'une archive :

```text
web/                     # CertSight Web
worker/                  # CertSight Worker
migrate/certsight-migrate(.exe)
deploy/                  # Unités systemd (Linux) ou script d'installation des services (Windows)
docs/                    # Documentation correspondant à cette version
README.md
```

Vérifier l'intégrité de l'archive avant installation :

```bash
sha256sum --check --ignore-missing SHA256SUMS.txt
```

---

## 2. Préparer PostgreSQL

Sur le serveur PostgreSQL, choisir un mot de passe fort sans apostrophe ni point-virgule pour cette procédure :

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

### Prérequis système

Sur Ubuntu 24.04 minimal, installer les bibliothèques natives nécessaires aux exécutables autonomes :

```bash
sudo apt update
sudo apt install libc6 libgcc-s1 libgssapi-krb5-2 libicu74 libssl3t64 libstdc++6 zlib1g
```

Les autres distributions utilisent les paquets équivalents, notamment ICU et OpenSSL.

### 3.1. Fichiers et compte de service

```bash
sudo useradd --system --home /opt/certsight --shell /usr/sbin/nologin certsight
sudo mkdir -p /opt/certsight /etc/certsight /var/lib/certsight/keys
sudo tar -xzf certsight-<version>-linux-x64.tar.gz -C /opt/certsight
sudo chown -R certsight:certsight /var/lib/certsight
sudo chmod 700 /var/lib/certsight/keys
```

### 3.2. Configuration

Créer `/etc/certsight/certsight.env` (lisible uniquement par root et le service) :

```bash
ConnectionStrings__CertSight='Host=<serveur>;Port=5432;Database=certsight;Username=certsight;Password=<mot-de-passe-fort>'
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

Placer un reverse proxy HTTPS (Nginx, Caddy ou Apache) **sur la même machine** devant `http://127.0.0.1:5000`. Il doit conserver l'en-tête `Host` d'origine et transmettre `X-Forwarded-For` et `X-Forwarded-Proto` ; CertSight ne fait confiance à ces en-têtes que depuis le proxy local. Le support des connexions WebSocket est requis par Blazor Interactive Server.

---

## 4. Installation sous Windows (services)

L'installeur `certsight-<version>-win-x64-setup.exe` automatise §4.1 à §4.4 :
voir §4.6. Procédure manuelle avec l'archive, dans une console PowerShell
administrateur :

### 4.1. Fichiers

```powershell
New-Item -ItemType Directory -Force C:\CertSight, C:\ProgramData\CertSight\keys | Out-Null
Expand-Archive .\certsight-<version>-win-x64.zip -DestinationPath C:\CertSight
```

### 4.2. Configuration

Les variables sont définies au niveau machine, donc lisibles par les services :

```powershell
$cs = 'Host=<serveur>;Port=5432;Database=certsight;Username=certsight;Password=<mot-de-passe-fort>'
[Environment]::SetEnvironmentVariable("ConnectionStrings__CertSight", $cs, "Machine")
[Environment]::SetEnvironmentVariable("DataProtection__KeysPath", "C:\ProgramData\CertSight\keys", "Machine")
```

Restreindre le dossier aux administrateurs et à `LocalSystem`, compte utilisé par les services installés ci-dessous :

```powershell
icacls C:\ProgramData\CertSight\keys /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F'
```

### 4.3. Base de données

```powershell
C:\CertSight\migrate\certsight-migrate.exe --connection $cs
```

### 4.4. Services

Le script fourni crée (ou met à jour) les services `CertSightWeb` et `CertSightWorker` en démarrage automatique, configure leur redémarrage après 5 s en cas d'arrêt inattendu, puis les démarre :

```powershell
C:\CertSight\deploy\install-services.ps1 -InstallDir C:\CertSight -Urls https://0.0.0.0:443
```

Le script refuse l'installation si la chaîne de connexion machine ou le dossier
de clés partagé (chemin absolu existant) manque. Un service ne voit les
variables machine créées après le démarrage de Windows qu'après un redémarrage :
le script recopie donc dans chaque service les variables de configuration
machine (noms contenant `__`, `ASPNETCORE_*`, `DOTNET_*`). Le réexécuter après
toute modification de ces variables et après une mise à jour ; `-Uninstall`
supprime les deux services sans toucher aux fichiers ni à la base.
Si les services ont été configurés depuis l'application locale, utiliser
`-PreserveConfiguration` pour conserver leur environnement et leurs adresses
d'écoute. Sans ce paramètre, les variables machine remplacent les réglages locaux.

### 4.5. HTTPS

Configurer le certificat HTTPS de Kestrel dans `C:\CertSight\web\appsettings.Production.json` (section `Kestrel:Certificates:Default`), ou placer CertSight derrière IIS / un reverse proxy local configuré comme en §3.5.

### 4.6. Installeur

Prérequis : la base PostgreSQL de §2. Exécuter
`certsight-<version>-win-x64-setup.exe` en administrateur et renseigner :

1. le dossier d'installation (par défaut `C:\CertSight`) ;
2. la connexion PostgreSQL (serveur, port, base, utilisateur, mot de passe) ;
3. les adresses d'écoute (par défaut `https://0.0.0.0:443`) et le certificat
   PFX avec son mot de passe. Le fichier PFX reste à son emplacement : le
   placer dans un dossier réservé aux administrateurs. Derrière un reverse
   proxy local (§4.5), indiquer `http://127.0.0.1:5000` sans certificat.

L'installeur arrête les services existants, applique les migrations (il
s'interrompt sans rien modifier si la base est injoignable), copie les
fichiers, définit les variables machine de §4.2 (dossier de clés
`C:\ProgramData\CertSight\keys` restreint comme en §4.2, s'il n'existe pas),
puis exécute `install-services.ps1`. Le journal d'installation est écrit dans
`%TEMP%\Setup Log *.txt`.

L'installeur livre aussi `server\CertSight-Serveur.exe` et crée les raccourcis
**CertSight Serveur** sur le bureau commun et dans le menu Démarrer. Son lancement
demande une élévation Windows ; aucune connexion MSP n'est nécessaire.

Après l'installation :

1. Lancer **CertSight Serveur** depuis le serveur Windows. Le **Tableau de bord**
   affiche en temps réel (mesure toutes les 5 secondes, graphiques sur
   5 minutes) l'état des services, leur processeur et leur mémoire, l'activité
   du Worker, la latence PostgreSQL, les contrôles en attente, la taille de la
   base et les migrations en attente. **Suspendre** arrête les mesures ; elles
   sont aussi suspendues quand la fenêtre est réduite.
2. Dans **Services**, consulter l'état, démarrer ou arrêter le serveur, ou
   redémarrer séparément le Web et le Worker. Fermer la fenêtre ne les arrête pas.
3. Dans **Worker**, demander un cycle, une pause,
   une reprise ou une purge. Ces ordres sont stockés en base et nécessitent
   un Worker démarré ; les boutons de démarrage/arrêt utilisent les services Windows.
4. Dans **Configuration**, choisir le service, **Charger**, arrêter le service,
   modifier les lignes `Section__Cle=valeur`, puis **Enregistrer** et le
   redémarrer. Les valeurs sont celles de l'environnement propre au service,
   prioritaires sur ses fichiers JSON. Les secrets sont visibles dans cet éditeur
   local ; protéger aussi les clés de registre des services et les sauvegardes.
   Garder la même connexion PostgreSQL et les mêmes réglages réseau communs
   dans les deux services. Les adresses d'écoute du Web ont leurs propres
   boutons de lecture et d'enregistrement ; vérifier certificat et pare-feu.
5. Utiliser **Réseau** pour la politique d'accès privé, **HTTPS** pour le certificat
   local (§8) et **Journaux** pour consulter les événements Windows Application
   (sources `CertSight.Web`, `CertSight.Worker`, `CertSight Serveur`).

L'application lit les fichiers JSON et l'environnement du service Web pour ses
opérations en base et HTTPS, pas les variables héritées de son raccourci.
Elle est réservée à l'installation locale ; elle ne fournit aucune API distante.
Sous Linux, les opérations système restent effectuées localement avec systemd
et la configuration de déploiement ; aucune interface Web ne les remplace.

**Mise à jour** : fermer la console locale, puis exécuter l'installeur de la
nouvelle version. L'installeur refuse de remplacer une console encore ouverte.
Laisser le mot
de passe PostgreSQL vide conserve la configuration des services et leurs
adresses d'écoute, y compris les changements réalisés dans l'application locale.
La migration utilise alors la connexion effective du service Web.
Renseigner une nouvelle connexion réapplique les variables machine aux services ;
sauvegarder auparavant selon §7.

**Désinstallation** : *Paramètres → Applications → CertSight*. Les services et
les fichiers sont supprimés ; la base, le dossier de clés et les variables
machine sont conservés.

**Installation silencieuse** (les mots de passe apparaissent dans la ligne de
commande : réserver cet usage à un outil de déploiement) :

```powershell
.\certsight-<version>-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART `
  /DIR="C:\CertSight" /DBHOST=<serveur> /DBPORT=5432 /DBNAME=certsight /DBUSER=certsight `
  /DBPASSWORD=<mot-de-passe-fort> /URLS=https://0.0.0.0:443 `
  /CERTPATH="C:\ProgramData\CertSight\certificat.pfx" /CERTPASSWORD=<mot-de-passe-pfx>
```

Code de sortie `0` : installation réussie ; `7` : base injoignable ou
paramètre invalide (rien n'est modifié) ; `1` : services non installés
(voir le journal).

L'installeur n'est pas signé : Windows SmartScreen peut demander une
confirmation. Vérifier son empreinte dans `SHA256SUMS.txt` (§1).

---

## 5. Premier démarrage

1. Ouvrir l'URL de CertSight dans un navigateur.
2. Créer le compte MSP et son administrateur via l'écran d'inscription. Ce premier compte est le propriétaire de l'installation : dès sa création, l'écran d'inscription disparaît et les autres utilisateurs se créent depuis **Utilisateurs**.
3. Seulement si l'instance doit héberger plusieurs MSP indépendants : ouvrir la création de comptes MSP depuis **Paramètres → Inscription au service CertSight**, avec l'administrateur du compte propriétaire. Avant tout choix enregistré, `Registration__Enabled=false` bloque aussi la création du premier compte : laisser cette option activée pour le premier démarrage.
4. Configurer le serveur SMTP et les destinataires par organisation, puis envoyer un e-mail de test depuis les paramètres. Actualiser la page pour suivre son état ; le Worker doit être actif.

---

## 6. Mise à jour

1. Sauvegarder la base de données (voir §7).
2. Arrêter les services Web et Worker.
3. Remplacer les dossiers `web/`, `worker/`, `migrate/`, `deploy/` et, sous Windows, `server/` par ceux de la nouvelle version.
4. Exécuter `certsight-migrate` (voir §3.3 ou §4.3).
5. Redémarrer les services.

---

## 7. Sauvegarde

À sauvegarder régulièrement :

- La base PostgreSQL : `pg_dump -Fc -U certsight certsight > certsight-<date>.dump`
- Le dossier des clés Data Protection (`/var/lib/certsight/keys` ou `C:\ProgramData\CertSight\keys`). **Sans ces clés, les mots de passe SMTP enregistrés ne peuvent plus être déchiffrés.**
- Le fichier de configuration (`/etc/certsight/certsight.env` ou les variables d'environnement machine).
- Sous Windows, les valeurs `Environment` des clés
  `HKLM\SYSTEM\CurrentControlSet\Services\CertSightWeb` et `CertSightWorker`,
  ainsi que `ImagePath` du Web : les modifications de la console locale y sont
  enregistrées, pas dans les variables machine. Ces sauvegardes contiennent des
  secrets et doivent être protégées comme la configuration.

---

## 8. Référence de configuration

Configuration standard ASP.NET Core : `appsettings.json`, puis `appsettings.{Environment}.json`, puis variables d'environnement (`Section__Cle`, par exemple `Monitoring__PollInterval`). Les services Web et Worker doivent partager la **même** chaîne de connexion.

| Clé | Projet | Défaut | Rôle |
|---|---|---|---|
| `ConnectionStrings:CertSight` | Web, Worker | — | Chaîne de connexion PostgreSQL (obligatoire) |
| `Registration:Enabled` | Web | `true` | Valeur initiale de l'écran d'inscription. L'administrateur du serveur peut ensuite l'activer ou le désactiver dans l'interface ; la création publique après le premier compte reste un réglage distinct |
| `DataProtection:KeysPath` | Web, Worker | — | Chemin absolu du dossier partagé des clés Data Protection ; obligatoire pour enregistrer les paramètres SMTP ; variable `DataProtection__KeysPath` |
| `LocalHttps:Enabled` | Web | `false` | Active le certificat auto-signé local de Kestrel ; gestion depuis l'onglet **HTTPS** de l'application locale Windows |
| `LocalHttps:CertificatePath` | Web | — | Chemin absolu du fichier PFX local ; dossier inscriptible par le Web, hors du dossier public |
| `LocalHttps:Password` | Web | — | Mot de passe du PFX, au moins 12 caractères, fourni par configuration protégée ou variable `LocalHttps__Password` ; ne pas le modifier sans remplacer le PFX |
| `LocalHttps:Hosts` | Web | `["localhost"]` | Noms DNS et adresses IP du certificat initial ; tableau ASP.NET Core (`LocalHttps__Hosts__0`, etc.). Ensuite, les noms se modifient dans l'application locale |
| `Monitoring:PollInterval` | Worker | `00:00:15` | Fréquence de recherche des contrôles et notifications à traiter |
| `Monitoring:HeartbeatInterval` | Worker | `00:00:10` | Signe de vie du Worker, y compris pendant un cycle long ; délai de prise en compte des ordres de la console |
| `Monitoring:CheckTimeout` | Web, Worker | `00:00:15` | Délai maximum d'un contrôle ou d'une tentative SMTP |
| `Monitoring:DnsServers` | Web, Worker | `[]` | Résolveurs des contrôles DNS : adresses IP, avec port facultatif (`1.1.1.1`, `192.168.1.1:53`, `[2606:4700:4700::1111]:53`). Liste vide : résolveurs du système |
| `Monitoring:MaxParallelChecks` | Web, Worker | `8` | Nombre de domaines contrôlés simultanément par processus, toutes demandes confondues ; limite aussi les envois SMTP simultanés par Worker |
| `Monitoring:RdapBootstrapUrl` | Web, Worker | `https://data.iana.org/rdap/dns.json` | Liste IANA des serveurs RDAP par extension (cache 24 h) |
| `Monitoring:RdapBaseUrl` | Web, Worker | `https://rdap.org/domain/` | Serveur RDAP de repli si le registre de l'extension ne répond pas |
| `Monitoring:RetentionPeriod` | Worker | `90.00:00:00` | Durée de conservation par défaut de l'historique et des notifications envoyées (`00:00:00` = illimitée) ; personnalisable ou désactivable par compte dans **Paramètres** |
| `Monitoring:AllowPrivateAddresses` | Web, Worker | `false` | Valeur initiale de l'autorisation des adresses privées et réservées ; modification en base uniquement depuis l'application locale Windows, avec confirmation (voir [security.md](security.md#32-validation-des-adresses-après-résolution)) |

L'intervalle, les types de contrôle, les notifications d'alerte et la rétention se règlent par compte MSP dans **Paramètres**. L'inscription au service se gère également dans le Web, par le compte propriétaire. La politique réseau se gère uniquement localement. Les réglages enregistrés en base priment sur leurs valeurs de configuration et s'appliquent sans redémarrage au Web et au Worker. Sans réglage enregistré, conserver les mêmes valeurs `Monitoring:AllowPrivateAddresses` dans les deux processus. Les paramètres techniques se modifient au déploiement ou dans l'application locale Windows, avec redémarrage des services concernés.

Le Worker doit pouvoir joindre les domaines surveillés (TCP, port du domaine), un résolveur DNS, les serveurs RDAP en HTTPS et le serveur SMTP configuré. Les connexions RDAP sont directes, sans proxy HTTP système, et leurs URL configurées doivent être HTTPS sans identifiants. Le certificat SMTP doit être reconnu par le système.

Le dossier de clés doit être lisible et inscriptible par les comptes de service Web et Worker, et protégé contre les autres utilisateurs. Sous Linux, les clés ne sont pas chiffrées par défaut : protéger aussi leurs sauvegardes. Sous Windows, elles sont protégées par DPAPI à l'échelle de la machine : les services qui partagent ces clés doivent fonctionner sur cette machine. Après restauration sur une autre machine, utiliser un nouveau dossier de clés vide et ressaisir les mots de passe SMTP ; conserver la sauvegarde du trousseau d'origine. Activer ou changer ce dossier peut invalider les sessions Web existantes.

### Certificat HTTPS local

Pour une installation locale sans reverse proxy, le Web peut générer son propre
certificat auto-signé au premier démarrage, puis l'administrateur Windows peut
le renouveler depuis l'application locale.
Ce mode est désactivé par défaut et ne remplace pas le certificat d'un proxy.

1. Créer un dossier réservé au compte de service Web. Sous Linux, utiliser
   `/var/lib/certsight/tls` avec propriétaire `certsight` et permissions `700` ;
   sous Windows, utiliser `C:\ProgramData\CertSight\tls` avec les mêmes ACL
   restrictives que le dossier de clés (§4.2).
2. Dans la configuration du Web, définir `LocalHttps__Enabled=true`,
   `LocalHttps__CertificatePath` vers `server.pfx` dans ce dossier,
   `LocalHttps__Password` avec un secret fort d'au moins 12 caractères et
   `LocalHttps__Hosts__0` avec le nom utilisé pour ouvrir CertSight
   (par exemple `certsight.local`). Ajouter les autres noms ou IP avec les
   indices suivants. Aucun accès DNS ou réseau n'est effectué pour ces noms.
3. Configurer `ASPNETCORE_URLS=https://0.0.0.0:5443` et ouvrir ce port si
   nécessaire. Retirer les anciens réglages explicites de certificat Kestrel
   pour ne conserver qu'une source de configuration. Redémarrer le Web.
   Sous Windows, réexécuter le script d'installation des services (§4.4)
   avec `-Urls https://0.0.0.0:5443` après modification des variables machine.
4. Le fichier PFX est créé s'il manque (RSA 2048, usage serveur TLS, validité
   initiale de 365 jours). Depuis le serveur Windows,
   ouvrir **CertSight Serveur → HTTPS → Consulter le certificat**, vérifier l'empreinte
   par un canal de confiance, exporter le `.cer` public et l'importer
   dans le magasin de confiance du poste. Le navigateur signale initialement
   que le certificat est auto-signé.
5. Arrêter le Web dans **Services**, ajuster les noms DNS/IP et la validité
   (1 à 397 jours) dans **HTTPS**, confirmer **Générer / renouveler**, puis
   démarrer le Web. Le nouveau certificat est chargé au démarrage.
   Réimporter le certificat public sur les postes après chaque renouvellement.

La console affiche les dates, les SAN et l'empreinte SHA-256 dans **HTTPS**
(**Consulter le certificat**).
Le renouvellement est manuel. Le PFX
chiffré reste sur le serveur et seule la partie publique est exportable.
Sous Linux, les nouveaux fichiers PFX ont les permissions `600`. Sauvegarder
le PFX et son mot de passe séparément ; le Worker n'en a pas besoin.
Sous Windows, le profil du compte de service Web doit être disponible :
Schannel utilise une clé importée dans ce profil, supprimée à la libération
du certificat. Après un arrêt brutal, vérifier et supprimer les clés
temporaires éventuellement restantes selon les procédures de sécurité locales.
Un PFX existant illisible ou un mot de passe incorrect bloque explicitement
le démarrage au lieu de remplacer silencieusement le certificat.
Les modifications techniques de `LocalHttps` nécessitent un redémarrage.
Avec plusieurs instances Web, chaque instance doit gérer son propre fichier.
Sous Linux, remplacer le PFX localement pendant l'arrêt du Web puis redémarrer
le service ; aucune gestion de certificat n'est exposée dans le navigateur.

### Erreur « le dossier des clés Data Protection n'est pas configuré »

Cette erreur indique que `DataProtection:KeysPath` est absent ou vide dans la
configuration **effective du Web**. Ce n'est ni un problème de serveur SMTP ni
un dossier à saisir dans le formulaire. ASP.NET Core peut utiliser un trousseau
par défaut pour les cookies du Web, mais ce trousseau n'est pas nécessairement
partagé avec le Worker : CertSight refuse donc l'enregistrement SMTP.

1. Créer et protéger le dossier de clés selon §3.1 (Linux) ou §4.1–§4.2 (Windows).
2. Définir `DataProtection__KeysPath` avec le même chemin absolu dans les deux
   services, selon §3.2 ou §4.2. Sous Linux, une variable exportée dans votre
   terminal n'est pas transmise aux services systemd : utiliser
   `/etc/certsight/certsight.env`. En développement, suivre
   [development.md §2.3](development.md#23-configurer-la-chaîne-de-connexion-et-les-clés-partagées).
3. Redémarrer Web et Worker. Sous Windows, après modification des variables
   machine, redémarrer la machine si les services ne reçoivent pas les nouvelles
   valeurs. Un terminal déjà ouvert ne les reçoit pas automatiquement non plus.
4. Ouvrir **Paramètres → Notifications → Configurer le serveur SMTP**, enregistrer
   puis envoyer un e-mail de test. Si le dossier est renseigné mais inaccessible,
   vérifier les permissions et les journaux des services ; ne pas supprimer
   d'anciennes clés pour contourner une erreur.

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

---

## 9. Validation avant publication

Le workflow CI teste les archives autonomes Linux et Windows avant que le
workflow Release puisse publier une version. Le contrôle extrait une archive,
applique deux fois le bundle sur une base jetable, démarre les exécutables en
`Production`, crée le premier MSP via HTTPS, enregistre un mot de passe SMTP
protégé et vérifie un cycle du Worker lu par le Web. Linux utilise PostgreSQL 18 ;
Windows utilise la version préinstallée du runner (actuellement 17).
Les guides sont inclus dans chaque archive. Sous Windows, la CI exécute aussi
l'installeur en mode silencieux (§4.6) : services démarrés, HTTPS, signe de vie
du Worker, mise à jour conservant la configuration, puis désinstallation. Ces
tests ne valident ni l'installation systemd, ni le reverse proxy, ni la
délivrabilité d'un serveur SMTP réel.

Avant de publier `v1.0.0`, exécuter la recette suivante **sur une machine Linux vierge
et une machine Windows vierge**, avec PostgreSQL 18 et les archives du commit
retenu :

1. Suivre §1–§4 sans SDK ni runtime .NET ; vérifier les sommes de contrôle.
2. Appliquer le bundle, puis l'appliquer de nouveau : aucune migration restante.
3. Installer les services, ouvrir l'interface via HTTPS, créer le premier MSP
   et son administrateur ; vérifier que l'inscription publique se ferme.
4. Configurer SMTP, les destinataires et envoyer un e-mail de test ; constater
   sa réception. Ajouter un domaine de démonstration selon [demo.md](demo.md)
   et constater les contrôles automatiques, l'historique et l'alerte.
5. Redémarrer la machine : Web et Worker repartent automatiquement, la
   configuration et les mots de passe SMTP restent utilisables.
6. Sauvegarder puis restaurer la base et les clés sur la même machine selon §7 ;
   vérifier la connexion et un nouvel e-mail de test.
7. Consigner dans [#47](https://github.com/Miiraak/CertSight/issues/47) le commit,
   les versions du système et de PostgreSQL, les archives et leurs empreintes,
   les résultats et les corrections éventuelles (aucun secret ni donnée client).
   Fermer S06-06 seulement après les deux recettes réussies.

Après fusion du commit validé dans `main` et CI verte, lancer le workflow
Release avec la version `1.0.0` selon [CONTRIBUTING.md](../CONTRIBUTING.md).
Il compile les deux archives et l'installeur, inclut le bundle et les guides,
calcule `SHA256SUMS.txt`, crée le tag `v1.0.0` et publie la release GitHub.
Vérifier la présence des quatre fichiers (§1), puis clôturer
[#50](https://github.com/Miiraak/CertSight/issues/50) et le jalon Sprint 06.
