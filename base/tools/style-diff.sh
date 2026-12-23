#!/usr/bin/env bash
# The style-diff check of the UI layer plan (docs/PLAN-UI-LAYER.md, step 1): proves that a CSS move changes nothing visible. It writes the computed style of every element of the catalogue, the door and the real
# desktop (/base/catalog/desk with its windows, dock, start menu and, on a phone, launcher) at 375 and 1440 px, light and dark, for a clean checkout of <git ref> and for the working tree, and compares the two.
#
#   tools/style-diff.sh [<git ref>]      default origin/dev; the working tree is compared with that ref
#
# Prints "style-diff: 0 differences", or the number of differing elements and the first 40 lines (case, element path, property, before, after) and exits 1. Exit 2: a run itself failed. Exit 3: it cannot run here.
# The two runs are the walkthrough's style mode (walkthrough.sh --styles; the header of walkthrough.cs says what is written and what is made equal on purpose: motion reduced, fonts loaded, the browser's clock fixed).
# The ref is checked out as a throwaway worktree in the scratch folder, with the walkthrough tool of THIS checkout copied into it (an older ref has no style mode), and is removed again. It takes about as long as two
# walkthroughs (each builds the app and starts a throwaway PostgreSQL); STYLE_KEEP=<folder> keeps the two dumps there. Like the walkthrough it runs in one slot of devq (C-08).
set -uo pipefail
if [ -z "${DEVQ_HELD:-}" ] && command -v devq >/dev/null 2>&1; then exec devq env DEVQ_HELD=1 nice -n 10 bash "$0" "$@"; fi
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/.." && pwd)"
ref="${1:-origin/dev}"
cd "$root" || exit 3
git rev-parse --verify --quiet "$ref^{commit}" >/dev/null || { echo "style-diff: '$ref' is not a commit of this repository" >&2; exit 3; }

scratch="$(mktemp -d "${TMPDIR:-/tmp}/style-diff.XXXXXX")"
tree="$scratch/ref"
cleanup() { pkill -P $$ 2>/dev/null; git -C "$root" worktree remove --force "$tree" >/dev/null 2>&1; git -C "$root" worktree prune >/dev/null 2>&1; rm -rf "$scratch"; }
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM       # a stop is an exit: the cleanup runs, and with it the stop of the walkthrough and its browser
git worktree add --detach "$tree" "$ref" >/dev/null 2>&1 || { echo "style-diff: the worktree of '$ref' could not be made" >&2; exit 3; }
# the same tool measures both sides
cp "$here/walkthrough.sh" "$here/walkthrough.cs" "$here/probe-db.sh" "$tree/tools/" || exit 3

for side in before after; do
  if [ "$side" = before ]; then dir="$tree"; else dir="$root"; fi
  echo "style-diff: writing the style of $side ($([ "$side" = before ] && echo "$ref" || echo "the working tree"))" >&2
  # the same arguments for both: the second run needs no build of its own tool
  bash "$dir/tools/walkthrough.sh" --styles "$scratch/$side" >"$scratch/$side.log" 2>&1 || { tail -n 25 "$scratch/$side.log" >&2; echo "style-diff: the style run of the $side side failed" >&2; exit 2; }
  n="$(find "$scratch/$side" -name '*.txt' | wc -l)"
  [ "$n" -gt 0 ] || { echo "style-diff: the $side run wrote no file" >&2; exit 2; }
done

# the files of both sides: a case that exists on one side only is a difference
mapfile -t names < <( (cd "$scratch/before" && ls -1 *.txt; cd "$scratch/after" && ls -1 *.txt) | sort -u)
report="$scratch/report.txt"; : > "$report"
for f in "${names[@]}"; do
  c="${f%.txt}"
  if [ ! -f "$scratch/before/$f" ]; then printf '%s\t(the whole case)\t-\t-\tonly in the working tree\n' "$c" >> "$report"; continue; fi
  if [ ! -f "$scratch/after/$f" ]; then printf '%s\t(the whole case)\t-\tonly in %s\t-\n' "$c" "$ref" >> "$report"; continue; fi
  cmp -s "$scratch/before/$f" "$scratch/after/$f" && continue
  # the changed lines only, then one report line per element and property
  diff --unchanged-line-format= --old-line-format='-%L' --new-line-format='+%L' "$scratch/before/$f" "$scratch/after/$f" \
    | awk -F'\t' -v case_="$c" '
        { sign = substr($1, 1, 1); path = substr($1, 2); line[sign, path] = $0; if (!(path in seen)) { seen[path] = 1; order[++n] = path } }
        END {
          for (i = 1; i <= n; i++) {
            p = order[i]; delete a; delete b
            if (("-", p) in line) { split(line["-", p], x, "\t"); for (k = 2; k in x; k++) { eq = index(x[k], "="); a[substr(x[k], 1, eq - 1)] = substr(x[k], eq + 1) } }
            if (("+", p) in line) { split(line["+", p], y, "\t"); for (k = 2; k in y; k++) { eq = index(y[k], "="); b[substr(y[k], 1, eq - 1)] = substr(y[k], eq + 1) } }
            if (!(("-", p) in line)) { printf "%s\t%s\t(element)\t-\tonly after\n", case_, p; continue }
            if (!(("+", p) in line)) { printf "%s\t%s\t(element)\tonly before\t-\n", case_, p; continue }
            any = 0
            for (k in a) if (!(k in b) || a[k] != b[k]) { printf "%s\t%s\t%s\t%s\t%s\n", case_, p, k, a[k], (k in b) ? b[k] : "(the parent'"'"'s)"; any = 1 }
            for (k in b) if (!(k in a)) { printf "%s\t%s\t%s\t%s\t%s\n", case_, p, k, "(the parent'"'"'s)", b[k]; any = 1 }
            if (!any) printf "%s\t%s\t(line)\t-\t-\n", case_, p
          }
        }' >> "$report"
done

if [ -n "${STYLE_KEEP:-}" ]; then mkdir -p "$STYLE_KEEP" && cp -r "$scratch/before" "$scratch/after" "$STYLE_KEEP/"; fi
total="$(wc -l < "$report")"
if [ "$total" -eq 0 ]; then echo "style-diff: 0 differences"; exit 0; fi
elements="$(cut -f1,2 "$report" | sort -u | wc -l)"
echo "style-diff: $total differences in $elements elements (case, element, property, before, after; the first 40)"
head -n 40 "$report"
exit 1
