#!/usr/bin/env bash
# Puts the newest released versions of the family's apps into the store of a running docker app (docs/CATALOG.md), in one command:
# reads the catalog the app uses, builds the new one from catalog/sources.json with scripts/catalog-build (versions are only ever added),
# shows what is new, refuses when anything would be lost, keeps a copy of the old file next to it and swaps the file in place.
#
#   scripts/catalog-publish.sh <ssh host> [container]        (container: docker-app-app-1 when left out)
#   scripts/catalog-publish.sh --dry-run <ssh host> [container]   (builds and shows what is new, changes nothing)
#
# The app reads the file at every request, so the store offers the new versions at once. Way back: the copy
# /data/catalog.json.bak-<time> in the container (`mv` it over /data/catalog.json).
set -euo pipefail
dry=0
if [ "${1:-}" = "--dry-run" ]; then dry=1; shift; fi
host=${1:?usage: scripts/catalog-publish.sh [--dry-run] <ssh host> [container]}
box=${2:-docker-app-app-1}
here=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT

ssh "$host" "docker exec $box cat /data/catalog.json" > "$work/current.json"
timeout 600 "$here/scripts/catalog-build" --sources "$here/catalog/sources.json" --out "$work/new.json" "$work/current.json" >&2

python3 -I - "$work/current.json" "$work/new.json" <<'PY'
import json, sys
old, new = (json.load(open(p)) for p in sys.argv[1:3])
was = {a["id"]: {v["version"] for v in a["versions"]} for a in old["apps"]}
now = {a["id"]: {v["version"] for v in a["versions"]} for a in new["apps"]}
lost = [f"{i} {v}" for i, vs in was.items() for v in sorted(vs - now.get(i, set()))]
if lost:
    sys.exit("refused, the new catalog would lose: " + ", ".join(lost))
added = [f"{i} {v}" for i, vs in now.items() for v in sorted(vs - was.get(i, set()))]
print("new in the store: " + (", ".join(added) if added else "nothing"))
PY

if [ "$dry" = 1 ]; then echo "dry run: nothing changed"; exit 0; fi
if cmp -s "$work/current.json" "$work/new.json"; then echo "the store is up to date"; exit 0; fi
stamp=$(date -u +%Y%m%d-%H%M%S)
ssh "$host" "docker exec $box cp /data/catalog.json /data/catalog.json.bak-$stamp"
ssh "$host" "docker exec -i $box sh -c 'cat > /data/catalog.json.new && mv /data/catalog.json.new /data/catalog.json'" < "$work/new.json"
ssh "$host" "docker exec $box cat /data/catalog.json" | cmp -s - "$work/new.json" || { echo "the file in the container differs from what was sent" >&2; exit 1; }
echo "published; way back: docker exec $box mv /data/catalog.json.bak-$stamp /data/catalog.json"
