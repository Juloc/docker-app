#!/usr/bin/env bash
# Writes the base's generated files on GitHub instead of on this machine: pushes a throwaway branch gen/<commit>, runs the writing tests there, fetches the patch, applies it
# to the working tree and deletes the branch and the artifact again. The machine only waits, so it needs no devq slot.
#
#   tools/gen-gh.sh            in the base repository only (an app gets these files with its copy of the base)
#
# Writes kit.css, demo.html, PARTS-INDEX.md, TOKENS.md, parts.json, catalogue-ids.txt, RULES-INDEX.md and GUIDE-CONTENTS.md from the last commit; uncommitted work is not in them, so commit
# first and take the files into that commit (git commit --amend, while it is not pushed) or into one of their own. css-overrides.txt is not written: its numbers go down by hand.
# The patch is applied only when it touches nothing but these files and fits the working tree. Look at the diff before you commit, above all at catalogue-ids.txt.
# For a public repository only. The last line is "gen: ..." with the result. Exit code: 0 the files are up to date now (written or already right), 1 the tests are still red after
# writing (the files are applied all the same, the failures stand above), 2 could not run or nothing usable came back.
set -uo pipefail

die() { echo "gen: could not run ($*)" >&2; exit 2; }

files="src/Base.Ui/Kit/kit.css src/Base.Ui/Kit/demo.html docs/PARTS-INDEX.md docs/TOKENS.md docs/parts.json src/Base.Web/Catalogue/catalogue-ids.txt docs/RULES-INDEX.md docs/GUIDE-CONTENTS.md"
classes="Base.Tests.KitCssTests Base.Tests.CataloguePreviewTests Base.Tests.PartsIndexTests Base.Tests.PartsJsonTests Base.Tests.KitDemoTests"

command -v gh >/dev/null 2>&1 || die "gh is not installed"
gh auth status >/dev/null 2>&1 || die "gh is not signed in (gh auth login), or GitHub answers nobody for now (the shared limit of calls)"
root="$(git rev-parse --show-toplevel 2>/dev/null)" || die "not inside a git repository"
cd "$root" || exit 2
flow=.github/workflows/tests.yml
[ -f "$flow" ] && [ -f scripts/rules-index.sh ] && [ -d tests/Base.Tests ] || die "not the base repository"
read -r repo visibility < <(gh repo view --json nameWithOwner,visibility --jq '"\(.nameWithOwner) \(.visibility)"' 2>/dev/null)
[ "${visibility:-}" = PUBLIC ] || die "the repository is not public: run the tests with their write switches through devq"
# shellcheck disable=SC2086 # the paths are words on purpose
[ -z "$(git status --porcelain -- $files)" ] || die "a generated file has uncommitted changes: take them back first (git restore), they are written anew"
[ -z "$(git status --porcelain)" ] || echo "gen: uncommitted changes are not in the files" >&2

short="$(git rev-parse --short=8 HEAD)"; branch="gen/$short"
busy="$(git ls-remote origin "refs/heads/$branch" 2>/dev/null)" || die "origin does not answer"
[ -z "$busy" ] || die "$branch is under way (or was cut off: delete that branch by hand)"

# the pinned actions of the repository's own workflow (OPS-06); the upload is pinned here
checkout="$(grep -m1 -oE 'actions/checkout@[0-9a-f]{40}' "$flow")"; dotnet="$(grep -m1 -oE 'actions/setup-dotnet@[0-9a-f]{40}' "$flow")"
[ -n "$checkout" ] && [ -n "$dotnet" ] || die "$flow pins no checkout or setup-dotnet"

tmp="$(mktemp -d)"; id=""; pushed=0; done=0
finish() {
  [ "$pushed" = 0 ] || git push -q origin --delete "$branch" >/dev/null 2>&1 || echo "gen: delete the branch $branch on GitHub by hand" >&2
  [ -z "$id" ] || [ "$done" = 1 ] || gh run cancel "$id" -R "$repo" >/dev/null 2>&1
  git -C "$root" worktree remove --force "$tmp/tree" >/dev/null 2>&1; rm -rf "$tmp"
}
trap finish EXIT; trap 'exit 130' INT TERM

