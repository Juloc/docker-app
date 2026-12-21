#!/usr/bin/env bash
# Flow tests (docs/FLOWS.md): drives a running app through the steps of flow files at 375 and 1440 px. A flow writes data, so the app is a
# throwaway instance, never an installation with real data. The runner is the flow mode of walkthrough.cs.
#
#   base/tools/flows.sh <app-url> <flow-file>...        (in the base repository: tools/flows.sh)
#   base/tools/walkthrough.sh --flows <flow-file>...    starts a throwaway instance, runs the flows against it and removes it again
#
# FLOW_SETUP_CODE: the app has no account yet; the runner makes the test account with this code (localhost only) and is signed in for the flows.
# FLOW_<NAME>: the value of ${NAME} in a flow (passwords of throwaway accounts stay out of the files).
# FLOW_OUT: where screenshots and failures.txt go (default ~/.local/share/base-flows/<time>; the last five default folders are kept). WALK_CHROME: the browser.
# Exit code 0: every flow passed. 1: a step failed. 2: a flow file or the call is wrong, or the runner could not run. 3: no Chromium.
set -uo pipefail
if [ -z "${DEVQ_HELD:-}" ] && command -v devq >/dev/null 2>&1; then exec devq env DEVQ_HELD=1 nice -n 10 bash "$0" "$@"; fi
here="$(cd "$(dirname "$0")" && pwd)"
. "$here/browser.sh"
if disk_full; then exit 2; fi

[ $# -ge 2 ] || { echo "usage: flows.sh <app-url> <flow-file>..." >&2; exit 2; }
url="$1"; shift
case "$url" in http://*|https://*) ;; *) echo "flows: '$url' is not an http address" >&2; exit 2 ;; esac
for f in "$@"; do [ -f "$f" ] || { echo "flows: no flow file '$f'" >&2; exit 2; }; done

chrome="$(find_chrome)"
[ -n "$chrome" ] || { echo "flows: no Chromium on this machine (WALK_CHROME names one)" >&2; exit 3; }

home="${XDG_DATA_HOME:-$HOME/.local/share}/base-flows"
out="${FLOW_OUT:-$home/$(date +%Y%m%d-%H%M%S)-$$}"
mkdir -p "$out" || exit 2
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
status=0
WALK_CHROME="$chrome" nice -n 10 dotnet run "$here/walkthrough.cs" -- --flows "$url" "$(native "$out")" "$@" || status=$?
[ -n "${FLOW_OUT:-}" ] || ls -1dt "$home"/*/ 2>/dev/null | tail -n +6 | xargs -r rm -rf
# dotnet run itself answers 1 when the runner does not build; a failed step also left its line in failures.txt
if [ "$status" -eq 1 ] && [ ! -s "$out/failures.txt" ]; then status=2; fi
exit "$status"
