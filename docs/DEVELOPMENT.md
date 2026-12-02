# Working on Docker

One container plus PostgreSQL, built on the shared base (version 1.2.0, a copy in `base/`). The pages are built on the server from C# components; there is no build step for the browser.

- Rules: [CLAUDE.md](../CLAUDE.md) and [base/RULES.md](../base/RULES.md). How to build a page, a service, a component and the texts: [base/GUIDE.md](../base/GUIDE.md).
- The app's own code is in `src/DockerApp/`: its definition and the four calls in `DockerAppHost.cs`, the pages and services beside it, the texts in `Texts/de.txt` and `en.txt`, the SQL in `Migrations/`. `base/` is a copy of the base and is not edited here.
- The parts of the interface with their code: `http://localhost:8080/base/catalog` (when the app runs).
- Run without Docker: a PostgreSQL, then `BASE_DB="Host=...;Database=...;Username=...;Password=..." dotnet run --project src/DockerApp`.
- Before every push: `base/tools/check.sh` (the build, the file rules, the tests with the page budgets, the walkthrough; `--quick` leaves the walkthrough out). Its last line is `check: green` or `check: red (...)`.
- The page budgets (`tests/DockerApp.Tests/PageBudgetTests.cs`): every page with a fixed address is asked once with 10 000 made-up rows (`budget-seed.sql`) behind it; its service calls, trips to the database and HTML size are compared with its budget (default 3 calls, 3 trips, 100 kB; a page that needs more says why with `[Budget]`). Put the rows of each new list into `budget-seed.sql`.
- The walkthrough alone: `base/tools/walkthrough.sh`. It starts a throwaway instance, opens every place of the menu at 375, 820 and 1440 px, with and without script, reads the server time of every page, and puts pictures and `summary.md` into `~/.local/share/base-walkthrough/` (the last 3 runs). It needs Docker and a Chromium on the machine. Rows for it are in `scripts/walkthrough-seed.sql`, deeper pages in `scripts/walkthrough-pages.txt`.
- The README is the product page (DOC-01 to DOC-04): when the app changes what it does or how it looks, the README and its screenshots in `docs/screenshots/` change with it. `dev/screenshots.sh` makes them from nothing with the base's walkthrough (a throwaway instance, the made-up rows of `scripts/walkthrough-seed.sql`, every page of its `PAGES` at 375 px and 1440 px, light and dark); write the app's pages into `PAGES` and look at the pictures before they go in.
- Tests (TEST-01): `tests/TestDbGuard.cs` asks for the database. A missing test database skips the database tests on a developer's machine and fails them in CI (`CI=true`), so a workflow can never pass by skipping them.
- Renew the copy of the base: `scripts/sync-base.sh` in the base repository, pointed at this folder; `scripts/check-app.sh` shows drift and the file rules.
