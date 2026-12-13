#!/usr/bin/env bash
# Checks the production stack file (deploy/stack/docker-compose.yml): the rules of base's check-app.sh for an app's Compose file (OPS-01, OPS-02) and what the app's own place in it needs: no published port, the Docker
# socket for the app only, the app as root by its image (decision 140, no group_add), the database on the stack's own network only, and the image tag equal to <Version> in Directory.Build.props. (The deployer sidecar is gone since slice 0b, DECISIONS 66.)
# Usage: scripts/check-stack.sh            (CI runs it on every push)
set -euo pipefail
cd "$(dirname "$0")/.."
f=deploy/stack/docker-compose.yml
fail=0
bad() { echo "$1: $2" >&2; fail=1; }
service() { awk -v s="  $1:" '$0 == s || index($0, s " ") == 1 { on = 1; next } on && (/^  [a-z0-9_-]+:/ || /^[a-z]/) { on = 0 } on && !/^[[:space:]]*#/' "$f"; }
top() { awk -v s="$1:" '$0 == s { on = 1; next } on && /^[a-z]/ { on = 0 } on' "$f"; }

[ -f "$f" ] || { echo "OPS-01: $f is missing" >&2; exit 1; }
! grep -nE '\$\{|\$[A-Za-z_]|env_file' "$f" >/dev/null || bad OPS-02 "the stack file uses variables or an env file"
! grep -qE '^\s+ports:' "$f" || bad OPS-01 "a service publishes a port: the app is reached through the proxy's network only"
! grep -qE '^\s+(- )?(subnet|ipv4_address|ipv6_address|ip_range|gateway):' "$f" || bad SEC-06 "an address or subnet stands in the stack file: it belongs in the stack repository only"
! grep -qE '^\s+(build|privileged|network_mode: host|pid|ipc|cap_add|volumes_from):' "$f" || bad SEC-01 "a key that the check of a Compose file refuses stands in the stack file"
! grep -qiE 'deployer|filter' "$f" || bad OPS-01 "a sidecar is named: the app is one container with its database (DECISIONS 66)"
# the minimal services: app and db keep rights, health check and start command in the image
for s in app db; do
  ! service "$s" | grep -qE '^\s+(security_opt|cap_drop|cap_add|read_only|tmpfs|healthcheck|user|entrypoint|command):' || bad OPS-02 "$s is not minimal: user, rights, health check and start command belong in the image"
done
service app | grep -qE '^\s+- proxy$' || bad OPS-01 "the app is not on the proxy's network"
service app | grep -qE '^\s+- default$' || bad OPS-01 "the app is not on the stack's own network, where the database is"
! service db | grep -qE 'proxy' || bad OPS-01 "the database is on a network other than the stack's own"
top networks | grep -A1 -E '^  proxy:$' | grep -qE '^\s+external: true$' || bad OPS-01 "the network proxy is not declared as external"
# the Docker socket: the app, nobody else
for s in $(awk '/^  [a-z0-9_-]+:/ { n = $1; sub(/:.*/, "", n); print n }' "$f" | sort -u); do
  if service "$s" | grep -q 'docker.sock'; then
    [ "$s" = app ] || bad SEC-01 "$s holds the Docker socket: only the app may"
  fi
done
service app | grep -qE '^\s+- /var/run/docker.sock:/var/run/docker.sock$' || bad SEC-01 "the app does not mount the Docker socket"
! grep -qE '^\s+group_add:' "$f" || bad SEC-01 "group_add stands in the stack file: the app runs as root by its image (decision 140)"
# nothing else of the host is mounted into the app (the stacks' files and the registry login live in the data volume), except the stack folders to be taken over (decision 68): each READ ONLY at /import/<n> or at its own path (/x:/x:ro, so compose runs in place, decision 101), and the backup folder (decision 69) at /backup, once
[ "$(service app | grep -E '^\s+- /' | grep -vE '^\s+- /var/run/docker.sock:/var/run/docker.sock$|^\s+- /[A-Za-z0-9_./-]+:/import/[0-9]+:ro$|^\s+- /[A-Za-z0-9_./-]+:/backup$' | sed -E 's/^\s+- //' | awk -F: '!($1 == $2 && $3 == "ro")' | grep -c .)" -eq 0 ] || bad SEC-01 "the app mounts a path of the host besides the Docker socket, read only stack folders at /import/<n> and the backup folder at /backup"
[ "$(service app | grep -cE '^\s+- /[A-Za-z0-9_./-]+:/backup$')" -le 1 ] || bad SEC-01 "the backup folder is mounted more than once"
service app | grep -qE ':/backup$' && ! service app | grep -qE 'DOCKER_BACKUP_DIR: "/backup"' && bad OPS-02 "the backup folder is mounted but DOCKER_BACKUP_DIR does not name it"
! service app | grep -E '^\s+- /' | grep -E ':/import/' | grep -qvE ':ro$' || bad SEC-01 "a stack folder is not mounted read only"
[ "$(service app | grep -cE '^\s+- /var/run/docker.sock:')" -eq 1 ] || bad SEC-01 "the app does not mount the Docker socket once"
roots="$(service app | sed -n 's|^\s*DOCKER_IMPORT_ROOTS: "\(.*\)"$|\1|p')"
mounts="$( { service app | sed -n 's|^\s*- /[^:]*:\(/import/[0-9]*\):ro$|\1|p'; service app | sed -E -n 's|^\s*- (/[A-Za-z0-9_./-]+):(/[A-Za-z0-9_./-]+):ro$|\1 \2|p' | awk '$1 == $2 { print $2 }'; } | sort)"
named="$(printf '%s' "$roots" | tr ',' '\n' | awk -F= '$2 ~ /^\/import\/[0-9]+$/ || $1 == $2 { print $2 }' | sort)"
[ "$mounts" = "$named" ] || bad SEC-01 "DOCKER_IMPORT_ROOTS and the read only mounts at /import/<n> do not name the same folders"
! service db | grep -qE 'docker.sock' || bad SEC-01 "the database mounts the Docker socket"
[ "$(top volumes | grep -cE '^  [a-z0-9_-]+:$')" -le 2 ] || bad OPS-01 "the stack file has more than two volumes (data and db)"

version="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Directory.Build.props | head -1)"
tag="$(sed -n "s|^\s*image: ghcr.io/juloc/docker-app:\(.*\)\$|\1|p" "$f")"
[ "$tag" = "$version" ] || bad OPS-05 "the stack pins docker-app:$tag, but Directory.Build.props says $version"
if command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; then
  docker compose -f "$f" config -q 2>/dev/null || bad OPS-01 "docker compose cannot read the stack file"
fi
[ "$fail" = 0 ] && echo "stack file ok (docker-app:$version)"
exit "$fail"
