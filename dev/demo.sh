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

. dev/machine.sh
make_machine "$dir" dev tests/DockerApp.Tests/fake-compose.sh; pids+=("$MACHINE_PID")
# the seed's folder target is the made-up disk: the one folder that takes a machine set, so the demo's backup ends good without a NAS (decision 188, addendum 9); never set on a real machine
export DOCKER_DEMO_DISK="$disk" DOCKER_SOCKET="$dir/docker.sock" DOCKER_CLI="$dir/cli/docker"
case "${1:-}" in
  --flows) shift; base/tools/walkthrough.sh --flows "$@" ;;
  --walk) shift; base/tools/walkthrough.sh "$@" ;;
  *) dev/screenshots.sh "$@" ;;
esac
