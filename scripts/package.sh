#!/usr/bin/env bash
# Builds the Jellyfin 12.x and 10.11 plugin zips plus the repository manifest.json.
#
#   scripts/package.sh <version> <download-base-url> [out-dir]
#
#   version            e.g. 1.0.0 - the builds become 1.0.0.12 (Jellyfin 12.x) and 1.0.0.10 (Jellyfin 10.11)
#   download-base-url  where the zips will be downloadable from, e.g.
#                      https://github.com/OWNER/REPO/releases/download/v1.0.0
set -euo pipefail

VERSION="$1"
BASE_URL="${2%/}"
OUT="${3:-dist}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/Jellyfin.Plugin.DiscShelf/Jellyfin.Plugin.DiscShelf.csproj"

rm -rf "$OUT"
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"

# "<build suffix> <Jellyfin packages to compile against> <target ABI>"
TARGETS=(
  "12 12.0.0 12.0.0.0"
  "10 10.11.0 10.11.0.0"
)

ENTRIES=""
for t in "${TARGETS[@]}"; do
  read -r SUFFIX JF ABI <<<"$t"
  FULL="$VERSION.$SUFFIX"
  BUILD="$OUT/build-$SUFFIX"
  dotnet build "$PROJECT" -c Release -p:JellyfinVersion="$JF" \
    -p:Version="$FULL" -p:AssemblyVersion="$FULL" -p:FileVersion="$FULL" \
    -o "$BUILD" --nologo -v q
  ZIP="disc-shelf_$FULL.zip"
  (cd "$BUILD" && zip -q -X "$OUT/$ZIP" Jellyfin.Plugin.DiscShelf.dll)
  MD5="$(md5sum "$OUT/$ZIP" | cut -d' ' -f1)"
  ENTRIES="$ENTRIES$FULL|$ABI|$BASE_URL/$ZIP|$MD5\n"
  rm -rf "$BUILD"
done

printf "%b" "$ENTRIES" | python3 "$ROOT/scripts/make_manifest.py" "$ROOT/build.yaml" "$BASE_URL" > "$OUT/manifest.json"
cp "$ROOT/assets/icon.png" "$OUT/icon.png"
echo "Packaged into $OUT:"
ls -l "$OUT"
