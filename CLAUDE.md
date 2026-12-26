# Docker: working rules

Built on the shared base of the app family. base version: **2.0.1-dev.134** (the copy in `base/`).

**Before any work in this repository read `docs/WORKING-RULES.md` (the full rules and the map) and `docs/STATE.md`. Look rules up by number in `base/RULES-INDEX.md` when it exists, else `grep -n 'RULE-ID' base/RULES.md`; never read RULES.md, GUIDE.md or DECISIONS.md whole.**

- Nothing private in the repository (SEC-06); never type a real password, test accounts are throwaway values on localhost.
- `base/` is a copy and is never edited here (CODE-07); changes go through the base repository and `scripts/sync-base.sh`.
- No new packages, no build step in the browser, no variables in the Compose file (CODE-02, CODE-06, OPS-02).
- Verify by running (TEST-02) and say what was not checked.
- Before every push run `base/tools/check.sh` (TEST-03); push when its last line is `check: green`.
- Work goes to `dev` without asking; a release (`dev` into `main`, tag, GitHub Release) needs the owner's yes.
