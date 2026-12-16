#!/usr/bin/env bash
# The UI guard of an app (KIT-07, docs/PLAN-UI-LAYER.md section 3): an app does not style. Two kinds of hit, each one line "kind<TAB>file<TAB>what":
#   css    every *.css under the app's src/ (not bin, obj, base): a rule is allowed only when its selector is :root or :root[data-scheme=...]
#          or :root:not([data-scheme]) (also inside @media (prefers-color-scheme: ...)) and every declaration is a custom property (--name: value). Anything else is a hit.
#   class  every .Class("literal") or .Class("literal"u8) (El and the Html writer) in src/**/*.cs: a word that is not a layout helper is a hit, a call with an argument that is not a plain
#          literal is a hit "(expression)".
# scripts/ui-allow.txt holds today's hits, sorted, one per line (a hit that occurs n times is listed n times). The guard fails on a hit that is
# not on the list (use the part from base, or build it in base on its own branch: CODE-07) and on a list line that is no longer found
# (remove the line: the list only shrinks).
#
#   base/tools/ui-guard.sh [--write] [--root <app folder>]
#
# --write writes the list from today's hits (scripts/sync-base.sh does it once when an app has no list yet). --root names the app folder (default: two
# folders above this script, the app root when the script lives in base/tools). Exit 0 green, 1 hits, 2 usage.
set -uo pipefail
write=0; root=""
while [ $# -gt 0 ]; do
  case "$1" in --write) write=1 ;; --root) [ $# -ge 2 ] || { echo "--root needs a folder" >&2; exit 2; }; root="$2"; shift ;;
    *) echo "usage: ui-guard.sh [--write] [--root <app folder>]" >&2; exit 2 ;; esac
  shift
done
[ -n "$root" ] || root="$(cd "$(dirname "$0")/../.." && pwd)"
root="$(cd "$root" 2>/dev/null && pwd)" || { echo "no such folder" >&2; exit 2; }
[ -d "$root/src" ] || { echo "$root has no src/" >&2; exit 2; }
allow="$root/scripts/ui-allow.txt"
export LC_ALL=C

# the layout helpers an app may name: the "layout helpers" section of src/Base.Ui/Styles/legacy.css (stack, s, l, cluster, line, ...)
layout="stack s l cluster line between end center grow page narrow columns section-title"

src_files() { find "$root/src" \( -name bin -o -name obj -o -name base -o -name node_modules \) -prune -o -type f -name "$1" -print | sort; }

