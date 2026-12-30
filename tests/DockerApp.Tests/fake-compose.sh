#!/usr/bin/env bash
# A stand-in for `docker` in the tests (DOCKER_CLI): it records its arguments and answers from files in its own folder, so every test has a folder of its own.
#   calls.log            one line per call, the arguments separated by the unit separator (0x1f)
#   seen/<n>.compose|env what the -f and --env-file files held at the n-th call
#   env.last             the environment of the last call
#   config.json          what `config` prints (config-<project>.json wins for that project)
#   config-marked-<m>.json   what `config` prints for a file that has the line `# config: <m>` (it wins over all)
#   every-marked-<m>.json    what `config` prints for such a file when it is asked with `--profile *` (the services behind a profile too)
#   a file whose first line is `# render`, or that the app rebuilt, is rendered for real by fake-render.py
#   config-after-up-<k>.json   what `config` prints once k `up` calls have been made (it wins over the two above)
#   ps.json              what `ps` prints
#   fail-<cmd>           exists: that command prints "boom" to standard error and exits 1
#   fail-once-<cmd>      exists: the next call of that command fails like fail-<cmd> and the file is taken away (a later call goes well)
#   lease-once-<cmd>     exists: the next call of that command fails with containerd's "lease does not exist" and the file is taken away
#   exec (docker exec ...): see the block below; calls.log has its arguments
#   run (docker run ...): the helper container of a streamed volume archive; it prints run-out (or TAR-<k>) and exits with the code in run-exit-<k> or run-exit (default 0); calls.log has its arguments
#   fail-late-exec-<k>   the k-th exec prints its output as usual and THEN fails (exit 1)
#   sleep-<cmd>          holds the seconds that command waits before it answers
#   creates-<cmd>-<k>    for the k-th call of that command, when it went well: lines "project service image", containers the stand-in engine gets made (as `up` makes them)
#   effects-<cmd>-<k>    for the k-th call of that command (1, 2, ...): lines "container image", told to the stand-in engine (engine.sock names its socket) when the call went well
dir="$(cd "$(dirname "$0")" && pwd)"
n=$(( $(cat "$dir/count" 2>/dev/null || echo 0) + 1 )); echo "$n" > "$dir/count"
args=("$@")
printf '%s\x1f' "$@" >> "$dir/calls.log"; printf '\n' >> "$dir/calls.log"
env > "$dir/env.last"
if [ "${args[0]}" = "exec" ]; then
  # docker exec: a dump prints exec-out (or DUMP-<k>), a restore (-i) keeps its input in exec-in-<k>; fail-exec, fail-once-exec and fail-exec-<k> make a call fail
  k=$(( $(cat "$dir/k-exec" 2>/dev/null || echo 0) + 1 )); echo "$k" > "$dir/k-exec"
  if [ -f "$dir/fail-once-exec" ]; then rm -f "$dir/fail-once-exec"; echo "boom" >&2; exit 1; fi
  if [ -f "$dir/fail-exec" ] || [ -f "$dir/fail-exec-$k" ]; then echo "boom" >&2; exit 1; fi
  if [ -f "$dir/fail-late-exec-$k" ]; then if [ -f "$dir/exec-out" ]; then cat "$dir/exec-out"; else printf 'DUMP-%s' "$k"; fi; echo "boom" >&2; exit 1; fi
  if [ "${args[1]}" = "-i" ]; then cat > "$dir/exec-in-$k"; elif [ -f "$dir/exec-out" ]; then cat "$dir/exec-out"; else printf 'DUMP-%s' "$k"; fi
  exit 0
fi
if [ "${args[0]}" = "run" ]; then
  k=$(( $(cat "$dir/k-run" 2>/dev/null || echo 0) + 1 )); echo "$k" > "$dir/k-run"
  if [ -f "$dir/run-out" ]; then cat "$dir/run-out"; else printf 'TAR-%s' "$k"; fi
  if [ -f "$dir/run-exit-$k" ]; then exit "$(cat "$dir/run-exit-$k")"; fi
  if [ -f "$dir/run-exit" ]; then exit "$(cat "$dir/run-exit")"; fi
  exit 0
