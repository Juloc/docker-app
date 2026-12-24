# shellcheck shell=bash
# The tests of check.sh in shards (decision 983), sourced by check.sh: every test class runs in exactly one shard, so that several GitHub runners run them side by
# side. The classes and the number of tests are listed by the test assembly itself (xunit.v3: -list, each row of a theory counted), sorted, and dealt out in turn. What a shard listed and ran is
# written to $CHECK_SHARD_OUT; tools/shard-proof.sh compares all shards at the end. Needs xunit.v3 on Microsoft.Testing.Platform.

# the test projects: those under tests/ that reference xunit (the fixture assemblies of the base are not tests)
shard_projects() { local p; for p in tests/*/*.csproj; do [ -f "$p" ] && grep -q 'Include="xunit' "$p" && echo "$p"; done; return 0; }

shard_build() {
  local p code=0
  for p in $(shard_projects); do nice -n 10 dotnet build "$p" -clp:ErrorsOnly || code=1; done
  return $code
}

# shard_list DLL classes|tests: the listing of a test assembly, one name a line. The runner ends it with a colour reset on a line of its own, on GitHub too:
# colour codes off and empty lines away, else it counts as a test (and as a class)
shard_list() {
  local -a rows=()
  [ "$2" != tests ] || rows=(-preEnumerateTheories)
  dotnet "$1" -list "$2" "${rows[@]}" -noLogo | sed -E 's/\x1b\[[0-9;?]*[A-Za-z]//g' | tr -d '\r' | grep .
}

# shard_plan i n: writes to $CHECK_SHARD_OUT the files shard (i/n), classes.all (project<TAB>class, sorted), listed (number of tests of all classes) and
# classes.ran (the lines of classes.all of this shard)
shard_plan() {
  local i="$1" n="$2" out="$CHECK_SHARD_OUT" p dll classes listed=0 count
  grep -qs 'Microsoft.Testing.Platform' global.json || { echo "shards need Microsoft.Testing.Platform (global.json)"; return 1; }
  mkdir -p "$out"; : >"$out/classes.all"
  [ -n "$(shard_projects)" ] || { echo "no test project (a csproj under tests/ that references xunit)"; return 1; }
  for p in $(shard_projects); do
    dll="$(dotnet msbuild "$p" -getProperty:TargetPath)" && [ -f "$dll" ] || { echo "no test assembly for $p"; return 1; }
    classes="$(shard_list "$dll" classes)" || { echo "cannot list the classes of $p"; return 1; }
    count="$(shard_list "$dll" tests | grep -c .)" || { echo "cannot list the tests of $p"; return 1; }
    listed=$((listed + count))
    printf '%s\n' "$classes" | sed "s|^|$p	|" >>"$out/classes.all"
  done
  LC_ALL=C sort -o "$out/classes.all" "$out/classes.all"
  echo "$i/$n" >"$out/shard"
  echo "$listed" >"$out/listed"
  awk -v i="$i" -v n="$n" '(NR - 1) % n == i - 1' "$out/classes.all" >"$out/classes.ran"
}

# the --filter-class arguments of this shard for one project (or for all projects with no argument), in the array shard_filter; 1 when it has no class there
shard_filter_for() {
  local classes
  mapfile -t classes < <(awk -F'\t' -v p="${1:-}" 'p == "" || $1 == p { print $2 }' "$CHECK_SHARD_OUT/classes.ran")
  [ ${#classes[@]} -gt 0 ] || return 1
  shard_filter=(--filter-class "${classes[@]}")
}

# shard_count LOG: sums the total and skipped lines of the test summaries in the log into $CHECK_SHARD_OUT/total and skipped
shard_count() {
  local plain
  plain="$(sed -E 's/\x1b\[[0-9;?]*[A-Za-z]//g' "$1" 2>/dev/null)"
  awk '$1 == "total:" { s += $2 } END { print s + 0 }' <<<"$plain" >"$CHECK_SHARD_OUT/total"
  awk '$1 == "skipped:" { s += $2 } END { print s + 0 }' <<<"$plain" >"$CHECK_SHARD_OUT/skipped"
}
