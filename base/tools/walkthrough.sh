#!/usr/bin/env bash
# The fixed walkthrough of an app (TEST-04): starts a throwaway instance (the app from its build, a throwaway PostgreSQL in Docker), makes a test
# account, opens the door and every place of the menu at 375, 820 and 1440 px (phone and wide also dark), and reports what can be measured:
# a page wider than its window, a table that scrolls the page, layout that jumps while loading, console errors, failed requests, the load time.
# Then everything is removed again. Look at the pictures before a push; the numbers do not show a page that is merely ugly (TEST-02).
#
#   base/tools/walkthrough.sh          in an app (in the base repository: tools/walkthrough.sh walks the start app named in scripts/lib.sh, START_APP_DIR)
#   base/tools/walkthrough.sh --flows <flow-file>...   no walk: the flow tests (docs/FLOWS.md, flows.sh) against the same throwaway instance
#   base/tools/walkthrough.sh --pictures <folder> "name=path ..." [--full-page]   (--full-page: the whole page, not only the window)
#                                      the README pictures (0.5.1, DOC-04): the named pages at 375 and 1440 px, light and dark, in English, with the
#                                      made-up rows of walkthrough-seed.sql, into <folder> (docs/screenshots); dev/screenshots.sh calls it
#                                      (a picture whose name ends with "menu" shows the person menu open)
#   base/tools/walkthrough.sh --styles <folder>
#                                      the style dump (tools/style-diff.sh runs it): after the account is made the normal walk is skipped; for the catalogue, the door and the desktop at 375 and
#                                      1440 px, light and dark, it writes <folder>/<case>-<phone|wide>-<light|dark>.txt, the computed style of every element (the header of walkthrough.cs says how)
#
# WALK_NODESK=1 keeps the walk's own visits on the pages of an app that leads visits to its desk (DeskOptions.OwnPlaces); tools/check.sh and the night set it for the start app.
# WALK_APP_ARGS gives the app command-line flags of its own (the start app's --connect-demo, for the pictures of the consent page).
# Pictures and summary.md go outside the repository, to ~/.local/share/base-walkthrough/<app>-<mark of the checkout>/<time>/; only the last run is kept, and the folders of a checkout that is gone are removed.
# An app may add two files: scripts/walkthrough-pages.txt (more paths, one per line, "#/items/<id>"; "403 /path" for a page that answers that status on purpose, a public refusal page; "@start /path" when the page a signed-in person lands on is not "/"; "@behaviours" when it has the
# start app's own pages and wants their behaviours run too) and scripts/walkthrough-seed.sql
# (rows for the test account, run with psql once the account exists; "select id from users limit 1" is its person).
# The app is walked with script and without it (PAGE-01), with the time and the counts of every page read from its headers. In the base repository the files of the start app lie in its project
# folder (walkthrough-pages.txt, walkthrough-seed.sql); a line of the pages file may hold "{{select ...}}" for an id from the seed.
# WALK_ONLY=<text> walks only the pages whose name holds it (and the cases of --styles); WALK_BEHAVE=<text> runs only the behaviours whose name holds it (and runs them also with WALK_ONLY).
# WALK_PROJECT names the app's project folder when the script cannot tell; WALK_CHROME the browser; WALK_BUILT=1 skips the build; WALK_DOCKER_ARGS more arguments for the docker run of the throwaway PostgreSQL (a label of the caller).
# Exit code 0: nothing found. 1: faults (listed). 2: the walkthrough itself failed. 3: it cannot run here (no Chromium or no Docker).
set -uo pipefail
# a machine with the job queue devq runs this script in one of its slots (C-08: builds and browsers one after another); a run inside a held slot
# (DEVQ_HELD=1, which devq and this line set) goes on at once, so check.sh and its walkthrough share one slot; no devq (Windows): runs as it is
if [ -z "${DEVQ_HELD:-}" ] && command -v devq >/dev/null 2>&1; then exec devq env DEVQ_HELD=1 nice -n 10 bash "$0" "$@"; fi

