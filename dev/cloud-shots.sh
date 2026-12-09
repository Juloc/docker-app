#!/usr/bin/env bash
# Screenshots of the signed-in pages without Docker (for a cloud session): fake Docker (dev/fake_docker.py), the app on a throwaway database of a running
# PostgreSQL, a throwaway person, then dev/cloud-shots.mjs (Playwright) takes two pictures of every page and writes report.txt.
# Usage: dev/cloud-shots.sh [outdir=/tmp/shots] [path ...]     env: PGPORT (5433), PGHOST (127.0.0.1)
# Throwaway values only (SEC-06); the database "docker_shots" is dropped and made again.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"; cd "$root"
out="${1:-/tmp/shots}"; [ $# -eq 0 ] || shift
pg="Host=${PGHOST:-127.0.0.1};Port=${PGPORT:-5433};Database=docker_shots;Username=postgres"
psqlc() { psql -h "${PGHOST:-127.0.0.1}" -p "${PGPORT:-5433}" -U postgres -q -v ON_ERROR_STOP=1 "$@"; }
dir="$(mktemp -d "${TMPDIR:-/tmp}/docker-shots.XXXXXX")"; pids=()
trap 'for p in "${pids[@]}"; do kill "$p" 2>/dev/null || true; done; rm -rf "$dir"' EXIT

psqlc -d postgres -c "drop database if exists docker_shots with (force)" -c "create database docker_shots"

# the fake Docker, its catalog, the stand-in compose CLI: as dev/demo.sh
python3 dev/fake_docker.py "$dir/d.sock" >"$dir/fake.log" 2>&1 & pids+=($!)
for _ in $(seq 50); do [ -S "$dir/d.sock" ] && break; sleep 0.1; done
chmod 666 "$dir/d.sock"
python3 - "$dir/catalog.json" <<'PY'
import json, sys, hashlib
sys.path.insert(0, "dev")
import fake_docker as f
fp = lambda t: "sha256:" + hashlib.sha256(t.encode()).hexdigest()
json.dump({"apps": [
    {"id": "web", "versions": [{"version": "1.4.1", "fingerprint": f.digest(1)}, {"version": "1.5.0", "fingerprint": fp("web-1.5.0"), "may_run_from": "2030-01-01T00:00:00Z"}]},
    {"id": "todo", "versions": [{"version": "2.0.0", "fingerprint": f.digest(3)}]},
    {"id": "notes", "versions": [{"version": "0.3.0", "fingerprint": f.digest(9)}, {"version": "0.4.0", "fingerprint": fp("notes-0.4.0"), "allowed_now": True}]},
]}, open(sys.argv[1], "w"))
PY
mkdir -p "$dir/import/shop" "$dir/cli" "$dir/backup" "$dir/data"
printf 'services:\n  web:\n    image: registry.example.com/shop/web:1.0\n    ports:\n      - "127.0.0.1:8080:80"\n' >"$dir/import/shop/compose.yml"
printf '{"name":"shop","services":{"web":{"image":"registry.example.com/shop/web:1.0","ports":[{"mode":"ingress","host_ip":"127.0.0.1","target":80,"published":"8080","protocol":"tcp"}]}}}\n' >"$dir/cli/config-shop.json"
cp tests/DockerApp.Tests/fake-compose.sh "$dir/cli/docker"; chmod +x "$dir/cli/docker"
export DOCKER_SELF_ID="$(python3 -c 'import sys; sys.path.insert(0, "dev"); import fake_docker as f; print(f.cid(11)[:12])')"
export DOCKER_SOCKET="$dir/d.sock" DOCKER_CATALOG="$dir/catalog.json" DOCKER_CLI="$dir/cli/docker" DOCKER_IMPORT_ROOTS="/opt/stacks=$dir/import"
export DOCKER_BACKUP_DIR="$dir/backup" DOCKER_BACKUP_HOST_DIR="$dir/backup" BASE_DB="$pg" BASE_DATA="$dir/data"

dotnet build src/DockerApp -v q -nologo >"$dir/build.log" 2>&1 || { tail -30 "$dir/build.log"; exit 2; }
dll="$(ls -t src/DockerApp/bin/*/net*/DockerApp.dll | head -1)"

# a throwaway person with recovery codes (the app's own command), then the app on a free port
secret=JBSWY3DPEHPK3PXP
(cd src/DockerApp && dotnet "$root/$dll" seed-person walk 'walk-throwaway-pw-1' "$secret" walkwalkwalk 3) >"$dir/seed.log" 2>&1 || { tail "$dir/seed.log"; exit 2; }
(cd src/DockerApp && ASPNETCORE_URLS="http://127.0.0.1:0" exec dotnet "$root/$dll") >"$dir/app.log" 2>&1 & pids+=($!)
addr=""
for _ in $(seq 120); do
  addr="$(grep -oE 'http://127\.0\.0\.1:[0-9]+' "$dir/app.log" | head -n1 || true)"
  [ -z "$addr" ] || break; sleep 0.5
done
[ -n "$addr" ] || { tail -30 "$dir/app.log"; echo "cloud-shots: the app did not start" >&2; exit 2; }
for _ in $(seq 60); do curl -fsS "$addr/api/health" >/dev/null 2>&1 && break; sleep 0.5; done

psqlc -d docker_shots <scripts/walkthrough-seed.sql >/dev/null

mkdir -p "$out"
sleep "${SHOTS_WAIT:-0}"   # the first look at the fake Docker takes a moment: SHOTS_WAIT=25 for pages with rows
ADDR="$addr" OUT="$out" WALK_USER=walk WALK_PASS='walk-throwaway-pw-1' WALK_RECOVERY=walkwalkwalk-0001 \
  node dev/cloud-shots.mjs "$@"
echo "cloud-shots: pictures and report.txt in $out"
