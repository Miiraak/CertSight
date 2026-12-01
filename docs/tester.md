# Tester CertSight — marche à suivre

Cette procédure unique part de zéro et vérifie, dans l'ordre : l'installation locale, les contrôles SSL/TLS, DNS et nom de domaine, les alertes, le Worker et la console serveur. Comptez une vingtaine de minutes.

- [1. Prérequis](#1-prérequis)
- [2. Démarrer l'application](#2-démarrer-lapplication)
- [3. Créer le compte et l'organisation](#3-créer-le-compte-et-lorganisation)
- [4. Ajouter les domaines de démonstration](#4-ajouter-les-domaines-de-démonstration)
- [5. Vérifier les résultats](#5-vérifier-les-résultats)
- [6. Tester le Worker et la console serveur](#6-tester-le-worker-et-la-console-serveur)
- [7. Tester un domaine interne](#7-tester-un-domaine-interne)
- [8. Lancer les tests automatisés](#8-lancer-les-tests-automatisés)

---

## 1. Prérequis

- SDK .NET 10, Docker (pour PostgreSQL) et un accès Internet sortant (TCP 443, DNS, HTTPS vers les serveurs RDAP).
- Dépôt cloné et restauré, certificat de développement approuvé : voir [development.md §2](development.md#2-mise-en-place) (`dotnet tool restore`, `dotnet restore`, `dotnet dev-certs https --trust`).

---

## 2. Démarrer l'application

1. Démarrer PostgreSQL, puis définir la chaîne de connexion et le dossier de clés partagé du Web et du Worker (voir [development.md §2.2 et §2.3](development.md#22-démarrer-postgresql)). Le dossier de clés est nécessaire pour enregistrer les paramètres SMTP.
2. Lancer le Web en environnement `Development` : il applique les migrations au démarrage.

   ```bash
   dotnet run --project src/CertSight.Web
   ```

3. Dans un second terminal, lancer le Worker :

   ```bash
   dotnet run --project src/CertSight.Worker
   ```

Le Web écoute sur `https://localhost:7117`. Hors `Development`, appliquer les migrations avec `dotnet ef database update --project src/CertSight.Infrastructure --startup-project src/CertSight.Web`.

Le Worker doit tourner en permanence : sans lui, aucune vérification automatique n'a lieu (seules les vérifications immédiates depuis l'interface fonctionnent). Le Web et le Worker doivent pouvoir joindre les domaines surveillés (TCP sur le port du domaine) et disposer d'un résolveur DNS.

---

## 3. Créer le compte et l'organisation

1. Ouvrir `https://localhost:7117/Account/Register` et créer le compte MSP et son administrateur (mot de passe de 12 caractères minimum, avec majuscule, minuscule, chiffre et caractère spécial).
2. Menu **Organisations → Nouvelle organisation** : créer une organisation de test, par exemple « Démo ».

---

## 4. Ajouter les domaines de démonstration

Le site [badssl.com](https://badssl.com) publie volontairement des serveurs HTTPS aux certificats défectueux : ils permettent de vérifier que chaque statut et chaque alerte s'affiche correctement.

Pour chaque nom d'hôte du tableau, avec le port **443** : **Domaines → Nouveau domaine**, choisir l'organisation « Démo », puis **Ajouter**.

| Nom d'hôte | Situation simulée | Résultat SSL attendu | Alerte attendue |
|---|---|---|---|
| `badssl.com` | Certificat valide (référence) | **Valide** | Aucune alerte SSL |
| `expired.badssl.com` | Certificat expiré | **Expiré** | Expiration du certificat (Critique) et certificat invalide (Critique) |
| `wrong.host.badssl.com` | Certificat émis pour un autre nom d'hôte | **Invalide** (nom d'hôte non couvert) | Certificat invalide (Critique) |
| `self-signed.badssl.com` | Certificat auto-signé | **Invalide** (chaîne non fiable) | Certificat invalide (Critique) |
| `untrusted-root.badssl.com` | Autorité de certification racine inconnue | **Invalide** (chaîne non fiable) | Certificat invalide (Critique) |
| `unknown.nothere.no` | Domaine inexistant : hôte injoignable | **Injoignable** | Échecs répétés (Avertissement) après 3 contrôles consécutifs |

---

## 5. Vérifier les résultats

1. Dans **Domaines**, cliquer sur **Tout vérifier maintenant**.
2. Attendre quelques secondes, puis recharger la liste des domaines, l'accueil et la page **Alertes**.
3. Comparer avec le tableau du §4.
4. Ouvrir la page d'un domaine pour lire le détail des trois panneaux (certificat, nom de domaine, DNS).

Ce que l'on observe pour chaque contrôle :

- **DNS** : les cinq domaines `badssl.com` affichent leurs enregistrements `A` (et `AAAA` selon le cas). Pour `unknown.nothere.no`, le DNS répond « domaine inexistant » : le contrôle réussit avec **0 enregistrement**, c'est normal.
- **Nom de domaine (RDAP)** : les cinq domaines `badssl.com` partagent le même domaine enregistré (`badssl.com`) : une seule interrogation RDAP, avec le registrar et la date d'expiration. Pour `unknown.nothere.no`, le contrôle est en **échec** (« Le registre RDAP… ne connaît pas nothere.no ») : un message d'erreur clair remplace les dates.
- **Injoignable** : le SSL de `unknown.nothere.no` échoue avec un message d'erreur sur la page du domaine. L'alerte « Échecs répétés » n'apparaît qu'au troisième échec consécutif : cliquer trois fois sur **Tout vérifier** sur la page du domaine.

Les statuts et les alertes sont décrits dans le [guide utilisateur](guide-utilisateur.md#2-piloter-la-surveillance).

---

## 6. Tester le Worker et la console serveur

1. Ajouter un nouveau domaine (par exemple `sha256.badssl.com`) sans cliquer sur un bouton de vérification : le Worker le contrôle de lui-même à son prochain passage (15 secondes au plus), puisqu'il n'a jamais été vérifié.
2. Arrêter le Worker (Ctrl+C) : la bannière **Surveillance automatique inactive** apparaît en 30 secondes au moins, 45 au plus. Le relancer : elle disparaît seule, sans recharger la page.
3. Dans le Web, ouvrir **État du service** et lancer le diagnostic. Vérifier l'absence de commandes de service, de réglage réseau et de gestion de certificat.
4. Sur le serveur Windows installé, lancer le raccourci **CertSight Serveur** et accepter l'élévation. Dans **Worker**, demander un cycle, une pause puis une reprise ; observer la bannière Web. Dans **Services**, arrêter et redémarrer le Worker. Vérifier que fermer l'application locale n'arrête pas les services. Avec `dotnet run` ou sous Linux, gérer les processus localement, jamais depuis le Web.
5. Dans l'application locale, **Redémarrer** arrête puis démarre réellement le service choisi. Avec `dotnet run`, arrêter et relancer le processus dans son terminal (voir [deployment.md](deployment.md)).

---

## 7. Tester un domaine interne

Un nom d'hôte qui se résout vers une adresse privée (`192.168.x.x`, `10.x.x.x`, `127.0.0.1`…) est refusé par la garde anti-SSRF et apparaît **Injoignable** avec le message « adresse privée ou réservée ». Pour surveiller des services internes sur un réseau de confiance, l'administrateur Windows ouvre **CertSight Serveur → Réseau**, confirme le risque et clique sur **Autoriser les réseaux privés**. Le réglage s'applique à tous les comptes MSP, au Web et au Worker, sans redémarrage. Le bloquer après le test. Sous Linux, utiliser la configuration locale décrite dans [deployment.md §8](deployment.md#8-référence-de-configuration).

---

## 8. Lancer les tests automatisés

Les tests automatisés ne dépendent pas d'Internet (serveurs TLS locaux, résolveurs DNS simulés, réponses RDAP enregistrées). Voir [development.md §3](development.md#3-tests).

```bash
# Tous les tests (PostgreSQL requis)
dotnet test --ignore-exit-code 8

# Tests unitaires uniquement
dotnet test --filter-not-trait "Category=Integration" --ignore-exit-code 8
```
