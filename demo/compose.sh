#!/usr/bin/env bash
# The Compose stand-in of the demonstration: the tests' stand-in (beside it as compose-answers), except that the new version of one invented app cannot start, so a failed update and its reason can be seen.
dir="$(cd "$(dirname "$0")" && pwd)"
file=""; prev=""
for a in "$@"; do [ "$prev" = -f ] && [ -z "$file" ] && file="$a"; prev="$a"; done
if [[ " $* " == *" up "* ]] && [ -f "$file" ] && grep -qF "$(cat "$dir/cannot-start")" "$file"; then
  sleep 4
  echo "Error response from daemon: all predefined address pools have been fully subnetted" >&2
  exit 1
fi
exec "$dir/compose-answers" "$@"
