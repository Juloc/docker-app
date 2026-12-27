#!/usr/bin/env bash
# The proof that the shards of check.sh ran every test once (decision 983): the last job of the workflow runs it over the folders the shards wrote.
#
#   tools/shard-proof.sh <folder>      one sub folder per shard, with the files shard, classes.all, classes.ran, listed, total and skipped
#
# Green only when every shard of 1..n is there once, all listed the same classes and tests, every listed class ran in exactly one shard, and the tests run over
# all shards are at least as many as the tests listed.
set -uo pipefail
export LC_ALL=C

red() { echo "shard proof: red ($*)" >&2; exit 1; }

dir="${1:-}"
[ -d "$dir" ] || red "usage: shard-proof.sh <folder with the shard results>"
shards=(); for d in "$dir"/*/; do [ -f "$d/shard" ] && shards+=("${d%/}"); done
[ ${#shards[@]} -gt 0 ] || red "no shard results in $dir"
first="${shards[0]}"; n="$(cut -d/ -f2 "$first/shard")"
[ "${#shards[@]}" = "$n" ] || red "${#shards[@]} shard results, $n shards"
[ "$(cat "${shards[@]/%//shard}" | sort)" = "$(seq 1 "$n" | sed "s|\$|/$n|" | sort)" ] || red "not every shard of 1..$n is there once"
total=0; skipped=0
for d in "${shards[@]}"; do
  for f in classes.all classes.ran listed total skipped; do [ -f "$d/$f" ] || red "$d has no $f"; done
  cmp -s "$d/classes.all" "$first/classes.all" || red "the shards listed different classes"
  cmp -s "$d/listed" "$first/listed" || red "the shards listed different numbers of tests"
  total=$((total + $(cat "$d/total"))); skipped=$((skipped + $(cat "$d/skipped")))
done
ran="$(cat "${shards[@]/%//classes.ran}" | sort)"
twice="$(uniq -d <<<"$ran")"
[ -z "$twice" ] || red "classes in more than one shard: $(head -n 5 <<<"$twice" | tr '\n' ' ')"
[ "$ran" = "$(sort "$first/classes.all")" ] || red "not every listed class is in a shard"
listed="$(cat "$first/listed")"
# a theory whose data cannot be written down is listed once and runs once per row, so more may run than are listed; fewer never
[ "$total" -ge "$listed" ] || red "$total tests ran, $listed are listed"
echo "shard proof: green ($n shards, $(grep -c . "$first/classes.all") classes, $listed tests listed, $total run, $skipped skipped)"
