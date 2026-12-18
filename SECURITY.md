# Politique de sécurité

## Versions prises en charge

CertSight est livré sous forme d'images Docker (`ghcr.io/miiraak/certsight-web`, `certsight-worker` et `certsight-migrate`) avec les fichiers Compose de la release. Seule la dernière version publiée reçoit des correctifs de sécurité ; une correction est livrée par de nouvelles images, à installer selon [docs/deployment.md](docs/deployment.md#5-mise-à-jour-et-retour-arrière).

| Version | Prise en charge |
|---|---|
| Dernière version publiée | ✅ |
| Versions antérieures et préversions bêta | ❌ |

Le périmètre couvre les images, `compose.yaml` et ses fichiers complémentaires, et le code de ce dépôt. La configuration de l'hôte, du proxy HTTPS et des sauvegardes relève de l'exploitant.

## Signaler une vulnérabilité

**Ne signalez pas de vulnérabilité dans une issue.**

Contactez directement le mainteneur, [@Miiraak](https://github.com/Miiraak), par message privé.

Merci d'indiquer :

- La version concernée.
- La description de la vulnérabilité et son impact.
- Les étapes permettant de la reproduire.

Vous recevrez un accusé de réception sous 5 jours ouvrés. Un correctif sera publié après analyse, et la vulnérabilité sera mentionnée dans les notes de version, en vous créditant si vous le souhaitez.

Les exigences de sécurité du produit sont décrites dans [docs/security.md](docs/security.md).