read -r -d '' css_awk <<'AWK'
function trim(s) { gsub(/^[ \t\r\n]+|[ \t\r\n]+$/, "", s); gsub(/[ \t\r\n]+/, " ", s); return s }
function hit(what) { print "css\t" file "\t" what }
function okselector(sel,   n, parts, i) {
  n = split(sel, parts, ",")
  for (i = 1; i <= n; i++) if (trim(parts[i]) !~ /^:root((\[data-scheme=("[^"]*"|'[^']*'|[A-Za-z0-9_-]+)\])|(:not\(\[data-scheme(=("[^"]*"|'[^']*'|[A-Za-z0-9_-]+))?\]\)))?$/) return 0
  return 1
}
function okbody(b,   i, c, q, p, cur, ok) {
  # declarations end at a ; outside quotes and parentheses (a data: url holds ;)
  q = ""; p = 0; cur = ""
  for (i = 1; i <= length(b) + 1; i++) {
    c = (i <= length(b)) ? substr(b, i, 1) : ";"
    if (q != "") { if (c == q) q = ""; cur = cur c; continue }
    if (c == "\"" || c == "'") { q = c; cur = cur c; continue }
    if (c == "(") p++
    if (c == ")") p--
    if (c == ";" && p <= 0) { cur = trim(cur); if (cur != "" && cur !~ /^--[A-Za-z0-9_-]+ ?:/) return 0; cur = ""; continue }
    cur = cur c
  }
  return 1
}
{ all = all " " $0 }
END {
  # comments out
  while ((s = index(all, "/*")) > 0) { e = index(substr(all, s + 2), "*/"); if (e == 0) { all = substr(all, 1, s - 1); break }; all = substr(all, 1, s - 1) " " substr(all, s + e + 3) }
  depth = 0; pre = ""
  for (i = 1; i <= length(all); i++) {
    c = substr(all, i, 1)
    if (c == "{") {
      p = trim(pre); pre = ""
      if (depth > 0 && kind[depth] == "rule") { bad[depth] = 1; hit(p); kind[++depth] = "dead"; continue }
      depth++
      if (substr(p, 1, 1) == "@") { kind[depth] = "at"; if (p !~ /^@media \(prefers-color-scheme: ?[a-z]+\)$/) hit(p) }
      else { kind[depth] = "rule"; sel[depth] = p; body[depth] = ""; bad[depth] = 0 }
    } else if (c == "}") {
      if (depth == 0) continue
      if (kind[depth] == "rule" && (bad[depth] || !okselector(sel[depth]) || !okbody(body[depth]))) hit(sel[depth])
      depth--; pre = ""
    } else if (c == ";" && (depth == 0 || kind[depth] == "at")) { p = trim(pre); pre = ""; if (p != "") hit(p) }
    else if (depth > 0 && kind[depth] == "rule") body[depth] = body[depth] c
    else if (depth == 0 || kind[depth] == "at") pre = pre c
  }
}
AWK

read -r -d '' cs_awk <<'AWK'
function hit(what) { print "class\t" file "\t" what }
{ all = all " " $0 }
END {
  rest = all
  while ((s = index(rest, ".Class(")) > 0) {
    rest = substr(rest, s + 7)
    a = rest; sub(/^[ \t]+/, "", a)
    if (substr(a, 1, 1) == "\"" && match(substr(a, 2), /^([^"\\]|\\.)*"/)) {
      lit = substr(a, 2, RLENGTH - 1); after = substr(a, RLENGTH + 2); sub(/^u8/, "", after); sub(/^[ \t]+/, "", after)
      if (substr(after, 1, 1) == ")" || substr(after, 1, 1) == ",") {
        n = split(lit, w, " ")
        if (n == 0) hit("")
        for (j = 1; j <= n; j++) if (index(" " layout " ", " " w[j] " ") == 0) hit(w[j])
        continue
      }
    }
    hit("(expression)")
  }
}
AWK

hits() {
  local f rel
  while IFS= read -r f; do rel="${f#"$root"/}"; awk -v file="$rel" "$css_awk" "$f"; done < <(src_files '*.css')
  while IFS= read -r f; do rel="${f#"$root"/}"; awk -v file="$rel" -v layout="$layout" "$cs_awk" "$f"; done < <(src_files '*.cs')
}

now="$(hits | sort)"
if [ "$write" -eq 1 ]; then
  mkdir -p "$root/scripts"; printf '%s' "$now${now:+$'\n'}" >"$allow"
  echo "ui guard: wrote $(printf '%s' "$now" | grep -c . || true) hit(s) to ${allow#"$root"/}"; exit 0
fi
listed=""; [ ! -f "$allow" ] || listed="$(tr -d '\r' <"$allow" | grep . | sort)"
new="$(comm -23 <(printf '%s\n' "$now" | grep .) <(printf '%s\n' "$listed" | grep .))"
gone="$(comm -13 <(printf '%s\n' "$now" | grep .) <(printf '%s\n' "$listed" | grep .))"
code=0
if [ -n "$new" ]; then
  echo "new styling an app may not ship (KIT-07): use the part from base, or build the part in base on its own branch (CODE-07):"
  printf '%s\n' "$new" | sed 's/^/  /'; code=1
fi
if [ -n "$gone" ]; then
  echo "lines of scripts/ui-allow.txt that are no longer found: remove them (the list only shrinks), or run base/tools/ui-guard.sh --write:"
  printf '%s\n' "$gone" | sed 's/^/  /'; code=1
fi
[ "$code" -ne 0 ] || echo "ui guard: $(printf '%s\n' "$now" | grep -c .) hit(s), all on scripts/ui-allow.txt"
exit "$code"
