#!/usr/bin/env bash
# The full check on GitHub before a merge into dev (TEST-03, decision 730): pushes the branch, starts the workflow "tests" (base) or "build" (app) for it
# with `gh workflow run --ref <branch>` (or takes the run its push started), waits for that run and says green or red. While working, run the build and the tests of what you change locally.
# For a public repository only (its runners are free and run in parallel); a private one uses the local queue (devq) with tools/check.sh.
#
#   tools/check-gh.sh                  in the base repository
#   base/tools/check-gh.sh             in an app
#
# Works from any folder of the repository or a worktree. Refuses (exit 2, one line) when gh is missing or not signed in, the repository is not
# public, the working tree has uncommitted changes, or the branch is main. Pushes with a plain `git push -u origin HEAD`, never forced.
# The last line is "check: green (GitHub run <url>)" or "check: red (GitHub run <url>)" with at most 40 failing lines above it.
# Exit code: 0 green, 1 red, 2 could not run. The full log stays in ~/.cache/base-check/<repo>/gh-<run id>.log.
set -uo pipefail

die() { echo "check: could not run ($*)" >&2; exit 2; }

command -v gh >/dev/null 2>&1 || die "gh is not installed"
gh auth status >/dev/null 2>&1 || die "gh is not signed in: run gh auth login"
root="$(git rev-parse --show-toplevel 2>/dev/null)" || die "not inside a git repository"
cd "$root" || exit 2
[ "$(gh repo view --json visibility --jq .visibility 2>/dev/null)" = PUBLIC ] || die "the repository is not public, so GitHub minutes cost money: use tools/check.sh through devq"
[ -z "$(git status --porcelain)" ] || die "uncommitted changes: commit them first"
branch="$(git rev-parse --abbrev-ref HEAD)"
[ "$branch" != HEAD ] || die "no branch (detached HEAD)"
[ "$branch" != main ] || die "the branch is main: check on a work branch"

repo="$(gh repo view --json name --jq .name)"
logs="${XDG_CACHE_HOME:-$HOME/.cache}/base-check/$repo"
mkdir -p "$logs"
start=$SECONDS

git push -u origin HEAD >"$logs/gh-push.log" 2>&1 || { tail -n 5 "$logs/gh-push.log" >&2; die "git push failed"; }
sha="$(git rev-parse HEAD)"

# start the workflow for this branch: tests in the base, build in an app
workflow=build; [ -f .github/workflows/tests.yml ] && workflow=tests
# A push to a work branch starts nothing (decision 730). An app whose workflow still has the older `push:` without `branches:` gets a run from the push above;
# a second one would cancel it (both are in one concurrency group, decision 983), so that run is awaited instead.
event=workflow_dispatch
if [ "$(awk '/^  push:/ { getline; print; exit }' ".github/workflows/$workflow.yml" 2>/dev/null | grep -c 'branches')" = 0 ] && grep -q '^  push:' ".github/workflows/$workflow.yml" 2>/dev/null \
   && ! grep -q 'Everything up-to-date' "$logs/gh-push.log"; then
  event=push
else
  gh workflow run "$workflow" --ref "$branch" >"$logs/gh-start.log" 2>&1 || { tail -n 5 "$logs/gh-start.log" >&2; die "gh workflow run $workflow failed"; }
fi

# the run just started for this commit: GitHub needs a few seconds to list it
id=""
for _ in $(seq 1 18); do
  id="$(gh run list --workflow "$workflow" --branch "$branch" --event "$event" --json databaseId,headSha --jq "[.[] | select(.headSha == \"$sha\")][0].databaseId // empty" 2>/dev/null)"
  [ -z "$id" ] || break
  sleep 10
done
[ -n "$id" ] || die "no run of the workflow $workflow for $sha within 3 minutes"

log="$logs/gh-$id.log"
url="$(gh run view "$id" --json url --jq .url)"
# Wait for the run with ONE conditional call a minute. "gh run watch" makes several calls each time, and GitHub allows 5000 an hour for all chats of the
# owner together: on 22 Dec 2026 that ran out, every check stopped, and a lost connection was reported as "red". An unchanged answer (304) costs nothing
# of the allowance; a call that fails (no network, allowance used up) is no result: keep waiting, and after two hours say "could not run" (2), never "red".
full="$(gh repo view --json nameWithOwner --jq .nameWithOwner)" || die "gh does not answer"
etag=""; conclusion=""; until_s=$((SECONDS + ${CHECK_GH_MAX_S:-7200}))
while [ "$SECONDS" -lt "$until_s" ]; do
  answer="$(gh api -i ${etag:+-H "If-None-Match: $etag"} "repos/$full/actions/runs/$id" 2>/dev/null | tr -d '\r')"
  if grep -qE '^HTTP/[0-9.]+ 200' <<< "$answer"; then
    etag="$(sed -n 's/^[Ee][Tt][Aa][Gg]: //p' <<< "$answer" | head -n 1)"
    # the run's own fields: the first "status" and "conclusion" of the answer (the repository inside it has neither)
    if [ "$(grep -oE '"status": *"[a-z_]+"' <<< "$answer" | head -n 1 | grep -oE '[a-z_]+"$')" = 'completed"' ]; then
      conclusion="$(grep -oE '"conclusion": *"[a-z_]+"' <<< "$answer" | head -n 1 | sed -E 's/.*"([a-z_]+)"$/\1/')"; break
    fi
  fi
  sleep "${CHECK_GH_EVERY_S:-60}"
done
[ -n "$conclusion" ] || die "no result of the GitHub run $url within the time limit"
code=1; [ "$conclusion" != success ] || code=0
: >"$log"

# one line per job when cheaply available
gh run view "$id" --json jobs --jq '.jobs[] | "  \(if .conclusion == "success" then "ok  " else "FAIL" end) \(.name)"' 2>/dev/null

if [ "$code" -eq 0 ]; then
  echo "time: $((SECONDS - start)) s"
  echo "check: green (GitHub run $url)"
  exit 0
fi
gh run view "$id" --log-failed >>"$log" 2>&1
sed -i -E 's/\x1b\[[0-9;?]*[A-Za-z]//g' "$log"          # colour codes off, so the grep below finds the failing lines (decision 620)
# the lines that name a failure (a failed test, a compiler error, a failed step), else the end of the log
if grep -qE 'failed |: error |^error|FAIL' "$log"; then grep -E 'failed |: error |^error|FAIL' "$log" | head -n 40 | sed 's/^/       /'
else tail -n 40 "$log" | sed 's/^/       /'; fi
echo "       log: $log"
echo "time: $((SECONDS - start)) s"
echo "check: red (GitHub run $url)"
exit 1
