#!/usr/bin/env bash
# Writes every app of the catalog as a store entry in the second, compose-based format (decision 181): <target>/<id>/matos.yml.
#   scripts/store-export.sh <target folder> [catalog file]
# The catalog is the file the app reads (DOCKER_CATALOG, else $BASE_DATA/catalog.json, else data/catalog.json) unless a file is given.
# Prints only a summary: written N, skipped M with the reasons. Nothing is deleted from the target.
set -euo pipefail
here=$(cd "$(dirname "$0")/.." && pwd)
target=${1:?usage: scripts/store-export.sh <target folder> [catalog file]}
shift
exec dotnet run --project "$here/src/DockerApp" --no-launch-profile -v q -- store-export "$target" "$@"
