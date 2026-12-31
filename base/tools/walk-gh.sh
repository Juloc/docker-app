#!/usr/bin/env bash
# The walkthrough (TEST-04) on GitHub instead of on this machine: pushes a throwaway branch walk/<commit>, runs tools/walkthrough.sh there, fetches the pictures and
# summary.md and deletes the branch and the artifact again. The machine only waits, so it needs no devq slot.
#
#   base/tools/walk-gh.sh [folder]     in an app (tools/walk-gh.sh in the base); folder: where the pictures go, default ~/.cache/base-check/<repo>/walk-<commit>
#
# WALK_BEHAVE="long list" WALK_ONLY=zzz-none tools/walk-gh.sh runs only the behaviours whose name holds these words, WALK_ONLY only the pages (as walkthrough.sh).
# Walks the last commit, never uncommitted work. For a public repository only. While it runs, anyone may download the artifact, so scripts/walkthrough-seed.sql holds
# made-up rows only (C-06). One run per repository at a time: a branch walk/* on GitHub means one is under way (or was cut off: delete that branch by hand).
# The last line is "walk: pictures in <folder> (GitHub run <url>)". Exit code: 0 pictures fetched, 1 the walk made none, 2 could not run. The pictures are to be looked at (TEST-02).
set -uo pipefail

die() { echo "walk: could not run ($*)" >&2; exit 2; }

command -v gh >/dev/null 2>&1 || die "gh is not installed"
gh auth status >/dev/null 2>&1 || die "gh is not signed in (gh auth login), or GitHub answers nobody for now (the shared limit of calls)"
root="$(git rev-parse --show-toplevel 2>/dev/null)" || die "not inside a git repository"
cd "$root" || exit 2
read -r repo visibility < <(gh repo view --json nameWithOwner,visibility --jq '"\(.nameWithOwner) \(.visibility)"' 2>/dev/null)
[ "${visibility:-}" = PUBLIC ] || die "the repository is not public: use tools/walkthrough.sh through devq"
[ -z "$(git status --porcelain)" ] || echo "walk: uncommitted changes are not in the pictures" >&2

flow=.github/workflows/build.yml; tool=base/tools/walkthrough.sh
[ -f .github/workflows/tests.yml ] && { flow=.github/workflows/tests.yml; tool=tools/walkthrough.sh; }
[ -f "$flow" ] && [ -f "$tool" ] || die "no $flow or no $tool here"
short="$(git rev-parse --short=8 HEAD)"; branch="walk/$short"
out="${1:-${XDG_CACHE_HOME:-$HOME/.cache}/base-check/${repo##*/}/walk-$short}"
case "$out" in /*) ;; *) out="$PWD/$out" ;; esac
[ ! -d "$out" ] || [ -z "$(ls -A "$out")" ] || die "$out is not empty"
busy="$(git ls-remote origin 'refs/heads/walk/*' 2>/dev/null)" || die "origin does not answer"
[ -z "$busy" ] || die "a walk is under way: ${busy##*refs/heads/}"

# the pinned actions of the repository's own workflow (OPS-06); the upload is pinned here
checkout="$(grep -m1 -oE 'actions/checkout@[0-9a-f]{40}' "$flow")"; dotnet="$(grep -m1 -oE 'actions/setup-dotnet@[0-9a-f]{40}' "$flow")"
[ -n "$checkout" ] && [ -n "$dotnet" ] || die "$flow pins no checkout or setup-dotnet"

tmp="$(mktemp -d)"; id=""; pushed=0; done=0
finish() {
  [ "$pushed" = 0 ] || git push -q origin --delete "$branch" >/dev/null 2>&1 || echo "walk: delete the branch $branch on GitHub by hand" >&2
  [ -z "$id" ] || [ "$done" = 1 ] || gh run cancel "$id" -R "$repo" >/dev/null 2>&1
  git -C "$root" worktree remove --force "$tmp/tree" >/dev/null 2>&1; rm -rf "$tmp"
}
trap finish EXIT; trap 'exit 130' INT TERM

# only a part of the walk (a few minutes instead of three quarters of an hour): the same two switches as walkthrough.sh; plain words only, because they go into the workflow
limits=""
# the base walks its start app as tools/check.sh and the night do: with its desk, its places as pages
[ "$tool" != tools/walkthrough.sh ] || limits="WALK_NODESK=1 WALK_APP_ARGS=--desk-demo "
for name in WALK_ONLY WALK_BEHAVE; do
  value="${!name:-}"
  [ -z "$value" ] || { [[ "$value" =~ ^[A-Za-z0-9\ ,._/-]+$ ]] || die "$name may hold letters, digits, space and , . _ / - only"; limits="$limits$name='$value' "; }
done

git worktree add -q --detach "$tmp/tree" HEAD || die "no worktree"
cat >"$tmp/tree/$flow" <<YML
name: walk
on: workflow_dispatch
permissions:
  contents: read
jobs:
  walk:
    runs-on: ubuntu-latest
    timeout-minutes: 75
    steps:
      - uses: $checkout
      - uses: $dotnet
        with:
          global-json-file: global.json
      - run: $limits WALK_CHROME="\$(command -v google-chrome || command -v chromium)" $tool
      - if: always()
        run: mkdir -p out && cp -r ~/.local/share/base-walkthrough/*/*/. out/
      - if: always()
        uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9 # v7.0.2
        with:
          name: walk
          path: out
          retention-days: 1
YML
git -C "$tmp/tree" commit -qam "Throwaway: the walkthrough on GitHub (never merged)" || die "commit failed"
sha="$(git -C "$tmp/tree" rev-parse HEAD)"
git -C "$tmp/tree" push -q origin "HEAD:refs/heads/$branch" >"$tmp/push.log" 2>&1 || { tail -n 5 "$tmp/push.log" >&2; die "git push failed"; }
pushed=1
gh workflow run "${flow##*/}" -R "$repo" --ref "$branch" >"$tmp/start.log" 2>&1 || { cat "$tmp/start.log" >&2; die "the workflow did not start"; }
for _ in $(seq 1 18); do
  id="$(gh run list -R "$repo" --branch "$branch" --json databaseId,headSha --jq "[.[] | select(.headSha == \"$sha\")][0].databaseId // empty" 2>/dev/null)"
  [ -z "$id" ] || break
  sleep 10
done
[ -n "$id" ] || die "no run for $branch within 3 minutes"
url="$(gh run view "$id" -R "$repo" --json url --jq .url 2>/dev/null)"; echo "walk: ${url:=run $id}"

# asked again and again, not 'gh run watch': one lost connection must not end the wait; once a minute, because all work of the account shares one limit of calls
until [ "$(gh run view "$id" -R "$repo" --json status --jq .status 2>/dev/null)" = completed ]; do sleep 60; done
done=1
mkdir -p "$out"
for _ in $(seq 1 30); do gh run download "$id" -R "$repo" -n walk -D "$out" >"$tmp/get.log" 2>&1 && break; sleep 60; done
gh api "repos/$repo/actions/runs/$id/artifacts" --jq '.artifacts[].id' 2>/dev/null | while read -r a; do gh api -X DELETE "repos/$repo/actions/artifacts/$a" >/dev/null 2>&1; done
if [ -z "$(find "$out" -name '*.png' -print -quit)" ]; then
  gh run view "$id" -R "$repo" --log-failed 2>/dev/null | tail -n 30 | cut -f3- >&2
  echo "walk: no pictures (GitHub run $url)"; exit 1
fi
echo "walk: pictures in $out (GitHub run $url)"
