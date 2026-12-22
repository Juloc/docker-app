# shellcheck shell=bash
# The throwaway PostgreSQL of the checks, the tests and the walkthrough (decision 476 (4)), sourced by them.
# Its data lives in memory (a tmpfs at every volume path of the image), so no anonymous volume is left on the disk, also when
# the shell that started it is killed; it carries the label base.probe and the pid of that shell, and every start removes the
# probes whose shell is gone (on 12 December 40 GB of left volumes and two orphaned containers filled the disk).

# removes the probe containers whose starting shell no longer runs, and labelled volumes nobody uses
probe_sweep() {
  command -v docker >/dev/null 2>&1 || return 0
  [ -d "/proc/$$" ] || return 0   # no /proc to ask (Windows): no sweep
  local id name pid
  docker ps -a --format '{{.ID}} {{.Names}} {{.Label "base.probe.pid"}}' 2>/dev/null | while read -r id name pid; do
    if [ -z "$pid" ]; then
      # probes of the time before the label: the pid is the end of their name
      case "$name" in walk-pg-*|check-pg-*|base-test-pg-*|new-app-test-pg-*|base-measure-pg-*) pid="${name##*-}" ;; *) continue ;; esac
    fi
    case "$pid" in ''|*[!0-9]*) continue ;; esac
    [ -d "/proc/$pid" ] || docker rm -fv "$id" >/dev/null 2>&1
  done
  docker volume ls -q --filter label=base.probe --filter dangling=true 2>/dev/null | xargs -r docker volume rm >/dev/null 2>&1
  return 0
}

# prints the arguments for docker run: the labels and a tmpfs at every volume path of the image (pulled first when missing).
# Callers write MSYS_NO_PATHCONV=1 before their docker run: in Git Bash on Windows the tmpfs path (/var/lib/...) would else be rewritten to C:/...; only on that line, because dotnet needs the converted paths.
probe_args() {
  local image="$1" kind="$2" v out
  out="--label base.probe=$kind --label base.probe.pid=$$"
  probe_pull "$image" || return 1
  for v in $(docker image inspect "$image" --format '{{range $k, $_ := .Config.Volumes}}{{$k}} {{end}}'); do out="$out --tmpfs $v"; done
  printf '%s' "$out"
}

# makes sure an official image (postgres:18) is on this machine: from Docker Hub, or, when Docker Hub refuses (it throttles the GitHub runners:
# 429, then "authentication required"), the same official image from the public mirrors of Amazon ECR and Google, tagged with its Docker Hub name
probe_pull() {
  local image="$1" mirror
  docker image inspect "$image" >/dev/null 2>&1 && return 0
  docker pull -q "$image" >/dev/null 2>&1 && return 0
  case "$image" in */*) ;; *)
    for mirror in public.ecr.aws/docker/library mirror.gcr.io/library; do
      if docker pull -q "$mirror/$image" >/dev/null 2>&1 && docker tag "$mirror/$image" "$image"; then
        echo "note: $image came from the mirror $mirror (Docker Hub refused the pull)" >&2; return 0
      fi
    done ;;
  esac
  echo "the image $image could not be pulled from Docker Hub or its mirrors" >&2
  return 1
}
