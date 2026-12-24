# The made-up machine, sourced by dev/demo.sh (pictures, flows) and demo/entry.sh (the demonstration container): the fake Docker (dev/fake_docker.py) on <dir>/docker.sock, a catalog made for it, the shop project's file under an import
# root and the stand-in `docker compose` in <dir>/cli. It exports what the app reads; the engine's socket and the Compose program are the caller's to name. Made-up data only (SEC-06).
# make_machine <dir> <folder of fake_docker.py> <fake-compose.sh>     MACHINE_PID is the fake Docker's process
make_machine() {
  local dir="$1" from="$2" stand_in="$3"
  python3 "$from/fake_docker.py" "$dir/docker.sock" >"$dir/fake.log" 2>&1 & MACHINE_PID=$!
  for _ in $(seq 50); do [ -S "$dir/docker.sock" ] && break; sleep 0.1; done
  chmod 666 "$dir/docker.sock"

  # the catalog of this made-up machine: the web of "demo" has a newer version that must wait, the notes app has one that may run, the todo app is the newest
  python3 - "$dir/catalog.json" "$from" <<'PY'
import hashlib, json, sys
sys.path.insert(0, sys.argv[2])
import fake_docker as f
fp = lambda text: "sha256:" + hashlib.sha256(text.encode()).hexdigest()
catalog = {"apps": [
    {"id": "web", "versions": [{"version": "1.4.1", "fingerprint": f.digest(1)}, {"version": "1.5.0", "fingerprint": fp("web-1.5.0"), "may_run_from": "2030-01-01T00:00:00Z"}]},
    {"id": "todo", "versions": [{"version": "2.0.0", "fingerprint": f.digest(3)}]},
    {"id": "notes", "versions": [{"version": "0.3.0", "fingerprint": f.digest(9)}, {"version": "0.4.0", "fingerprint": fp("notes-0.4.0"), "allowed_now": True}]},
    {"id": "lab", "versions": [{"version": "0.2.0", "fingerprint": f.digest(10)}, {"version": "0.3.0", "fingerprint": fp("lab-0.3.0"), "allowed_now": True}]},
]}
json.dump(catalog, open(sys.argv[1], "w"))
PY
  # the take-over (slice 2): the shop project's file lies under an import root (host path /opt/stacks/shop), and the stand-in renders it; demo has no file and is rebuilt from what runs
  mkdir -p "$dir/import/shop" "$dir/cli" "$dir/backup"
  printf 'services:\n  web:\n    image: registry.example.com/shop/web:1.0\n    ports:\n      - "127.0.0.1:8080:80"\n' >"$dir/import/shop/compose.yml"
  printf '{"name":"shop","services":{"web":{"image":"registry.example.com/shop/web:1.0","ports":[{"mode":"ingress","host_ip":"127.0.0.1","target":80,"published":"8080","protocol":"tcp"}]}}}\n' >"$dir/cli/config-shop.json"
  printf '{"name":"lab","services":{"api":{"image":"registry.example.com/lab/api:0.2.0-dev.7"}}}\n' >"$dir/cli/config-lab.json"
  cp "$stand_in" "$dir/cli/docker"; chmod +x "$dir/cli/docker"
  DOCKER_SELF_ID="$(python3 -c 'import sys; sys.path.insert(0, sys.argv[1]); import fake_docker as f; print(f.cid(11)[:12])' "$from")"
  export DOCKER_SELF_ID DOCKER_CATALOG="$dir/catalog.json" DOCKER_IMPORT_ROOTS="/opt/stacks=$dir/import" DOCKER_BACKUP_DIR="$dir/backup" DOCKER_BACKUP_HOST_DIR="$dir/backup"
}