fi
[ "${args[0]}" = "compose" ] || { echo "not compose" >&2; exit 2; }
i=1; project=""; file=""; envfile=""; every=""
while [ "$i" -lt "$#" ]; do
  case "${args[$i]}" in
    -p) project="${args[$((i+1))]}"; i=$((i+2));;
    -f) [ -z "$file" ] && file="${args[$((i+1))]}"; i=$((i+2));;
    --project-directory) i=$((i+2));;
    --profile) every=1; i=$((i+2));;
    --env-file) envfile="${args[$((i+1))]}"; i=$((i+2));;
    *) break;;
  esac
done
cmd="${args[$i]}"
mkdir -p "$dir/seen"
[ -n "$file" ] && cp "$file" "$dir/seen/$n.compose" 2>/dev/null
[ -n "$envfile" ] && cp "$envfile" "$dir/seen/$n.env" 2>/dev/null
[ -f "$dir/sleep-$cmd" ] && sleep "$(cat "$dir/sleep-$cmd")"
if [ -f "$dir/lease-once-$cmd" ]; then rm -f "$dir/lease-once-$cmd"; echo "failed to prepare extraction snapshot: lease does not exist: not found" >&2; exit 1; fi
if [ -f "$dir/fail-once-$cmd" ]; then rm -f "$dir/fail-once-$cmd"; echo "boom" >&2; exit 1; fi
if [ -f "$dir/fail-$cmd" ]; then echo "boom" >&2; exit 1; fi
k=$(( $(cat "$dir/k-$cmd" 2>/dev/null || echo 0) + 1 )); echo "$k" > "$dir/k-$cmd"
case "$cmd" in
  config) m=$(sed -n 's/^# config: \([a-z0-9-]*\)$/\1/p' "$file" 2>/dev/null | head -n1); if [ -n "$every" ] && [ -n "$m" ] && [ -f "$dir/every-marked-$m.json" ]; then cat "$dir/every-marked-$m.json"; exit 0; fi; u=$(cat "$dir/k-up" 2>/dev/null || echo 0); m=$(sed -n 's/^# config: \([a-z0-9-]*\)$/\1/p' "$file" 2>/dev/null | head -n1); if [ -n "$m" ] && [ -f "$dir/config-marked-$m.json" ]; then cat "$dir/config-marked-$m.json"; elif head -n1 "$file" 2>/dev/null | grep -qE '^# (render|Rebuilt by the docker app)'; then python3 "$(dirname "$(readlink -f "$0")")/fake-render.py" "$file" "$envfile" "$project"; elif [ -f "$dir/config-after-up-$u.json" ]; then cat "$dir/config-after-up-$u.json"; elif [ -f "$dir/config-$project.json" ]; then cat "$dir/config-$project.json"; else cat "$dir/config.json"; fi;;
  ps) cat "$dir/ps.json" 2>/dev/null;;
  pull) echo "Pulling $project";;
  up) echo "Container $project started";;
  down) echo "Removed $project";;
esac
if [ -f "$dir/effects-$cmd-$k" ] && [ -f "$dir/engine.sock" ]; then
  while read -r container image; do
    [ -n "$container" ] && curl -s --unix-socket "$(cat "$dir/engine.sock")" -X POST "http://docker/_fake/image?name=$container&image=$image" >/dev/null
  done < "$dir/effects-$cmd-$k"
fi
if [ -f "$dir/creates-$cmd-$k" ] && [ -f "$dir/engine.sock" ]; then
  while read -r cproject cservice cimage; do
    [ -n "$cproject" ] && curl -s --unix-socket "$(cat "$dir/engine.sock")" -X POST "http://docker/_fake/project?project=$cproject&service=$cservice&image=$cimage" >/dev/null
  done < "$dir/creates-$cmd-$k"
fi
exit 0
