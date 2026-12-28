#!/usr/bin/env bash
# The start of the demonstration container (demo/README.md): the invented household, then the app. The app itself refuses to start when a Docker socket or an engine address is there (DemoMachine).
set -euo pipefail
[ "${DOCKER_DEMO_MACHINE:-}" = 1 ] || { echo "demo: this image runs only with DOCKER_DEMO_MACHINE=1" >&2; exit 2; }
cd /app
# a command of the app (for example seed-person) runs beside the machine that is already up
[ "$#" = 0 ] || exec dotnet DockerApp.dll "$@"
dir=/tmp/docker-demo-machine
rm -rf "$dir"
mkdir -m 700 "$dir" "$dir/cli" "$dir/backup"
cp /demo/fake-compose.sh "$dir/cli/compose-answers"
cp /demo/compose.sh "$dir/cli/docker"
chmod +x "$dir/cli/compose-answers" "$dir/cli/docker"
# a roll-out of the stand-in takes a moment, so the progress of a run can be seen
echo 3 >"$dir/cli/sleep-pull"
echo 6 >"$dir/cli/sleep-up"
python3 /demo/machine.py "$dir" >"$dir/fake.log" 2>&1 &
for _ in $(seq 100); do [ -S "$dir/docker.sock" ] && break; sleep 0.1; done
[ -S "$dir/docker.sock" ] || { cat "$dir/fake.log" >&2; exit 1; }
DOCKER_SELF_ID="$(cat "$dir/self")"
export DOCKER_SELF_ID DOCKER_CATALOG="$dir/catalog.json" DOCKER_BACKUP_DIR="$dir/backup" DOCKER_BACKUP_HOST_DIR="$dir/backup"
exec dotnet DockerApp.dll