git worktree add -q --detach "$tmp/tree" HEAD || die "no worktree"
# written twice, because one file can stand in another (the catalogue embeds the kit); the third run writes nothing and says whether all is right
cat >"$tmp/tree/$flow" <<YML
name: gen
on: workflow_dispatch
permissions:
  contents: read
jobs:
  gen:
    runs-on: ubuntu-latest
    timeout-minutes: 30
    steps:
      - uses: $checkout
      - uses: $dotnet
        with:
          global-json-file: global.json
      - run: |
          mkdir -p out; scripts/rules-index.sh > out/rules.log 2>&1
          export KIT_CSS_WRITE=1 CATALOGUE_IDS_WRITE=1 PARTS_INDEX_WRITE=1 KIT_DEMO_WRITE=1
          for n in 1 2; do scripts/test.sh --filter-class $classes > out/write-\$n.log 2>&1 || true; done
          unset KIT_CSS_WRITE CATALOGUE_IDS_WRITE PARTS_INDEX_WRITE KIT_DEMO_WRITE
          scripts/test.sh --filter-class $classes > out/check.log 2>&1; echo \$? > out/result
          git diff --binary -- . ':!$flow' > out/gen.patch
        shell: bash --noprofile --norc {0}
      - if: always()
        uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9 # v7.0.2
        with:
          name: gen
          path: out
          retention-days: 1
YML
git -C "$tmp/tree" commit -qam "Throwaway: the generated files on GitHub (never merged)" || die "commit failed"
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
url="$(gh run view "$id" -R "$repo" --json url --jq .url 2>/dev/null)"; echo "gen: ${url:=run $id}"

# asked again and again, not 'gh run watch': one lost connection must not end the wait; once a minute, because all work of the account shares one limit of calls
until [ "$(gh run view "$id" -R "$repo" --json status --jq .status 2>/dev/null)" = completed ]; do sleep 60; done
done=1
for _ in $(seq 1 10); do gh run download "$id" -R "$repo" -n gen -D "$tmp/out" >"$tmp/get.log" 2>&1 && break; sleep 30; done
gh api "repos/$repo/actions/runs/$id/artifacts" --jq '.artifacts[].id' 2>/dev/null | while read -r a; do gh api -X DELETE "repos/$repo/actions/artifacts/$a" >/dev/null 2>&1; done
patch="$tmp/out/gen.patch"; result="$(cat "$tmp/out/result" 2>/dev/null)"
[ -f "$patch" ] && [ -n "$result" ] || die "no patch came back (GitHub run $url)"

problems() { grep -hE "error [A-Z]+[0-9]+|^ *failed |total:|failed:" "$tmp/out/check.log" | sort -u | head -n 30 >&2; }
if grep -qE "error [A-Z]+[0-9]+:" "$tmp/out/check.log"; then problems; die "it does not build (GitHub run $url)"; fi

if [ -s "$patch" ]; then
  # only the generated files, whatever the branch did: a patch from outside never changes code here
  touched="$(git apply --numstat -z "$patch" 2>/dev/null | tr '\0' '\n' | cut -f3)"
  [ -n "$touched" ] || die "the patch cannot be read (GitHub run $url)"
  while read -r f; do
    case " $files " in *" $f "*) ;; *) die "the patch touches $f, which is no generated file: nothing applied (GitHub run $url)" ;; esac
  done <<<"$touched"
  ! grep -qE '^(rename|copy|new file mode|deleted file mode|old mode|new mode)' "$patch" || die "the patch does more than change text: nothing applied (GitHub run $url)"
  git apply --check "$patch" 2>"$tmp/apply.log" || { cat "$tmp/apply.log" >&2; die "the patch does not fit the working tree any more: nothing applied"; }
  git apply "$patch" || die "git apply failed"
  # shellcheck disable=SC2086 # the paths are words on purpose
  git --no-pager diff --stat -- $files
fi
if [ "$result" != 0 ]; then problems; echo "gen: written, but the tests are still red (GitHub run $url)"; exit 1; fi
if [ -s "$patch" ]; then echo "gen: written, look at the diff (GitHub run $url)"; else echo "gen: all generated files were right already (GitHub run $url)"; fi
