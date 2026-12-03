# Parts the screens need and the base does not have yet

The screens of this app (UI Designer, tab docker-app) are built from Kit classes. Where the base has no public component or no Kit rule for a part, the page uses the nearest base part, and the part is named here for the base chief chat (CODE-07, C-14). No CSS is written in the app for any of them.

## Stopgap components in the app (`src/DockerApp/Components/KitParts.cs`)

The classes exist in `kit.css`; the base only has no public C# part that writes the markup (its `Lead`, `ListRow` and `RowList` are internal to `Base.Web`). The app writes the catalogue markup itself. When the base publishes them, the app switches and removes its own.

| App part | Kit markup | Wanted from the base |
|---|---|---|
| `RowLead`, `AppRow`, `RowList`, `AddRow` | `ul.list > li > .row.wrap > .dot, .g > .rn + .rm, .badge`; `a.addrow` | public `Lead`, `ListRow` (with an optional link), `RowList`, `AddRow` |
| `HeroCard` | `.card.hero2 > .hs` + `.trio` | public part for the card with the number trio |
| `ValuesBox` | `.block.vals > .kv > .k + .v` | public values box |
| `QuietLine` | `p.quiet > icon + text` | public quiet line with an icon |
| `ResultBox` | `.resbox > .ring + .rn + .rm` | public result card |

## Kit rules the screens use that `kit.css` does not have

| Part in the screen | Where | What the app does now |
|---|---|---|
| `.row.tall` (rows of 66 px) | every list of rows | normal `.row` (58 px) |
| `.backl` (the text "back" button above the head) | stack page, "Datenbank anlegen" | the base's `PageHead` back arrow |
| `.agent` + `.atile` (head with a tile of the stack and a line with the count) | stack page | `PageHead` with title and a fixed second line (no count) |
| `.wideb` (a full-width button under a card) | "Datenbank anlegen" | `Button` with `Wide = true`, outside the card |
| `.lv > .step` as a form field (a stepper that sends its number) | "Verbindungen" | the number field of `FormControl`; the Kit's `.step` only rolls a shown number, it sends nothing |
| `.scrim` + `.sheet` without a head (a result or question that starts with its own title) | password result, "Datenbank entfernen" | `DialogCard` (with its head and close cross) |
| a hint under a field as `p.quiet` with an info icon | every form | the hint of `FormControl` |
| the copy button as a separate full-width button | password result | `CopyText` inside the values box (copies, and is selectable without script) |
