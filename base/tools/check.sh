#!/usr/bin/env bash
# The one check before every push (TEST-03): the build, the rules the files can show, the tests, and the walkthrough in a browser.
# Each step says ok, FAIL or SKIP in one line; the last line is "check: green" or "check: red (what failed)", and the exit code says the same.
#
#   base/tools/check.sh [--quick]      in an app (in the base repository: tools/check.sh checks the base and its start app)
#   ... --quick --shard i/n            only the tests of shard i of n (tools/shard.sh, decision 983); --quick --part guards: everything but the tests.
#                                      The workflow on GitHub runs these on several runners side by side; tools/shard-proof.sh proves that together they ran all.
#
# An app of 1.0 (its base/ has src/Base.Ui) also gets the budget step: its tests include the app's PageBudgetTests (service calls, trips and size of every page, PERF-02,
# PERF-04), and the walkthrough prints the table of times. Since decision 725 (the owner, 13 Dec) the check blocks only on the build, the tests (security
# tests among them), the migration and the guards of the base; what the walkthrough measures (layout shifts, page times, budgets) and a page over its budget
# are warnings, named under their step and counted in the last line. An app must HAVE a PageBudgetTests.
# One more look at the kit layer (KIT-07, an app only): "ui guard" (tools/ui-guard.sh) names CSS beyond tokens and free classes beyond the layout helpers that are not on
# scripts/ui-allow.txt yet; a warning, never red (decision 1078). "kit overrides" (tools/kit-override.py) is red: an app never changes a part of the kit from outside (decision 1120),
# and its own CSS only shrinks (scripts/own-css.txt, decision 1133).
# --quick leaves the walkthrough out (for a change no page shows). A step that cannot run on this machine (no Docker, no Chromium) is
# skipped and named in the last line; it never turns the check red. BASE_REPO names the base repository for the file rules (default: ../base).
# Logs of a red run stay in ~/.cache/base-check/<app>/ for reading.
set -uo pipefail
# a machine with the job queue devq runs this script in one of its slots (C-08: builds and browsers one after another); a run inside a held slot
# (DEVQ_HELD=1, which devq and this line set) goes on at once, so check.sh and its walkthrough share one slot; no devq (Windows): runs as it is
if [ -z "${DEVQ_HELD:-}" ] && command -v devq >/dev/null 2>&1; then exec devq env DEVQ_HELD=1 nice -n 10 bash "$0" "$@"; fi

# a full disk stopped the whole machine once (LESSONS): nothing heavy starts above 85 % on the disk of this folder (the capacity is the field
# before the mount point, so a file system name with a space, such as Git Bash's "C:/Program Files/Git", is read right)
disk_full() { local used; used=$(df -P "$(dirname "$0")" | awk 'NR==2 { v = $(NF-1); sub("%", "", v); print v }'); case "$used" in ""|*[!0-9]*) return 1 ;; esac; [ "$used" -gt 85 ] && { echo "the disk is ${used} % full: free some room first (no build, browser or test above 85 %)" >&2; return 0; }; return 1; }
if disk_full; then exit 2; fi
here="$(cd "$(dirname "$0")" && pwd)"
if [ -f "$here/../MANIFEST" ]; then root="$(cd "$here/../.." && pwd)"; is_app=1; else root="$(cd "$here/.." && pwd)"; is_app=0; fi
cd "$root" || exit 2
quick=0; shard=""; part=""
usage() { echo "usage: check.sh [--quick [--shard i/n | --part guards]]" >&2; exit 2; }
while [ $# -gt 0 ]; do
  case "$1" in
    --quick) quick=1 ;;
    --shard) shard="${2:-}"; [[ "$shard" =~ ^([1-9][0-9]*)/([1-9][0-9]*)$ ]] && [ "${BASH_REMATCH[1]}" -le "${BASH_REMATCH[2]}" ] || usage; shift ;;
    --part) part="${2:-}"; [ "$part" = guards ] || usage; shift ;;
    *) usage ;;
  esac
  shift
done
[ -z "$shard$part" ] || [ "$quick" -eq 1 ] || usage
[ -z "$shard" ] || [ -z "$part" ] || usage

