#!/usr/bin/env bash
# Rebuilds the plugin repository that lives in this git repo's "repo/" folder.
# Jellyfin reads it from the default branch:
#   https://raw.githubusercontent.com/Nathan118-S/jellyfish-movie-sync/HEAD/repo/manifest.json
#
#   scripts/update-repo.sh 1.0.1     # then commit and push repo/
set -euo pipefail
VERSION="${1:?usage: scripts/update-repo.sh <version, e.g. 1.0.1>}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
"$ROOT/scripts/package.sh" "$VERSION" "https://raw.githubusercontent.com/Nathan118-S/jellyfish-movie-sync/HEAD/repo" "$ROOT/repo"
