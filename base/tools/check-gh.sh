#!/usr/bin/env bash
# The full check on GitHub before a merge into dev (TEST-03, decision 730): pushes the branch, starts the workflow "tests" (base) or "build" (app) for it
# with `gh workflow run --ref <branch>` (or takes the run its push started, whatever the workflow's file is called), waits for that run and says green or red. While working, run the build and the tests of what you change locally.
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

# The workflow to start when nothing runs yet: tests in the base, build in an app.
workflow=build; [ -f .github/workflows/tests.yml ] && workflow=tests
# A push to a work branch starts nothing in the base (decision 730). An app may start its check with the push, from a file of any name (server.yml with "name: build"):
# that run is the one to wait for (decision 1136), found by the commit and the workflow's own name in this branch's file, and a second one would cancel it (one concurrency group, decision 983).
# the run of <event> for this commit, asked every few seconds for at most <seconds>
# GitHub names a run after the workflow on the DEFAULT branch, so a push run is judged by the file as this branch has it (decision 1140): its "name:" is build or tests
push_run() {
  local run flow path
  while read -r run flow; do
    [ -n "$flow" ] || continue
    path="$(gh api "repos/{owner}/{repo}/actions/workflows/$flow" --jq .path 2>/dev/null)"
    if git show "HEAD:$path" 2>/dev/null | grep -qE "^name:[[:space:]]*[\"']?(build|tests)[\"']?[[:space:]]*(#.*)?\r?$"; then echo "$run"; return 0; fi
  done < <(gh run list --branch "$branch" --commit "$sha" --event push --json databaseId,workflowDatabaseId --jq '.[] | "\(.databaseId) \(.workflowDatabaseId)"' 2>/dev/null)
}
find_run() { # find_run <event> <seconds>
  local until=$((SECONDS + $2))
  while :; do
    if [ "$1" = push ]; then id="$(push_run)"; else
      id="$(gh run list --branch "$branch" --commit "$sha" --event "$1" --json databaseId,workflowName --jq '[.[] | select(.workflowName == "tests" or .workflowName == "build")][0].databaseId // empty' 2>/dev/null)"
    fi
    [ -z "$id" ] || return 0
    [ "$SECONDS" -lt "$until" ] || return 1
    sleep "${CHECK_GH_FIND_EVERY_S:-5}"
  done
}
id=""
if ! grep -q 'Everything up-to-date' "$logs/gh-push.log" && grep -qsE '^  push:|^on:.*push' .github/workflows/*.yml .github/workflows/*.yaml; then
  find_run push "${CHECK_GH_PUSH_S:-30}" || true
fi
if [ -z "$id" ]; then
  if gh workflow run "$workflow" --ref "$branch" >"$logs/gh-start.log" 2>&1; then
    find_run workflow_dispatch "${CHECK_GH_START_S:-180}" || die "no run of the workflow $workflow for $sha within 3 minutes"
  else
    # nothing to start by hand: the run an earlier push started for this commit, or one that GitHub lists late
    find_run push "${CHECK_GH_PUSH_S:-30}" || { tail -n 5 "$logs/gh-start.log" >&2; die "gh workflow run $workflow failed and no push started a run for $sha"; }
  fi
fi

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