export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_UI_LANGUAGE=en
logs="${XDG_CACHE_HOME:-$HOME/.cache}/base-check/$(basename "$root")"
if [ -n "$shard" ]; then
  . "$here/shard.sh"
  export CHECK_SHARD_OUT="${CHECK_SHARD_OUT:-$logs-shard-${shard%/*}}"; rm -rf "$CHECK_SHARD_OUT"
fi
rm -rf "$logs"; mkdir -p "$logs"
start=$SECONDS
failed=(); notes=(); warnings=()

# step NAME COMMAND...: runs quietly; shows the end of the log only when it fails. Exit code 3 means "cannot run here": skipped, not failed.
step() {
  local name="$1" log="$logs/${1//[^a-zA-Z0-9]/-}.log" t=$SECONDS code=0
  shift
  "$@" >"$log" 2>&1 || code=$?
  if [ "$code" -eq 0 ]; then printf '  ok   %s (%s s)\n' "$name" "$((SECONDS - t))"
  elif [ "$code" -eq 3 ]; then printf '  SKIP %s: %s\n' "$name" "$(tail -n1 "$log")"; notes+=("$name not run")
  else
    printf '  FAIL %s (%s s)\n' "$name" "$((SECONDS - t))"
    # the lines that name a failure first (a failed test, a compiler error, a fault of the walkthrough), else the end of the log
    # colour codes off first (decision 620): on a GitHub runner the test lines start with them, and the grep found nothing
    local plain="$log.plain"
    sed -E 's/\x1b\[[0-9;?]*[A-Za-z]//g' "$log" >"$plain"
    if grep -qE '^failed |^- |: error |^error' "$plain"; then grep -E -A8 '^failed |^- |: error |^error' "$plain" | head -n 40 | sed 's/^/       /'
    else tail -n 25 "$plain" | sed 's/^/       /'; fi
    # on GitHub (CI is set) also the last 30 lines, since the log file stays on the runner
    if [ -n "${CI:-}" ]; then echo "       --- the last 30 lines of the log:"; tail -n 30 "$plain" | sed 's/^/       /'; fi
    printf '       log: %s\n' "$log"
    failed+=("$name")
  fi
}

# the tests: the app's own scripts/test.sh when it has one, else every test project with a throwaway PostgreSQL (TEST-01)
tests() {
  local shard_filter=()
  [ -z "$shard" ] || shard_plan "${shard%/*}" "${shard#*/}" || return 1
  if [ -x scripts/test.sh ]; then
    command -v docker >/dev/null 2>&1 || [ -n "${BASE_TEST_DB:-}" ] || { echo "Docker is not available and BASE_TEST_DB is not set"; return 3; }
    # a shard with no class runs nothing
    [ -z "$shard" ] || shard_filter_for || return 0
    nice -n 10 scripts/test.sh "${shard_filter[@]}"; return
  fi
  local projects; projects="$(ls tests/*/*.csproj 2>/dev/null)"
  [ -n "$projects" ] || { echo "the app has no tests yet"; return 3; }
  if [ -z "${BASE_TEST_DB:-}" ]; then
    command -v docker >/dev/null 2>&1 || { echo "Docker is not available and BASE_TEST_DB is not set"; return 3; }
    local pg="check-pg-$$" port probe
    . "$here/probe-db.sh"; probe_sweep; probe="$(probe_args postgres:18 check)" || { echo "no PostgreSQL image for the tests"; return 1; }
    # shellcheck disable=SC2086 # the probe arguments are words on purpose
    MSYS_NO_PATHCONV=1 docker run -d --rm --name "$pg" $probe -e POSTGRES_DB=base -e POSTGRES_USER=base -e POSTGRES_PASSWORD=test-throwaway -p 127.0.0.1::5432 postgres:18 >/dev/null || return 1
    trap 'docker rm -f -v "'"$pg"'" >/dev/null 2>&1' RETURN
    port="$(docker port "$pg" 5432/tcp | head -n1 | sed 's/.*://')"
    for _ in $(seq 1 120); do docker exec "$pg" pg_isready -U base -d base >/dev/null 2>&1 && break; sleep 0.5; done
    export BASE_TEST_DB="Host=127.0.0.1;Port=$port;Database=base;Username=base;Password=test-throwaway"
  fi
  local p code=0
  # `--project` is the form of Microsoft.Testing.Platform (global.json "test": {"runner": ...}, xunit.v3); an app still on the older runner (xunit 2) takes the project as a plain argument (decision 573)
  local mtp=""; grep -qs 'Microsoft.Testing.Platform' "$root/global.json" && mtp="--project"
  [ -z "$shard" ] || projects="$(shard_projects)"
  for p in $projects; do
    [ -z "$shard" ] || shard_filter_for "$p" || continue
    nice -n 10 dotnet test $mtp "$p" "${shard_filter[@]}" || code=1
  done
  return $code
}

