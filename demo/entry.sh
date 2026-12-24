#!/usr/bin/env bash
# The start of the demonstration container (demo/README.md): the made-up machine, then the app. The app itself refuses to start when a Docker socket or an engine address is there (DemoMachine).
set -euo pipefail
[ "${DOCKER_DEMO_MACHINE:-}" = 1 ] || { echo "demo: this image runs only with DOCKER_DEMO_MACHINE=1" >&2; exit 2; }
cd /app
# a command of the app (for example seed-person) runs beside the machine that is already up
[ "$#" = 0 ] || exec dotnet DockerApp.dll "$@"
dir=/tmp/docker-demo-machine
disk=/tmp/docker-app-demo-disk
rm -rf "$dir" "$disk"
mkdir -m 700 "$dir" "$disk"
. /demo/machine.sh
make_machine "$dir" /demo /demo/fake-compose.sh
cp /demo/walkthrough-seed.sql "$dir/seed.sql"
export DOCKER_DEMO_DISK="$disk"
# a roll-out of the stand-in takes a moment, so the key of a row can be seen at work
echo 6 >"$dir/cli/sleep-up"
exec dotnet DockerApp.dll
