# Sourced by walkthrough.sh and flows.sh: what both need before they start a browser. Sets nothing by itself.

# a full disk stopped the whole machine once (LESSONS): nothing heavy starts above 85 % on /
disk_full() { local used; used=$(df -P "$(dirname "$0")" | awk 'NR==2 { v = $(NF-1); sub("%", "", v); print v }'); case "$used" in ""|*[!0-9]*) return 1 ;; esac; [ "$used" -gt 85 ] && { echo "the disk is ${used} % full: free some room first (no build, browser or test above 85 %)" >&2; return 0; }; return 1; }

# the Chromium of this machine: WALK_CHROME, else the usual names, else Playwright's, else on Windows (Git Bash) Chrome or Edge; empty when there is none
find_chrome() {
  local chrome="${WALK_CHROME:-}" c
  if [ -z "$chrome" ]; then
    for c in chromium chromium-browser google-chrome google-chrome-stable chrome; do
      if command -v "$c" >/dev/null 2>&1; then chrome="$(command -v "$c")"; break; fi
    done
  fi
  [ -n "$chrome" ] || chrome="$(ls -1d "$HOME"/.cache/ms-playwright/chromium-*/chrome-linux*/chrome 2>/dev/null | tail -n1)"
  if [ -z "$chrome" ]; then
    for c in "/c/Program Files/Google/Chrome/Application/chrome.exe" "/c/Program Files (x86)/Microsoft/Edge/Application/msedge.exe" "/c/Program Files/Microsoft/Edge/Application/msedge.exe"; do
      if [ -x "$c" ]; then chrome="$c"; break; fi
    done
  fi
  # .NET on Windows starts a program by its Windows path
  [ -n "$chrome" ] && command -v cygpath >/dev/null 2>&1 && chrome="$(cygpath -w "$chrome")"
  printf '%s' "$chrome"
}
