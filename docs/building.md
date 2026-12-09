# Construire l'installeur Windows localement

Ce guide décrit la procédure unique pour produire l'archive Windows et
l'installeur `-setup.exe` depuis une copie locale du dépôt.

## 1. Prérequis

- Windows x64 (10/11) avec **Git Bash**.
- .NET SDK 10 (`dotnet --version`).
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) avec `ISCC.exe` disponible.
- 7-Zip avec la commande `7z` disponible dans le `PATH`.

> Le script de packaging est `.github/scripts/package.sh`.
> Il échoue si le dossier `artifacts/package/win-x64` existe déjà.

## 2. Construire

Depuis la racine du dépôt (`CertSight`) dans Git Bash :

```bash
VERSION=1.0.0-local
rm -rf artifacts/package/win-x64
bash .github/scripts/package.sh "$VERSION" win-x64
```

## 3. Résultat

Après succès, les fichiers sont générés dans :

- `artifacts/package/win-x64/dist/certsight-<version>-win-x64.zip`
- `artifacts/package/win-x64/dist/certsight-<version>-win-x64-setup.exe`

L'archive ZIP contient les binaires autonomes, le bundle de migration et la
documentation. L'exécutable `-setup.exe` est l'installeur Windows prêt à
utiliser.
