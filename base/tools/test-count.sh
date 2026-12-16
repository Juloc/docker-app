#!/usr/bin/env bash
# The number of tests may not drop (KIT-07): counts the [Fact and [Theory attributes in tests/**/*.cs (not bin, obj, base) and compares them with the target.
# The target: on a branch other than dev or main the tree of origin/dev; on dev or main the first parent of HEAD. What is missing is fetched shallowly
# (the GitHub checkout has depth 1). When no comparison is possible the exit code is 3 (skipped, with the reason as the last line), never a failure.
#
#   tools/test-count.sh [--root <folder>]       (default: the repository above this script, or two folders above it in an app's base/tools)
set -uo pipefail
root=""
[ "${1:-}" != --root ] || { root="${2:-}"; shift 2; }
[ -n "$root" ] || { root="$(cd "$(dirname "$0")/.." && pwd)"; [ ! -f "$root/MANIFEST" ] || root="$(cd "$root/.." && pwd)"; }
cd "$root" || exit 2
skip() { echo "$1"; exit 3; }
git rev-parse --git-dir >/dev/null 2>&1 || skip "not a git repository: no target to compare with"
[ -d tests ] || skip "no tests folder"

count_now() { find tests \( -name bin -o -name obj -o -name base \) -prune -o -type f -name '*.cs' -print0 | xargs -0 -r cat | grep -cE '\[(Fact|Theory)\b' || true; }
# the count inside a tree of git: the same files, read from the commit
count_at() {
  git ls-tree -r --name-only "$1" -- tests 2>/dev/null | grep -E '\.cs$' | grep -vE '(^|/)(bin|obj|base)/' | while IFS= read -r f; do git show "$1:$f"; done | grep -cE '\[(Fact|Theory)\b' || true
}

branch="$(git rev-parse --abbrev-ref HEAD 2>/dev/null)"
case "$branch" in
  dev|main)
    git rev-parse -q --verify HEAD^ >/dev/null 2>&1 || git fetch -q --deepen=1 origin "$branch" >/dev/null 2>&1 || git fetch -q --depth=2 origin "$branch" >/dev/null 2>&1
    git rev-parse -q --verify HEAD^ >/dev/null 2>&1 || skip "no first parent of HEAD on $branch and none to fetch: nothing to compare with"
    target="HEAD^"; label="the first parent of $branch" ;;
  *)
    git rev-parse -q --verify refs/remotes/origin/dev >/dev/null 2>&1 || git fetch -q --depth=1 origin dev:refs/remotes/origin/dev >/dev/null 2>&1 || git fetch -q --depth=1 origin dev >/dev/null 2>&1
    if git rev-parse -q --verify refs/remotes/origin/dev >/dev/null 2>&1; then target="refs/remotes/origin/dev"
    elif git rev-parse -q --verify FETCH_HEAD >/dev/null 2>&1; then target="FETCH_HEAD"
    else skip "origin/dev is not available (no remote or no network): nothing to compare with"; fi
    label="origin/dev" ;;
esac
git cat-file -e "$target^{tree}" 2>/dev/null || skip "the tree of $label is not here: nothing to compare with"
before="$(count_at "$target")"; now="$(count_now)"
[ "$before" -gt 0 ] || skip "$label has no tests to compare with"
if [ "$now" -lt "$before" ]; then echo "fewer tests than $label: $now now, $before there (KIT-07: a test is replaced or kept, never dropped to make a check green; a branch behind dev merges origin/dev first)"; exit 1; fi
echo "tests: $now now, $before on $label"