# the rules the files can show: check-app.sh of the base repository, when it is on this machine
rules() {
  local repo="${BASE_REPO:-$root/../base}"
  [ -x "$repo/scripts/check-app.sh" ] || { echo "the base repository is not at $repo (BASE_REPO names it)"; return 3; }
  "$repo/scripts/check-app.sh" "$root"
}

# the budget step (1.0, PERF-02, PERF-04): the app must have its page budget test. The test itself runs in "tests" with all the others.
budget_test() {
  grep -rlq 'PageBudgetTests' tests --include=*.cs 2>/dev/null || { echo "the app has no PageBudgetTests (a test that asks every page and compares its calls, trips and size with its budget; new-app.sh writes one)"; return 1; }
}

# the walkthrough reports, it is not a gate (decision 725, the owner of 13 Dec): it exits 1 for every fault it measured (a layout shift, a page time, a budget,
# a page wider than its window, a console error); those faults become warnings under its step and the step is ok. Exit 2 (the walk itself broke, as when
# the app does not start) stays red, exit 3 (no Chromium, no Docker) is skipped.
walk_run() {
  local code=0
  "$here/walkthrough.sh" || code=$?
  [ "$code" -eq 1 ] && code=0
  return "$code"
}

# a stale index of RULES.md or GUIDE.md is a warning: the rules are a guide since decision 725
rules_index() { scripts/rules-index.sh --check || echo "- the indexes of RULES.md or GUIDE.md are stale: run scripts/rules-index.sh" >"$logs/index-stale.txt"; return 0; }

# prints the lines of a file as warnings under the step before and counts them for the last line
warn_lines() {
  local f="$1" n
  [ -s "$f" ] || return 0
  n=$(wc -l <"$f")
  head -n 15 "$f" | sed -E 's/^(- )?/       warning: /'
  [ "$n" -le 15 ] || echo "       ... and $((n - 15)) more (log: $logs)"
  warnings+=("$n")
}

# a merge whose conflict was not resolved leaves its markers in a file that may still build (a CHANGELOG, a CSS or a text file): a line that starts with
# seven < or > and a space or the line end is red, in every tracked text file (the 18:00 review of 18 Dec)
conflict_markers() {
  local hits
  hits="$(git -C "$root" grep -InE '^(<{7}|>{7})( |$)' -- . 2>/dev/null | head -n 20)"
  [ -z "$hits" ] && return 0
  echo "a conflict was not resolved (merge markers left in the files):"; echo "$hits"; return 1
}

