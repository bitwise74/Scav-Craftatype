#!/usr/bin/env bash
# Builds the mod and publishes a GitHub release.
# Needs the game installed, the gh CLI, and an authenticated gh session.
set -euo pipefail

tag="${1:-}"
if [ -z "$tag" ]; then
  echo "usage: ./release.sh v0.1.0" >&2
  exit 1
fi
if ! command -v gh >/dev/null; then
  echo "gh CLI not found" >&2
  exit 1
fi

cd "$(dirname "$0")"

args=()
if [ -n "${BASE_GAME_PATH:-}" ]; then args+=("/p:BaseGamePath=$BASE_GAME_PATH"); fi
if [ -n "${CUCORELIB_DLL_PATH:-}" ]; then args+=("/p:CUCoreLibDllPath=$CUCORELIB_DLL_PATH"); fi
dotnet build src/ScavCraftatype.Mod/ScavCraftatype.Mod.csproj -c Release "${args[@]}"

zip="ScavCraftatype-${tag}.zip"
rm -rf dist "$zip"
mkdir -p dist/BepInEx/plugins/ScavCraftatype
cp src/ScavCraftatype.Mod/bin/Release/net48/ScavCraftatype.dll dist/BepInEx/plugins/ScavCraftatype/
cp README.md dist/
(cd dist && zip -qr "../${zip}" .)
rm -rf dist

gh release create "$tag" "$zip" --title "$tag" --generate-notes --target "$(git rev-parse HEAD)"
