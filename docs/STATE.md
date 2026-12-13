# State: hand-over (13 Dec 2026, evening)

Version **0.2.1-dev.1** in `Directory.Build.props` (0.2.0 released and running on the server since 13 Dec). Base 2.0.1-dev.7. The long old state page: `docs/history/STATE-until-2026-12-13.md`.

## Branches

- `dev` (origin): 0.2.1-dev.1 plus the Caddy store file (decision 139). Full check green.
- `integration-2026-12-13` (origin): `dev` plus everything of 13 Dec evening. Quick check on GitHub green as a whole (run 49136384921); **full check (walkthrough, file rules) not run yet**. To go to `dev` after one full check (`devq nice -n 10 base/tools/check.sh`):
  - root image with one right (decision 140; Dockerfile `# root: decision 140`, setpriv keeps only DAC_OVERRIDE; base OPS-01 decision 576). Tested locally twice (roottest), security-reviewed.
  - review wave fixes, each branch quick-checked green on GitHub: `review-events`, `review-storage`, `review-updates`, `review-adopt`, `review-engine`, `review-guard` (decision 142, 145, 148), and `review-deploy` (decision 146, migration 013 `ran_at`; DEPLOY-12 and ENGINE-1's deploy half not built).
  - decision 149 (owner: pause and update of a core stack with one click, MUI-2). Not tested yet.
  - CI `build.yml` follows base's template (quick check on any branch push).
  - the reviews: `docs/reviews/2026-12-13-*.md` (`*-verified.md` = only confirmed findings count).
- `job-close-order` (origin, WIP): outcome published after the history row (decision 141), install history word fix, terminal "ended" only when closed. TerminalTests 10 of 10 green; `InstallTests.A_link_that_cannot_be_handed_over_...` timed out in 2 of 4 runs ("the install did not end"; DROP ROLE in `InstallDesk.FailAsync` waits on a lock): the new order publishes the outcome only after the take-back, so the test now waits for a DROP ROLE that hangs on a lock; under the old order the hang was there but unseen. Likely a connection of the new app (pool or test) still open while its role is dropped. Not merged; find the lock first (Opus). Branch head a5b13b1 also publishes the outcome in a finally.
- `stopgaps-base-2` (origin, GitHub quick check green, not merged): three stopgaps switched (unused StatusStrip/LoadPanel/LookList deleted; SettingsGroup `Save = false`; KitParts to base's ListRow, ValuesBox, ResultBox, HeroCard, Bars, FilterChips). Not looked at in a browser: FilterChips gains base's swipe hint, the Bars "now" label is base's text. The row menu stopgap (`StacksList.RowMenu`, `.stk-more`) stays: the builder found no top-layer row menu in the copy in `base/`; check against base decision 539.

## Next steps

1. Full check of `integration-2026-12-13`; green: fast-forward `dev`, push.
2. `job-close-order`: settle the DROP ROLE hang, merge; then EVENTS-3b (batch jobs start as a tool: `ActionRunner.cs:105`).
3. `stopgaps-base-2`: look at the changed pages (375 px and wide, light and dark), then merge.
4. Second round (not started; list in `docs/reviews/2026-12-13-LEFTOVERS.md`): store, terminal and machine-UI fixes; storage/engine leftovers in `Integrations/VolumeCopies.cs`, `LogFeed.cs`, `CatalogFile.cs`, `ImportFiles.cs`; one `relative_bind` rule for ENGINE-1 / ADOPT-3.
5. Four stopgaps base 2.0.0 already covers: switch now (SettingsGroup `Save = false`; KitParts ListRow/ValuesBox/ResultBox/HeroCard/Bars/FilterChips; row menu outside the explorer table; delete unused LoadPanel, StatusStrip, LookList). The other 11 wait for base parts (dense table with named ids and sticky columns, fold-open grid, day's load panel, busy button, checkbox hint, ConfirmDialog.TitleValues in base dev.4, code editor and diff view after an owner mockup, terminal screen).
6. Then 0.2.1-dev.2: bump `Directory.Build.props` and `deploy/stack/docker-compose.yml` together, `scripts/check-stack.sh`, tag, deploy (standing yes): backup copy, swap image, healthy. Then paperless and another stack can be taken over (root reads their `.env`). Way back from root needs `chown -R 10020` of the data volume and group_add again (decision 140).

## Owner questions open

- Grant "below a folder": read-only only (recommended), or the app sees those folders, or as is (GUARD-4). The coordinator asks him.
- Look changes waiting for a picture: MUI-3 (buttons for core and loose containers), MUI-4 (kept stacks without containers in the list), MUI-6 (Stop/Pause greyed out for the app's second container), the "log shortened" notice (ENGINE-4).
- STORAGE-2: copies cancelable, or run beside other jobs.
- Answered 13 Dec: core pause/update one click (decision 149); service names on proxy: keep today's rule (decision 142).

## Rules for this phase

- No release while any stopgap is in the app (owner); dev pre-releases only when the server or another repo needs one.
- Quick checks on GitHub (`bash <(git -C ~/projects/base show origin/dev:tools/check-gh.sh)`, skips base's file rules); the full check before `dev` through devq.

## Running

- Server: 0.2.0 (way back `.bak-0.2.0-dev.13`). No deploy running. Dockhand keeps running (owner).

## Only on the old PC

- Nothing needed: worktrees under `.claude/worktrees/` hold no unpushed work after the hand-over; scratch notes in the session scratchpad (not needed).