sln="$(ls ./*.slnx ./*.sln 2>/dev/null | head -n1)"
[ -n "$sln" ] || { echo "check: red (no solution file in $root)"; exit 1; }
if [ -n "$shard" ]; then
  step "build" shard_build
  if [ ${#failed[@]} -eq 0 ]; then
    export BASE_BUDGET_REPORT="$logs/budget-over.txt"; : >"$BASE_BUDGET_REPORT"
    step "tests" tests
    warn_lines "$BASE_BUDGET_REPORT"
    if [ -f "$CHECK_SHARD_OUT/classes.ran" ]; then
      shard_count "$logs/tests.log"
      echo "       shard $shard: $(grep -c . "$CHECK_SHARD_OUT/classes.ran") of $(grep -c . "$CHECK_SHARD_OUT/classes.all") classes, $(cat "$CHECK_SHARD_OUT/total") tests run, $(cat "$CHECK_SHARD_OUT/listed") listed in all"
    fi
  fi
  notes+=("shard $shard: the tests only")
else
step "conflict markers" conflict_markers
step "build" nice -n 10 dotnet build "$sln" -clp:ErrorsOnly
fi
if [ -z "$shard" ] && [ ${#failed[@]} -eq 0 ]; then
  [ "$is_app" -eq 0 ] || step "file rules" rules
  # an app that changes a part of the kit from outside is red (decision 1120, the owner): the part is made better in base
  [ "$is_app" -eq 0 ] || step "kit overrides" "$here/kit-override.py"
  # an app that styles something of its own is named, never red: looks do not hold a version back (decision 1078)
  [ "$is_app" -eq 0 ] || { "$here/ui-guard.sh" 2>&1 | grep -E '^  (css|class)' >"$logs/ui-guard.txt"; echo "  ok   ui guard ($(wc -l <"$logs/ui-guard.txt") new)"; warn_lines "$logs/ui-guard.txt"; }
  # the base only: an app does not have these scripts. The guard of the major version, a fresh app that builds and is clean, and the move of a 0.x app
  if [ "$is_app" -eq 0 ]; then
    step "rules index" rules_index
    warn_lines "$logs/index-stale.txt"
    step "sync guard" scripts/test-sync-guard.sh
    step "lift apps" scripts/test-lift-apps.sh
    step "check-gh script" scripts/test-check-gh.sh
    # --part guards: the workflow runs it in its own job (new-app)
    [ "$part" = guards ] || step "new app" scripts/test-new-app.sh
    step "migration" scripts/test-migrate.sh
    step "layout check" scripts/test-check-layout.sh
    step "access guard" scripts/test-access-guard.sh
    step "ui guard script" scripts/test-ui-guard.sh
    step "kit override script" scripts/test-kit-override.sh
    step "walkthrough pages" scripts/test-walkthrough-pages.sh
    step "walkthrough project" scripts/test-walkthrough-project.sh
    step "shards" scripts/test-shard.sh
  elif [ -d base/src/Base.Ui ]; then
    step "page budgets" budget_test
  fi
  if [ "$part" != guards ]; then
    export BASE_BUDGET_REPORT="$logs/budget-over.txt"; : >"$BASE_BUDGET_REPORT"
    step "tests" tests
    warn_lines "$BASE_BUDGET_REPORT"      # pages over their budget in calls, trips or size (an app's PageBudgetTests): reported, not red (decision 725)
  fi
  if [ "$part" = guards ]; then notes+=("guards only: no tests")
  elif [ "$quick" -eq 1 ]; then notes+=("walkthrough left out (--quick)")
  else
    # what the walkthrough saw, the folder of the pictures, the table of times of an app of 1.0 and the pages over 30 ms (named, not red), under the line of its step
    walk() {
      local log="$logs/${1//[^a-zA-Z0-9]/-}.log"
      WALK_BUILT=1 step "$1" walk_run
      grep -E '^[0-9]+ views|^Pictures:' "$log" 2>/dev/null | sed 's/^/       /'
      if grep -q '^| page | ms (median' "$log" 2>/dev/null; then
        sed -n '/^| page | ms (median/,/^Budgets:/p' "$log" | sed 's/^/       /'
      fi
      grep -E '^- ' "$log" 2>/dev/null >"$logs/walk-faults.txt"
      warn_lines "$logs/walk-faults.txt"
    }
    # in the base repository the walkthrough walks the start app named in scripts/lib.sh (START_APP_DIR)
    # the start app runs with its desk (--desk-demo) so the behaviours of the desktop wall can keep what they change (decision 737); WALK_NODESK keeps the
    # walk's own visits on the pages themselves, which the desk would otherwise catch (decision 503)
    WALK_NODESK="${WALK_NODESK:-1}" WALK_APP_ARGS="${WALK_APP_ARGS:---desk-demo}" walk "walkthrough"
  fi
fi

if [ ${#warnings[@]} -gt 0 ]; then w=0; for n in "${warnings[@]}"; do w=$((w + n)); done; notes+=("$w warning(s), named above"); fi
extra=""
[ ${#notes[@]} -eq 0 ] || extra=" ($(IFS=';'; echo "${notes[*]}" | sed 's/;/; /g'))"
echo "time: $((SECONDS - start)) s"
if [ ${#failed[@]} -gt 0 ]; then
  echo "check: red ($(IFS=','; echo "${failed[*]}" | sed 's/,/, /g'))$extra"
  exit 1
fi
rm -rf "$logs"
echo "check: green$extra"
