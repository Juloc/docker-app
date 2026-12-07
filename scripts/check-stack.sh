#!/usr/bin/env bash
# Checks the production stack file (deploy/stack/docker-compose.yml): the rules of base's check-app.sh for an app's Compose file (OPS-01, OPS-02) as far as a stack with one marked sidecar allows,
# and what the deployer's place in it needs: no published port, the Docker socket only for the app and the deployer, the deployer hardened, its socket volume shared with the app only, the
# deployer not on the stack's network (the database stays out of its reach), and the image tags equal to <Version> in Directory.Build.props. (Slice 0b of docs/V1-BUILD.md takes the deployer out.)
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
! grep -qE '^\s+ports:' "$f" || bad OPS-01 "a service publishes a port: the app is reached through the proxy's network only, the deployer listens on no network"
! grep -qE '^\s+(- )?(subnet|ipv4_address|ipv6_address|ip_range|gateway):' "$f" || bad SEC-06 "an address or subnet stands in the stack file: it belongs in the stack repository only"
! grep -qE '^\s+(build|privileged|network_mode: host|pid|ipc|cap_add|volumes_from):' "$f" || bad SEC-01 "a key that the deployer's lint refuses stands in the stack file"
# the minimal services: app and db keep rights, health check and start command in the image
for s in app db; do
  ! service "$s" | grep -qE '^\s+(security_opt|cap_drop|cap_add|read_only|tmpfs|healthcheck|user|entrypoint|command):' || bad OPS-02 "$s is not minimal: user, rights, health check and start command belong in the image"
done
service app | grep -qE '^\s+- proxy$' || bad OPS-01 "the app is not on the proxy's network"
service app | grep -qE '^\s+- default$' || bad OPS-01 "the app is not on the stack's own network, where the database is"
! service db | grep -qE 'proxy|egress' || bad OPS-01 "the database is on a network other than the stack's own"
top networks | grep -A1 -E '^  proxy:$' | grep -qE '^\s+external: true$' || bad OPS-01 "the network proxy is not declared as external"
# the Docker socket: the app and the deployer, nobody else
for s in $(awk '/^  [a-z0-9_-]+:/ { n = $1; sub(/:.*/, "", n); print n }' "$f" | sort -u); do
  if service "$s" | grep -q 'docker.sock'; then
    case "$s" in app|deployer) ;; *) bad SEC-01 "$s holds the Docker socket: only the app and the deployer may" ;; esac
  fi
done
# the app speaks to Docker through the socket: its group is the machine's docker group, and nothing else of the host is mounted into it
service app | grep -qE '^\s+- /var/run/docker.sock:/var/run/docker.sock$' || bad SEC-01 "the app does not mount the Docker socket"
service app | grep -qE '^\s+group_add: \["10031", "999"\]$' || bad SEC-01 "the app's groups are not the signing key's and the docker group's"
# the sidecar: hardened, limited, marked
for s in deployer; do
  body="$(service "$s")"
  grep -qE "^  $s:.*# sidecar:" "$f" || bad OPS-01 "$s is not marked '# sidecar:'"
  echo "$body" | grep -qE '^\s+read_only: true$' || bad SEC-01 "$s has no read-only root"
  echo "$body" | grep -A1 -E '^\s+cap_drop:$' | grep -qE '^\s+- ALL$' || bad SEC-01 "$s does not drop all capabilities"
  echo "$body" | grep -qE '^\s+- no-new-privileges:true$' || bad SEC-01 "$s lacks no-new-privileges"
  echo "$body" | grep -qE '^\s+mem_limit: [0-9]+m$' || bad SEC-01 "$s has no memory limit"
  echo "$body" | grep -qE '^\s+pids_limit: [0-9]+$' || bad SEC-01 "$s has no process limit"
done
service deployer | grep -qE '^\s+- egress$' || bad SEC-01 "the deployer is not on the network egress"
! service deployer | grep -qE '^\s+- default$|network_mode' || bad SEC-01 "the deployer is on the stack's own network or has a network mode"
service deployer | grep -qE '^\s+- deployer_sock:/run/deployer$' || bad SEC-01 "the deployer does not mount the shared socket volume"
service app | grep -qE '^\s+- deployer_sock:/run/deployer$' || bad SEC-01 "the app does not mount the deployer's socket volume"
! service app | grep -qE '/etc/deployer(/?:|:)' || bad SEC-01 "the app mounts the folder /etc/deployer (the registry token is in it): only the file signing.key"
service app | grep -qE '^\s+- /etc/deployer/signing.key:/etc/deployer/signing.key:ro$' || bad SEC-01 "the app does not mount the signing key read-only as a single file"
! service app | grep -E '/etc/deployer' | grep -vqE '^\s+- /etc/deployer/signing.key:/etc/deployer/signing.key:ro$' || bad SEC-01 "the app mounts something of /etc/deployer besides the signing key"
service deployer | grep -qE '^\s+- /etc/deployer:/etc/deployer:ro$' || bad SEC-01 "the deployer does not mount /etc/deployer read-only"
! service db | grep -qE 'deployer_sock|docker.sock' || bad SEC-01 "the database mounts the deployer's socket or the Docker socket"
[ "$(grep -cE '^\s+- deployer_sock:' "$f")" -eq 2 ] || bad SEC-01 "the deployer's socket volume must be mounted by the app and the deployer only"
[ "$(top volumes | grep -cE '^  [a-z0-9_-]+:$')" -le 4 ] || bad OPS-01 "the stack file has more than four volumes (data, db, the deployer's socket and the deployer's data)"

version="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Directory.Build.props | head -1)"
for img in docker-app docker-app-deployer; do
  tag="$(sed -n "s|^\s*image: ghcr.io/juloc/$img:\(.*\)\$|\1|p" "$f")"
  [ "$tag" = "$version" ] || bad OPS-05 "the stack pins $img:$tag, but Directory.Build.props says $version"
done
# the example config is plain JSON, with the protected stacks the deployer must know
python3 -I -c 'import json,sys; c=json.load(open("deploy/stack/deployer-config.example.json")); sys.exit(0 if {"caddy","julos","docker-app","arr"} <= set(c["core"]) else 1)' || bad SEC-01 "the example config does not list the core stacks"
if command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; then
  docker compose -f "$f" config -q 2>/dev/null || bad OPS-01 "docker compose cannot read the stack file"
fi
[ "$fail" = 0 ] && echo "stack file ok (docker-app:$version)"
exit "$fail"
