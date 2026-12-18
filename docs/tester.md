# Tester CertSight — marche à suivre

Cette procédure vérifie l'installation de développement, les contrôles SSL/TLS, DNS et nom de domaine, les alertes, le Worker et l'administration Web. Elle requiert Docker Compose, le SDK .NET 10 et un accès Internet depuis le poste.

- [1. Préparer l'environnement](#1-préparer-lenvironnement)
- [2. Démarrer l'application](#2-démarrer-lapplication)
- [3. Créer le compte et l'organisation](#3-créer-le-compte-et-lorganisation)
- [4. Ajouter les domaines de démonstration](#4-ajouter-les-domaines-de-démonstration)
- [5. Vérifier les résultats](#5-vérifier-les-résultats)
- [6. Vérifier le Worker et l'administration Web](#6-vérifier-le-worker-et-ladministration-web)
- [7. Lancer les tests automatisés](#7-lancer-les-tests-automatisés)

## 1. Préparer l'environnement

Cloner le dépôt, restaurer les outils, démarrer PostgreSQL et configurer les secrets de développement en suivant [development.md §2](development.md#2-mise-en-place). Vérifier que les deux processus Web et Worker utilisent la même base et les mêmes clés Data Protection.

## 2. Démarrer l'application

Dans deux terminaux, lancer :

```bash
dotnet run --project src/CertSight.Web
dotnet run --project src/CertSight.Worker
```

Le Web écoute sur `http://localhost:5136`. Ouvrir `/Account/Register` et créer le premier compte MSP. Le Worker doit rester actif pour exécuter les contrôles automatiques.

## 3. Créer le compte et l'organisation

Dans le Web, créer le compte propriétaire, puis aller dans **Organisations → Nouvelle organisation** et créer une organisation de test appelée « Démo ».

## 4. Ajouter les domaines de démonstration

Les services de [badssl.com](https://badssl.com) fournissent des certificats volontairement invalides pour tester les statuts. Pour chaque nom du tableau, choisir l'organisation « Démo », saisir le port `443` et ajouter le domaine.

| Nom d'hôte | Situation simulée | Résultat SSL attendu |
|---|---|---|
| `badssl.com` | Certificat valide | Valide |
| `expired.badssl.com` | Certificat expiré | Expiré |
| `wrong.host.badssl.com` | Nom d'hôte non couvert | Invalide |
| `self-signed.badssl.com` | Certificat auto-signé | Invalide |
| `untrusted-root.badssl.com` | Autorité racine inconnue | Invalide |
| `unknown.nothere.no` | Domaine inexistant | Injoignable |

## 5. Vérifier les résultats

1. Dans **Domaines**, cliquer sur **Tout vérifier maintenant**.
2. Ouvrir la page de chaque domaine et vérifier les résultats SSL/TLS, DNS et RDAP.
3. Vérifier que `badssl.com` retourne des enregistrements DNS et des informations RDAP. `unknown.nothere.no` doit afficher un échec DNS/RDAP ou zéro enregistrement selon la réponse du résolveur.
4. Relancer le contrôle d'un domaine en erreur jusqu'à trois fois pour vérifier l'alerte d'échecs répétés.
5. Vérifier que l'expiration du certificat ou un changement DNS affiche une alerte dans **Alertes**, et que l'état se met à jour après un nouveau contrôle.

Les détails des contrôles et les statuts sont décrits dans le [guide utilisateur](guide-utilisateur.md#2-piloter-la-surveillance).

## 6. Vérifier le Worker et l'administration Web

1. Ajouter un nouveau domaine sans demander de contrôle immédiat. Le Worker doit le traiter au prochain passage (15 secondes au plus).
2. Dans **Serveur** (`/admin/server`), vérifier l'état du Worker, la base, les migrations et la file de vérification ; lancer un diagnostic.
3. Demander un cycle, mettre le Worker en pause, puis reprendre la surveillance. Les actions doivent apparaître dans le Web et être appliquées par le Worker.
4. Dans **Paramètres → Fonctionnalités du serveur**, vérifier l'inscription publique et l'accès aux réseaux privés. L'autorisation des adresses privées demande une confirmation ; la désactiver après le test.
5. Sur une pile Compose, demander le redémarrage du Worker et vérifier que sa politique de redémarrage le relance. En développement local avec `dotnet run`, ne pas demander de redémarrage : l'arrêt du processus doit être suivi d'un redémarrage manuel dans le terminal.

## 7. Lancer les tests automatisés

Voir [development.md §3](development.md#3-tests) pour les prérequis PostgreSQL et les traits d'intégration.

```bash
# Tous les tests (PostgreSQL requis)
dotnet test --ignore-exit-code 8

# Tests unitaires et d'architecture uniquement
dotnet test --filter-not-trait "Category=Integration" --ignore-exit-code 8
```
