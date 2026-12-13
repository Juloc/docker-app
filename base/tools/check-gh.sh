#!/usr/bin/env bash
# The quick check on GitHub (TEST-03): pushes the branch, waits for the run of the workflow "tests" (base) or "build" (app) and says green or red.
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

# the run of the tests (base) or build (app) workflow for this commit: GitHub needs a few seconds to start it
id=""
for _ in $(seq 1 18); do
  id="$(gh run list --commit "$sha" --json databaseId,workflowName --jq '[.[] | select(.workflowName == "tests" or .workflowName == "build")][0].databaseId // empty' 2>/dev/null)"
  [ -z "$id" ] || break
  sleep 10
done
[ -n "$id" ] || die "no run of the workflow tests or build for $sha within 3 minutes"

log="$logs/gh-$id.log"
url="$(gh run view "$id" --json url --jq .url)"
code=0
gh run watch "$id" --exit-status --interval 20 >"$log" 2>&1 || code=$?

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
