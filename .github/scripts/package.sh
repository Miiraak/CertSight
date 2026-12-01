#!/usr/bin/env bash
set -euo pipefail

# Shared CI/release artifacts: docs/ROADMAP.md §4, S06-04 through S06-06.
version="${1:?Usage: package.sh version linux-x64|win-x64}"
rid="${2:?Runtime required}"
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "Invalid version: $version" >&2
  exit 1
fi
case "$rid" in
  linux-x64) ext="" ;;
  win-x64) ext=".exe" ;;
  *) echo "Unsupported runtime: $rid" >&2; exit 1 ;;
esac

output="artifacts/package/$rid"
if [ -e "$output" ]; then
  echo "Output already exists: $output. Use a fresh checkout or remove this packaging directory." >&2
  exit 1
fi
mkdir -p "$output/staging/migrate" "$output/staging/deploy" "$output/dist"
for app in Web Worker; do
  dotnet publish "src/CertSight.${app}/CertSight.${app}.csproj" \
    --configuration Release --runtime "$rid" --self-contained true \
    -p:Version="$version" --output "$output/staging/${app,,}"
done
dotnet tool restore
dotnet ef migrations bundle \
  --project src/CertSight.Infrastructure --startup-project src/CertSight.Web \
  --configuration Release --target-runtime "$rid" --self-contained \
  --output "$output/staging/migrate/certsight-migrate${ext}"
if [ "$rid" = "win-x64" ]; then
  dotnet publish src/CertSight.Server/CertSight.Server.csproj \
    --configuration Release --runtime "$rid" --self-contained true \
    -p:Version="$version" --output "$output/staging/server"
  cp deploy/windows/install-services.ps1 "$output/staging/deploy/"
else
  cp deploy/linux/*.service "$output/staging/deploy/"
fi
cp README.md "$output/staging/"
cp -r docs "$output/staging/"
name="certsight-${version}-${rid}"
if [ "$rid" = "win-x64" ]; then
  (cd "$output/staging" && 7z a -tzip "../dist/${name}.zip" . > /dev/null)
  # Windows installer (Inno Setup 6, preinstalled on GitHub Windows runners): docs/deployment.md §4.6.
  iscc="$(command -v iscc || command -v ISCC || true)"
  for candidate in "/c/Program Files (x86)/Inno Setup 6/ISCC.exe" "${LOCALAPPDATA:-}/Programs/Inno Setup 6/ISCC.exe"; do
    if [ -z "$iscc" ] && [ -f "$candidate" ]; then iscc="$candidate"; fi
  done
  if [ -z "$iscc" ]; then
    echo "Inno Setup 6 (ISCC.exe) not found: required to build the Windows installer." >&2
    exit 1
  fi
  "$iscc" -Q \
    "-DAppVersion=$version" "-DNumericVersion=${version%%-*}" \
    "-DSourceDir=$(cygpath -aw "$output/staging")" "-DOutputDir=$(cygpath -aw "$output/dist")" \
    "-DOutputBaseFilename=${name}-setup" "$(cygpath -aw deploy/windows/certsight.iss)"
else
  tar -czf "$output/dist/${name}.tar.gz" -C "$output/staging" .
fi
