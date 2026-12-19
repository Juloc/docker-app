#!/usr/bin/env bash
# A look at the app with made-up containers, and the pictures of the README (DOC-04): a fake Docker (dev/fake_docker.py) that the app speaks to over its Engine API
# and a catalog made for it, then the base's walkthrough through dev/screenshots.sh. The app of the walkthrough reads DOCKER_SOCKET, DOCKER_SELF_ID and DOCKER_CATALOG.
# Everything lives in a temporary folder that is removed on any exit; only the processes started here are stopped, by their ids.
#
# Usage: dev/demo.sh            the pictures into docs/screenshots (SHOTS_OUT, SHOTS_PAGES as in dev/screenshots.sh)
#        dev/demo.sh --flows flows/*.flow   the flow tests (base docs/FLOWS.md) against this made-up machine, never against the real Docker
#        dev/demo.sh --walk [args]          base's walkthrough (base/tools/walkthrough.sh, its arguments as they are) against this made-up machine
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
# the folder target of the walkthrough's seed rows (scripts/walkthrough-seed.sql): a fixed path, so one demo runs at a time
disk=/tmp/docker-app-demo-disk
[ ! -e "$disk" ] || { echo "demo: $disk exists (another demo runs, or remove it)" >&2; exit 2; }
mkdir -m 700 "$disk"
dir="$(mktemp -d "${TMPDIR:-/tmp}/docker-app-demo.XXXXXX")"
pids=()
trap 'for p in "${pids[@]}"; do kill "$p" 2>/dev/null || true; done; rm -rf "$dir" "$disk"' EXIT

python3 dev/fake_docker.py "$dir/d.sock" >"$dir/fake.log" 2>&1 & pids+=($!)
for _ in $(seq 50); do [ -S "$dir/d.sock" ] && break; sleep 0.1; done
chmod 666 "$dir/d.sock"

# the catalog of this made-up machine: the web of "demo" has a newer version that must wait, the notes app has one that may run, the todo app is the newest
python3 - "$dir/catalog.json" <<'PY'
import json, sys
sys.path.insert(0, "dev")
import fake_docker as f
fp = lambda text: "sha256:" + __import__("hashlib").sha256(text.encode()).hexdigest()
catalog = {"apps": [
    {"id": "web", "versions": [{"version": "1.4.1", "fingerprint": f.digest(1)}, {"version": "1.5.0", "fingerprint": fp("web-1.5.0"), "may_run_from": "2030-01-01T00:00:00Z"}]},
    {"id": "todo", "versions": [{"version": "2.0.0", "fingerprint": f.digest(3)}]},
    {"id": "notes", "versions": [{"version": "0.3.0", "fingerprint": f.digest(9)}, {"version": "0.4.0", "fingerprint": fp("notes-0.4.0"), "allowed_now": True}]},
]}
json.dump(catalog, open(sys.argv[1], "w"))
PY
# the take-over (slice 2): the shop project's file lies under an import root (host path /opt/stacks/shop), and a stand-in `docker compose` renders it; demo has no file and is rebuilt from what runs
mkdir -p "$dir/import/shop" "$dir/cli"
printf 'services:\n  web:\n    image: registry.example.com/shop/web:1.0\n    ports:\n      - "127.0.0.1:8080:80"\n' >"$dir/import/shop/compose.yml"
printf '{"name":"shop","services":{"web":{"image":"registry.example.com/shop/web:1.0","ports":[{"mode":"ingress","host_ip":"127.0.0.1","target":80,"published":"8080","protocol":"tcp"}]}}}\n' >"$dir/cli/config-shop.json"
cp tests/DockerApp.Tests/fake-compose.sh "$dir/cli/docker"; chmod +x "$dir/cli/docker"
self="$(python3 -c 'import sys; sys.path.insert(0, "dev"); import fake_docker as f; print(f.cid(11)[:12])')"
mkdir -p "$dir/backup"
export DOCKER_BACKUP_DIR="$dir/backup" DOCKER_BACKUP_HOST_DIR="$dir/backup"
# the seed's folder target is the made-up disk: the one folder that takes a machine set, so the demo's backup ends good without a NAS (decision 188, addendum 9); never set on a real machine
export DOCKER_DEMO_DISK="$disk"
export DOCKER_SOCKET="$dir/d.sock" DOCKER_SELF_ID="$self" DOCKER_CATALOG="$dir/catalog.json" DOCKER_CLI="$dir/cli/docker" DOCKER_IMPORT_ROOTS="/opt/stacks=$dir/import"
case "${1:-}" in
  --flows) shift; base/tools/walkthrough.sh --flows "$@" ;;
  --walk) shift; base/tools/walkthrough.sh "$@" ;;
  *) dev/screenshots.sh "$@" ;;
esac
