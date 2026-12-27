# How an app of the family is built

One page, the same in every app (`base/START.md`). An app's own `CLAUDE.md` says only what is special there. Everything else is looked up, never read whole:

| You need | Look here |
|---|---|
| a part (table, form, dialog, menu, chart) | the catalogue `/base/catalog` in the running app, or `ls base/src/Base.Ui/Components`; each part says at its top what it does |
| how something is written | `grep -n '<word>' base/GUIDE-CONTENTS.md`, then only those lines of `base/GUIDE.md` |
| a rule with its number | `grep -n 'AUTH-03 ' base/RULES.md`; the MUST rules are the security rules and always hold |
| why something is as it is | `grep -n '<word>' docs/DECISIONS.md` |
| what is going on now | `docs/STATE.md`, one page |

## The shape

- **The server writes the pages in C#.** No single page app, no build step in the browser. A page works without script; a script only improves it. A part of a page that changes is swapped (`Form.SwapParts`, `SwapPart`), what arrives later is a `Deferred` of fixed height. JSON only for very long lists, live numbers and phone apps.
- **Folders** in `src/<App>/`: `Pages/` (one class per page: `Load` fetches everything, `Define` builds and awaits nothing), `Components/` (parts of this app's own subject), `Service/` (one class per operation, the only door to the data; names area, operation and **permission**), `Logic/` (rules and writes of more than one statement; takes a transaction, never opens one), `Data/` (records that check themselves), `Migrations/` (`NNN_name.sql`, only added, never changed), `Integrations/` and `Workers/` when needed, `Texts/de.txt` and `en.txt` (same keys; no text in code), `Assets/app.css` (the colour and almost nothing else), `<App>Host.cs` (what the app is). More than eight files in a folder: one folder per topic.
- **A page calls services, never SQL.** SQL stands in a service or in `Logic/` and always names the owner of the row, or the person it is shared with.
- Return `Result` or `Error` with a stable code that has a text. Check input with a `Validator` and show every wrong field at once.

## Always

1. **`base/` is a copy and is never edited here.** A part is missing or cannot do what is wanted: improve it in the base repository on a branch. A fault in a part is fixed there, so it is gone in every app.
2. **Security is not negotiable:** every page and service names its permission; a form that writes carries the token and is checked for its origin; markup is never written from text; secrets are sealed, never logged; no own cryptography; no new package without the owner's yes.
3. **Nothing private in the repository:** no real names, addresses, hosts, tokens or data, also not in tests and pictures. Never type a real password.
4. **How it behaves:** wide windows on a computer, one column on a phone; a list that is cut shows that there is more; keys are visible where there is room; what can be typed is typed; close, cancel and save lead back to where one came from; nothing jumps. An empty, a full and a failed state each say what to do.
5. **Colours only from tokens,** the app's own colour is one variable in `Assets/app.css`.

## From idea to the owner

1. A plan of at most ten lines: what he sees afterwards, which page and parts, when it is finished.
2. Build the real page with made-up data. Run it and look: 390, about 900 and 1440 px, light and dark, long texts, many rows. Press every key you changed.
3. Tests of what changed: `dotnet test --project tests/<App>.Tests/<App>.Tests.csproj -- --filter-class "*<Name>*"` with `BASE_TEST_DB` set. A test proves what would hurt: rights, other people's data, money, saving, and a key that must do what it says (send the form that stands in the page). No test for words, order, looks or source text, no waiting for a clock; one that was red without a fault is mended or deleted the same day. All tests run on GitHub when `dev` is pushed, the long walk at night.
4. Commit small, docs in the same commit, push to `dev`. How it gets onto the owner's server stands in his own rules, not here.
5. `docs/STATE.md` says in one page what runs, what is open and what comes next. A finished plan, a review or a report is deleted: git keeps it.