. "$(dirname "$0")/browser.sh"
if disk_full; then exit 2; fi
pictures_dir=""; pictures=""; styles_dir=""
if [ "${1:-}" = --styles ]; then
  styles_dir="${2:-}"
  [ -n "$styles_dir" ] || { echo 'usage: walkthrough.sh --styles <folder>' >&2; exit 2; }
  mkdir -p "$styles_dir" && styles_dir="$(cd "$styles_dir" && pwd)"
fi
flows=()
if [ "${1:-}" = --flows ]; then
  shift
  [ $# -gt 0 ] || { echo 'usage: walkthrough.sh --flows <flow-file>...' >&2; exit 2; }
  # absolute before the script changes its folder
  for f in "$@"; do [ -f "$f" ] || { echo "walkthrough: no flow file '$f'" >&2; exit 2; }; flows+=("$(cd "$(dirname "$f")" && pwd)/$(basename "$f")"); done
fi
if [ "${1:-}" = --pictures ]; then
  pictures_dir="${2:-}"; pictures="${3:-}"
  [ "${4:-}" != --full-page ] || export WALK_FULLPAGE=1          # each picture is the whole page, not only the window
  [ -n "$pictures_dir" ] && [ -n "$pictures" ] || { echo 'usage: walkthrough.sh --pictures <folder> "name=path name=path"' >&2; exit 2; }
  mkdir -p "$pictures_dir" && pictures_dir="$(cd "$pictures_dir" && pwd)"
fi
here="$(cd "$(dirname "$0")" && pwd)"
# in an app its own files are in scripts/; in the base repository the start app has them in its project folder
if [ -f "$here/../MANIFEST" ]; then root="$(cd "$here/../.." && pwd)"; extras="$root/scripts"; in_base=0; else root="$(cd "$here/.." && pwd)"; extras=""; in_base=1; fi
cd "$root" || exit 2

chrome="$(find_chrome)"
[ -n "$chrome" ] || { echo "walkthrough: no Chromium on this machine (WALK_CHROME names one)" >&2; exit 3; }
command -v docker >/dev/null 2>&1 && docker info >/dev/null 2>&1 || { echo "walkthrough: Docker is not available (the throwaway PostgreSQL needs it)" >&2; exit 3; }

# The app's project among src/*/: it references the web part of the base and is a program (Sdk.Web or OutputType Exe), not a library such as App.Core
# (the order of the folder names, which depends on the locale, plays no part); of several, the one named like the repository (its origin, then its folder; without case), else the shortest name.
pick_project() {
  # $1 and the rest: the names the app may go by (its origin's repository name, its folder name), compared without case; of several programs with
  # none of those names, the one with the shortest folder name (JulOS before JulOS.SignIn), whatever the locale's order
  local p first="" fallback="" w n
  for p in $(printf '%s\n' src/*/ | LC_ALL=C sort); do
    p="${p%/}"
    grep -qs 'Base.Web' "$p"/*.csproj || continue
    [ -n "$fallback" ] || fallback="$p"
    grep -qsE 'Sdk="Microsoft\.NET\.Sdk\.Web"|<OutputType>Exe</OutputType>' "$p"/*.csproj || continue
    n="$(basename "$p" | tr '[:upper:]' '[:lower:]')"
    for w in "$@"; do [ -z "$w" ] || [ "$n" != "$(printf '%s' "$w" | tr '[:upper:]' '[:lower:]')" ] || { echo "$p"; return; }; done
    if [ -z "$first" ] || [ "${#p}" -lt "${#first}" ]; then first="$p"; fi
  done
  echo "${first:-$fallback}"
}

project="${WALK_PROJECT:-}"
if [ -z "$project" ] && [ "$in_base" -eq 1 ] && [ -f scripts/lib.sh ]; then project="$(sed -n 's/^START_APP_DIR="\(.*\)"$/\1/p' scripts/lib.sh | head -n1)"; fi
if [ -z "$project" ]; then
  origin_name="$(git -C "$root" remote get-url origin 2>/dev/null | sed 's#.*/##; s#\.git$##')"
  project="$(pick_project "$origin_name" "$(basename "$root")")"
fi
[ -n "$project" ] && ls "$project"/*.csproj >/dev/null 2>&1 || { echo "walkthrough: no project of the app found (WALK_PROJECT names its folder)" >&2; exit 2; }
csproj="$(ls "$project"/*.csproj | head -n1)"
[ "$in_base" -eq 0 ] || extras="$(cd "$project" && pwd)"

name="$(basename "$root")"
# one folder per checkout, not per app name: two copies of one app (a worktree, a scratch copy) walked at the same time pruned each other's
# running folder (decision 537); the mark is the checksum (cksum) of the checkout's path
home="${XDG_DATA_HOME:-$HOME/.local/share}/base-walkthrough/$name-$(printf '%s' "$root" | cksum | cut -d' ' -f1)"
out="$home/$(date +%Y%m%d-%H%M%S)"
work="$(mktemp -d)"
pg="walk-pg-$$"
app_pid=""
cleanup() {
  # the browser of this run (its profile is under $work) never outlives it, also when the run broke off or the tool died: the whole set of its processes is stopped
  pkill -f -- "--user-data-dir=$work" 2>/dev/null; pkill -f -- "$work/" 2>/dev/null
  [ -z "$app_pid" ] || { kill "$app_pid" 2>/dev/null; wait "$app_pid" 2>/dev/null; }
  docker rm -f -v "$pg" >/dev/null 2>&1
  # the app's own log stays beside the pictures, also when the app did not start, so a failed run can be read afterwards
  [ -f "$work/app.log" ] && mkdir -p "$out" && cp "$work/app.log" "$out/app.log"
  [ -f "$work/build.log" ] && mkdir -p "$out" && cp "$work/build.log" "$out/build.log"
  rm -rf "$work"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM       # a stop is an exit, so the cleanup above runs
# the browser profile and Chromium's own temporary folders (org.chromium.Chromium.*) live under $work, so the trap removes them whatever happens;
# $work is short on purpose: Chromium's socket path inside it must stay under the 108 characters of a Unix socket
export TMPDIR="$work"
# a path for .NET and Chromium: on Windows (Git Bash) the Windows form with forward slashes, elsewhere the path as it is
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
if command -v cygpath >/dev/null 2>&1; then export TMP="$(native "$work")" TEMP="$(native "$work")"; fi
# the shell walkthrough.cs starts for the seed and the SQL: this one (on Windows "bash" alone would be WSL's)
export WALK_BASH="$(native "$BASH")"

export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
if [ "${WALK_BUILT:-}" != 1 ]; then
  nice -n 10 dotnet build "$csproj" -clp:ErrorsOnly >"$work/build.log" 2>&1 || { tail -n 30 "$work/build.log" >&2; echo "walkthrough: the app does not build" >&2; exit 2; }
fi
dll="$(dotnet msbuild "$csproj" -getProperty:TargetPath 2>/dev/null)"
[ -f "$dll" ] || { echo "walkthrough: the built app was not found ($dll)" >&2; exit 2; }

# the database: the same image as the app's stack, no volume that stays, a port on this machine only, gone at the end
image="$(grep -ohE 'image: +postgres:[A-Za-z0-9._-]+' docker-compose.yml templates/app/docker-compose.yml 2>/dev/null | head -n1 | sed 's/image: *//')"
. "$here/probe-db.sh"; probe_sweep; probe="$(probe_args "${image:-postgres}" walk)" || { echo "walkthrough: the PostgreSQL image is missing" >&2; exit 2; }
# shellcheck disable=SC2086 # the probe arguments are words on purpose
MSYS_NO_PATHCONV=1 docker run -d --rm --name "$pg" $probe -e POSTGRES_PASSWORD=walk-throwaway -p 127.0.0.1::5432 ${WALK_DOCKER_ARGS:-} "${image:-postgres}" >/dev/null || { echo "walkthrough: the throwaway PostgreSQL did not start" >&2; exit 2; }
port="$(docker port "$pg" 5432/tcp | head -n1 | sed 's/.*://')"
for _ in $(seq 1 120); do docker exec "$pg" pg_isready -U postgres >/dev/null 2>&1 && break; sleep 0.5; done

# the app: from its build, on a free port of this machine, with a data folder and a setup code of this run only
code="$(head -c 8 /dev/urandom | od -An -tx1 | tr -d ' \n')"
( cd "$project" && BASE_DB="Host=127.0.0.1;Port=$port;Database=postgres;Username=postgres;Password=walk-throwaway" BASE_DATA="$(native "$work/data")" BASE_SETUP_CODE="$code" \
    ASPNETCORE_URLS="http://127.0.0.1:0" exec nice -n 10 dotnet "$dll" ${WALK_APP_ARGS:-} ) >"$work/app.log" 2>&1 &
app_pid=$!
address=""
for _ in $(seq 1 240); do
  address="$(grep -oE 'Now listening on: http://[0-9.]+:[0-9]+' "$work/app.log" | head -n1 | sed 's/.*: //')"
  [ -z "$address" ] || break
  kill -0 "$app_pid" 2>/dev/null || break
  sleep 0.5
done
[ -n "$address" ] || { tail -n 30 "$work/app.log" >&2; echo "walkthrough: the app did not start" >&2; exit 2; }

export WALK_SQL="docker exec -i $pg psql -U postgres -At -q -v ON_ERROR_STOP=1"
[ ! -f "$extras/walkthrough-pages.txt" ] || export WALK_PAGES="$extras/walkthrough-pages.txt"
export WALK_IN_BASE="$in_base"          # the behaviours of the start app's own pages run in the base repository, or where the pages file says @behaviours
[ ! -f "$extras/walkthrough-seed.sql" ] || export WALK_AFTER_SETUP="docker exec -i $pg psql -U postgres -q -v ON_ERROR_STOP=1 < '$extras/walkthrough-seed.sql' >/dev/null"
# Git Bash on Windows turns "name=/path" into a Windows path when it starts a Windows program: this one stays as it is
export MSYS2_ENV_CONV_EXCL="WALK_PICTURES${MSYS2_ENV_CONV_EXCL:+;$MSYS2_ENV_CONV_EXCL}"
[ -z "$pictures_dir" ] || { out="$pictures_dir"; export WALK_PICTURES="$pictures"; }
[ -z "$styles_dir" ] || { out="$styles_dir"; export WALK_STYLES="$(native "$styles_dir")"; }
if [ "${#flows[@]}" -gt 0 ]; then
  # the flow runner makes the test account itself; the app's log lands beside its screenshots (FLOW_OUT)
  export FLOW_OUT="${FLOW_OUT:-${XDG_DATA_HOME:-$HOME/.local/share}/base-flows/$(date +%Y%m%d-%H%M%S)-$$}"
  out="$FLOW_OUT"
  status=0
  FLOW_SETUP_CODE="$code" WALK_CHROME="$chrome" "$here/flows.sh" "$address" "${flows[@]}" || status=$?
  ls -1dt "${XDG_DATA_HOME:-$HOME/.local/share}"/base-flows/*/ 2>/dev/null | tail -n +6 | xargs -r rm -rf
  exit "$status"
fi
mkdir -p "$out"
status=0
WALK_CHROME="$chrome" nice -n 10 dotnet run "$here/walkthrough.cs" -- "$address" "$(native "$out")" "$code" || status=$?
[ -z "$pictures_dir" ] && [ -z "$styles_dir" ] || exit "$status"           # the README's folder and the style folder are not pruned
# keep only the last run (the disk, decision 476)
ls -1dt "$home"/*/ 2>/dev/null | tail -n +2 | xargs -r rm -rf
# remember whose runs these are; the folders of a checkout or worktree that is gone are removed (only folders with this mark, decision 476)
native "$root" > "$home/.root"
for d in "$home"/../*/; do
  [ -f "$d.root" ] || continue
  r="$(cat "$d.root")"
  # a checkout that is gone, or this checkout's folder of the old layout without the mark (before decision 537)
  if [ -n "$r" ] && { [ ! -d "$r" ] || { [ "$r" = "$(native "$root")" ] && [ "$(cd "$d" && pwd)" != "$(cd "$home" && pwd)" ]; }; }; then rm -rf "$d"; fi
done
exit "$status"
