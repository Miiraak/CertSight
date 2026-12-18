# Tester CertSight — marche à suivre

Cette recette vérifie une installation Docker Compose : création du compte, contrôles SSL/TLS, DNS, nom de domaine et site web, note globale, alertes, Worker et administration Web. Elle requiert un hôte Linux préparé selon [deployment.md](deployment.md) et un accès Internet sortant depuis les conteneurs. Les résultats des domaines publics dépendent de ces services externes.

- [1. Installer la pile](#1-installer-la-pile)
- [2. Créer le compte et l'organisation](#2-créer-le-compte-et-lorganisation)
- [3. Ajouter les domaines de démonstration](#3-ajouter-les-domaines-de-démonstration)
- [4. Vérifier les résultats](#4-vérifier-les-résultats)
- [5. Vérifier le site web, la note et les seuils](#5-vérifier-le-site-web-la-note-et-les-seuils)
- [6. Vérifier le Worker et l'administration Web](#6-vérifier-le-worker-et-ladministration-web)
- [7. Tester un domaine interne](#7-tester-un-domaine-interne)
- [8. Lancer les tests automatisés](#8-lancer-les-tests-automatisés)

## 1. Installer la pile

Suivre [deployment.md](deployment.md) §2 à §4 : `.env`, démarrage avec `docker compose up -d --wait`, puis Nginx Proxy Manager avec le support WebSocket. Vérifier que tous les services sont sains et que `migrate` s'est terminé avec le code 0 :

```bash
docker compose ps -a
```

Pour recetter une version non publiée, construire d'abord les images locales comme indiqué dans [development.md §4](development.md#4-ci-et-recette-compose), puis ajouter `-f compose.yaml -f compose.ci.yaml` à chaque commande Compose.

## 2. Créer le compte et l'organisation

1. Ouvrir l'URL HTTPS de CertSight, créer le compte propriétaire, puis se connecter. La page doit réagir sans rechargement complet : c'est le signe que la connexion WebSocket passe par le proxy.
2. Dans **Organisations → Nouvelle organisation**, créer une organisation de test appelée « Démo ».

## 3. Ajouter les domaines de démonstration

Les services de [badssl.com](https://badssl.com) présentent des certificats volontairement défectueux. Dans **Domaines → Importer**, coller les lignes suivantes, cliquer sur **Vérifier les lignes**, puis confirmer l'import :

```text
badssl.com;Démo
expired.badssl.com;Démo
wrong.host.badssl.com;Démo
self-signed.badssl.com;Démo
untrusted-root.badssl.com;Démo
incomplete-chain.badssl.com;Démo
tls-v1-0.badssl.com:1010;Démo
unknown.nothere.no;Démo
```

| Nom d'hôte | Situation simulée | Résultat SSL attendu |
|---|---|---|
| `badssl.com` | Certificat valide | Valide |
| `expired.badssl.com` | Certificat expiré | Expiré |
| `wrong.host.badssl.com` | Nom d'hôte non couvert | Invalide |
| `self-signed.badssl.com` | Certificat auto-signé | Invalide |
| `untrusted-root.badssl.com` | Autorité racine inconnue | Invalide |
| `incomplete-chain.badssl.com` | Intermédiaire non envoyé par le serveur (pas de téléchargement AIA) | Invalide |
| `tls-v1-0.badssl.com` (port 1010) | Serveur limité à TLS 1.0 | Configuration TLS faible ou Injoignable, selon les protocoles autorisés par l'image |
| `unknown.nothere.no` | Domaine inexistant | Injoignable |

## 4. Vérifier les résultats

1. Dans **Domaines**, cliquer sur **Tout vérifier maintenant**, puis utiliser la recherche, les filtres et le tri de la liste.
2. Ouvrir la page de chaque domaine. Vérifier la section **Analyse TLS** (protocole, suite, clé, chaîne), la section **Analyse DNS** (types lus, SOA, DNSSEC, CAA, messagerie) et la section **Enregistrement du nom de domaine** (source, bureau d'enregistrement, statuts, serveurs de noms).
3. `unknown.nothere.no` doit afficher un échec DNS ou nom de domaine, sans date estimée.
4. Relancer **Tout vérifier** sur un domaine en erreur jusqu'à trois fois : l'alerte « Échecs répétés » apparaît dans **Alertes**. La prendre en charge, puis la résoudre.
5. Cliquer sur **Exporter les domaines (CSV)** et ouvrir le fichier.

Les statuts, analyses et alertes sont décrits dans le [guide utilisateur](guide-utilisateur.md#2-piloter-la-surveillance).

## 5. Vérifier le site web, la note et les seuils

1. Dans **Paramètres**, cocher **Surveiller le site web** et enregistrer.
2. Sur `badssl.com`, cliquer sur **Vérifier le site web** : la section **Site web** affiche le code, le temps de réponse, les redirections et les en-têtes de sécurité.
3. Dans **Modifier le domaine → Analyses**, saisir un contenu attendu absent de la page (par exemple `texte-absent-certsight`), enregistrer, puis vérifier de nouveau le site : l'alerte « Contenu attendu absent » apparaît. Vider le champ, enregistrer et vérifier : l'alerte se résout.
4. Vérifier la colonne **Note** de la liste, le panneau **Note globale** et la section **Évolution** du détail, puis la **Répartition des notes** de l'accueil.
5. Dans **Paramètres**, saisir des seuils non ordonnés (par exemple 30 / 30 / 7) : l'enregistrement est refusé. Rétablir 30 / 14 / 7 et 3 échecs.

## 6. Vérifier le Worker et l'administration Web

1. Ajouter un domaine sans demander de contrôle immédiat. Le Worker le traite au prochain passage (15 secondes au plus).
2. Ouvrir le menu **État du service** (page **Serveur**) : vérifier l'état du Worker, de la base, des migrations et de la file de vérification, puis lancer un diagnostic.
3. Demander un cycle, mettre la surveillance en pause, puis la reprendre. Les actions sont appliquées par le Worker en quelques secondes.
4. Cliquer sur **Redémarrer le Worker**, puis vérifier avec `docker compose ps` que le conteneur `worker` est relancé et redevient sain.
5. Dans **Paramètres → Fonctionnalités du serveur**, vérifier la création de comptes MSP et l'accès aux réseaux privés.

## 7. Tester un domaine interne

Par défaut, la garde anti-SSRF refuse les adresses privées : un nom interne apparaît **Injoignable** avec un message d'adresse refusée. Pour superviser un serveur interne sur un réseau de confiance :

1. Se connecter avec l'administrateur du compte propriétaire.
2. Dans **Paramètres → Fonctionnalités du serveur**, cocher **Je comprends le risque d'accès aux réseaux internes.**, puis cliquer sur **Autoriser les adresses privées**.
3. Ajouter le nom interne (résolu par le DNS de l'hôte ou par `Monitoring__DnsServers__0`) et cliquer sur **Tout vérifier**.
4. Après le test, cliquer sur **Bloquer les adresses privées**.

Ce réglage s'applique à tous les comptes MSP de l'installation ; voir [security.md §3.2](security.md#32-validation-des-adresses-après-résolution).

## 8. Lancer les tests automatisés

Depuis un clone du dépôt, voir [development.md §3](development.md#3-tests) pour les prérequis PostgreSQL et [development.md §4](development.md#4-ci-et-recette-compose) pour la recette Compose automatisée.

```bash
# Tous les tests (PostgreSQL requis)
dotnet test --ignore-exit-code 8

# Tests unitaires et d'architecture uniquement
dotnet test --filter-not-trait "Category=Integration" --ignore-exit-code 8
```
