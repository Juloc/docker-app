# How an app uses the base

Short guide: per topic the shortest example and the traps. Start with [START.md](START.md), rules in [RULES.md](RULES.md), every part with its code at `/base/catalog` (each part's file says at its top what it does). Find a topic in [GUIDE-CONTENTS.md](GUIDE-CONTENTS.md).

## Make an app

```bash
scripts/new-app.sh notes ../notes --accent 152
```
- Names are kebab-case. The result is a complete repository: project, `base/` copy, tests with page budgets, Dockerfile, Compose, CI, `CLAUDE.md`, README, `docs/`.

## What an app is made of (layout)

- A page calls services; a service calls logic; nothing in `Pages/` or `Components/` touches the database. `base/` knows no app.
- Folders in `src/<App>/`: see [START.md](START.md). More than eight files in a layer folder: one folder per topic (`Service/Items/`, namespace `MyApp.Items`); `check-app.sh` checks it.

### The four calls

```csharp
var builder = WebApplication.CreateSlimBuilder(args);
builder.AddBase(MyAppHost.Options);      // the data sources, accounts, the door, the guard, headers, texts and files
var app = builder.Build();
app.UseBase();                           // the pipeline
app.MapBase();                           // the pages and services of the base and of the app
await app.StartBaseAsync();              // migrations, the setup code in the log while there is no account
await app.StartAsync();
```
- The app is one `BaseAppOptions` (id, name, colour, menu, roles with permissions, settings, migrations). A person has one role; pages and services name a permission; `admin` holds all.

## Base beside pages of the host's own

```csharp
builder.AddBase(MyAppHost.Options with { DataFolder = "/var/lib/myapp", PoolSize = 20 });
var app = builder.Build();
app.UseWhen(BaseApp.IsBaseRequest, branch => branch.UseBase());   // the old pages get none of base's headers or error pages
app.MapRazorPages();                                              // the host's own
app.MapBase();
await app.StartBaseAsync();
```
- The host's own requests get nothing of base: no header, no error boundary, no unknown-address page; own `wwwroot` files win as usual.

## Parts in other assemblies

- `BaseAppOptions.PartAssemblies` names libraries whose services, tools, pages, texts and embedded files are found. An app text replaces a part's text of the same key only with `#! override` on the line above.

## A page

```csharp
[Page("/items/{id:guid}", "items.read")]
public sealed class ItemPage(ReadItem read) : Page
{
    private ItemRow _item = default!;
    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);     // one service call; the permission was checked before the page was made
        if (!result.Ok) { c.Fail(result.Error!); return; }                    // 404, 403 or the error card
        _item = result.Value;
    }
    public override void Define(PageBody page)                               // the frame: a few dozen objects
    {
        page.Title("items.title");
        page.Add(new Card("items.list", new Table<ItemRow>(_rows, Columns, "items.empty")));
    }
}
```
- `Load` fetches everything before the first byte; `Define` awaits nothing; both call services only.
- A form posts to its own page: override `Post`, call the service, answer by redirect. A step-up posted without its press is answered with "Really?", never with a change.
- After a post that did something, redirect (`?done=N`, only a number, clamped), so a reload writes nothing twice.
- Hosts a page talks to are written in code, never taken from the request.

## Page templates

- The start app's pages are the templates: working pages with service, German and English texts, budget and walkthrough line. Copy the file, its service and texts, rename.
- `/timeline` and `/files` show the month grid and the files view.

## A service

```csharp
public sealed record NewItem(string Title, string Note);
public sealed class CreateItem : Service<NewItem, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "items.write");
    protected override Error? Validate(NewItem input) => ItemInput.Clean(input.Title, input.Note).Check.Error;
    protected override async ValueTask<Result<Guid>> Run(Call<NewItem> c)
    {
        var id = Ids.New();
        await c.Tx.ExecAsync("insert into items (id, user_id, title, note) values ($1, $2, $3, $4)", c.Ct, id, c.UserId, c.In.Title, c.In.Note);
        return id;
    }
}
```
- One class, one operation. The framework checks input and caller and the permission, runs a read on the request's read connection or a write in one transaction, commits.
- A service of area Public, Door or System, with a step-up, marked secret or of the accounts can never be a tool: `[Tool]` on it stops the start.

## A component of your own

- A part the base lacks is built in base (CODE-07); `Components/` holds only parts of the app's own subject. The part writes into the answer's buffer: no LINQ, no string building on the write path.

```csharp
public sealed class Rating(string labelKey, string stars) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("rating"u8);
        h.T(labelKey);                      // a text of the Texts files, encoded once at start
        h.Text(stars);                      // a value: encoded when it is written
        h.Close(Tag.Span);
    }
}
```

## Texts

- `Texts/de.txt` and `Texts/en.txt`, lines `key = value`, lower-case keys, `#` comments, same keys in both (else the start fails); German is the default. Use `h.T("key")`.

## What the hub sets for a person

A person who came through the hub has language, light or dark, colour, density and time zone from there, until they set one in the app (decision 1138). The app does nothing for it: `Caller.Language`, `.Theme`, `.Accent`, `.Density`, `.Zone` and every read of the person's settings are already what counts (own value, else the hub's, else the installation's or the app's, else the device's). `Caller.Hub` says where the values come from. Code of an app that reads `user_settings` by its own SQL sees only the own values: read the view `person_settings`. An app that shows its own appearance card takes `AppearanceCard.For(caller, ...)`, not the constructor. A colour set in the app's own stylesheet stays unless the person chose one.

## Sending a notification

```csharp
await notifier.SendAsync(personId, new NotificationDraft("backup.late", "The backup is late", "It has not run since yesterday.", "/settings", "warn"), ct);
```
- Call `Notifier` after the write has committed (in `Post` after `c.Run` returned, in a worker when done), never inside the transaction.
- The path is a page of this app (starts with one `/`, no `..`, no fragment, at most 500 characters).

## Phone push

- Every `Notifier.SendAsync` also reaches the phones that switched push on; the app writes nothing. It needs `site.address` (https origin, `/settings/installation`).
- A service worker of the app's own replaces the base's; then there is no push switch. A failing `INotificationSink` never fails the send.
- A message about another app: `new NotificationDraft(…) { IconApp = id }` (the id of the host's icon door, `DeskOptions.AppIcons`) puts that app's icon on the phone (decision 1089). Give `FromName` with it (the name you know the app by): the list, the toast and the page show it instead of your own (decision 1092).

## Messages to people through the hub

- With the hub option set, `QueueAsync` (the base's outbox) sends a message the hub delivers even when the app is closed; without it `QueueAsync` is refused. Audience: `HubAudience.OfPerson(hubSub)` or `OfRole("admin")`.

## A list as an explorer: sort, panel and row menu

```csharp
page.Add(new Table<ItemRow>(rows, Columns, "items.empty") { Explorer = true, Key = "items", Head = bar, Foot = foot,
    Sort = new TableSort(sort.Key, sort.Descending, "/"), Panel = new TablePanel<ItemRow>("/items/", "/panel", static r => r.Id),
    RowMenu = menu, Selection = bulk });
```
- `Table.Explorer = true`: card with `Head` (toolbar, chips), dense rows, `Foot` (count, pager), two-line rows on a phone.
- Sort: `SortKey` on a column and `TableSort` on the table. The service whitelists the key again and picks a fixed statement; a sorted cursor holds the sort value too.
- Row menu per row: `Flags` on the `TableMenu`, `.Only("x")` / `.Not("x")` on an entry.

## Long lists

- `Pager` goes on by itself with script and is a link without it. Never `overscroll-behavior: contain` on an area; on a phone the list is in the page unless the page is one full-height area.

## Nothing arrives later

```csharp
[Part("/items/counts", "items.read")]
public sealed class ItemCountsPart(CountItems count) : Part { /* Load calls the service, Define returns the component */ }
page.Add(new Deferred("/items/counts", 80));      // the height is no longer used; it stays so that apps compile
```
- After load nothing changes by itself. A scripted part is written finished by the server; script-only and no-script variants are chosen with `@media (scripting: ...)`, never by script moving or hiding elements.
- A part the person may not see writes nothing; a part that fails or takes too long leaves one error line. `FilterBar` is one row, search first.

## The window that floats over a page

```csharp
services.AddScoped<IFloatWindow, OpenDraft>();                       // asked once per page: answer from ONE service call, null when none is open
new FloatWindow { Key = draft.Id.ToString(), TitleKey = "mail.reply", Subtitle = draft.Subject, Body = new ComposeForm(draft),
    FormId = "compose", SaveHref = "/compose", PageHref = "/compose", CloseHref = "/compose/close",
    Actions = [new("mail.send", Ic.Send, WindowActionKind.Main) { Action = "/compose/send" }, new("mail.discard", Ic.Trash, WindowActionKind.Quiet) { Action = "/compose/discard" }] };
c.ShowWindow(); return PageResult.Redirect(back);                    // in the post that opens a draft: open, with the cursor in the first field
```
- One provider per app, written by the server on every signed-in shell page. No `autofocus`; mark the start field `data-first`. Escape shrinks, never discards.

## Post and swap, the bottom sheet and the add bar

```csharp
new SwapPart("today-groups", groups)                                   // data-swap="today-groups", written by the server, the same on every load
new Form("/today/add", field, button) { SwapParts = ["today-groups", "today-side"] }
new TickButton(action, done, "tick.label") { SwapParts = ["today-groups", "today-side"] }   // or TickButton.Write(ref h, ..., swapParts: names) in a list
```
- Name the parts the answer changes (`Form.SwapParts`); without script it is a plain post that leads back. The token field stays.
- A fault before the post: the form is sent as it is; after it: the page is opened with the redirect's address.

## A bar that stays at the bottom

- `BaseAppOptions.FrameBar = () => new PlayerBar()`. Sound that must survive belongs to an object of the bar, never to an element of the page; after a move an element is disconnected and connected again.

## The window of an app in the desk's taskbar

- `Dock = true` in `BaseAppOptions`, then the page script:

```js
baseDesk.open('/sessions/7', 'Session 7');   // another window of THIS app at that address (relative, or absolute at this origin)
baseDesk.title('Session 7 · build');          // the title of this window; '' gives the app's name again
```
```js
baseDesk.session('conn.1', 'Office PC', [], [], { path: '/pc/1', mark: { colour: 3, label: 'OP', kind: 'desktop' }, programs: [{ app: 'thunar.desktop', name: 'Files', icon: 'data:image/png;base64,…' }] });
baseDesk.front('conn.1', '101');                          // taken only while this window is the front one
baseDesk.bar([{ id: 'session', pill: true, dot: 'ok', text: 'Office PC', label: 'Sessions: Office PC', chevron: true }, { id: 'keys', icon: 'keyboard', text: 'Keys', label: 'Keys' }]);
baseDesk.forget('conn.1');
baseDesk.keys(true);                                      // this program wants ALL keys now (a remote computer); false gives them back
baseDesk.on('keys', ({ locked }) => { /* whether the desk holds them: say how to leave (hold Esc) */ });
```
- The desk page never opens inside a window.

## Budgets

- Per page: 3 service calls, 3 trips to the database (the session with the shell, two for the page), 100 kB HTML uncompressed, 30 ms warm on the server (100 ms for a part). `PageBudgetTests` guards them; a `[Budget(...)]` raises one and says why.
- What cannot keep the budget is a `Deferred` of fixed height.

## Keep an app up to date

```bash
scripts/check-app.sh ../notes
```
```bash
scripts/sync-base.sh ../notes
```
- `check-app.sh`: was `base/` edited, how far behind, and the file rules. Read the [CHANGELOG](../CHANGELOG.md) before a sync.
- `scripts/migrate-1.0.sh ../old-app` moves a 0.x app on a branch `migrate-1.0` (clean tree needed).

## Lifting all apps to a base tag

- `scripts/lift-apps.sh <tag> [--list file] [--only owner/repo] [--dry-run] [--jobs N]`; the list (default `~/.config/base/apps.txt`, one `owner/repo` per line) stays outside every repository.
- It never forces and refuses a missing tag or another major; an app on a commit the tag does not hold is `blocked`.

## Check an app before a push

```bash
base/tools/check.sh
```
- In an app: build, file rules, tests (with budgets), walkthrough; last line `check: green` or `check: red (...)`. Only build, tests and security tests block.

## Running behind a reverse proxy

- `X-Forwarded-*` is believed only from `BASE_PROXY_TRUSTED` / `proxy.trusted`; this machine always is, no private network by default. Publish the app's port only to the proxy.

## Installable: manifest, icons, push

- Nothing to write: `/manifest.webmanifest`, icons and `/sw.js` come from `BaseAppOptions`. The worker only shows the phone push: no page goes through it and it keeps nothing (decision 1081); `Installable = false` leaves it out.

## Your own icons in the one icon file

- Add a missing symbol to the one icon file; never draw one with CSS or ship a second sprite (KIT-01).

## A thing as a coloured card

- `ColorCardGrid` of `ColorCard`s, and `ColorCard` with `Size` for the head of the thing's page (decision 1151). The colour: a class of the app, `.shop-x { --card-color: #1f3b73; }`, on `Color` of the card and the `ColorPlate`; do not restyle the card.

## The kit's CSS

- `kit.css` is assembled at start from `src/Base.Ui/Styles/kit.parts` inside `@layer legacy`; edit the listed files, never look for a `Kit/kit.css`.
- A part's CSS stands once in its own `Components/<Name>/` file, dark and wide included (`CssPartsTests`). The page links it only when a component names it (`h.Use("c/<Name>.css")`). A redefined selector needs an entry (KIT-07).
- A part that `kit.parts` lists as `path on <name>...` is **linked on use** (decision 1083): it keeps its place in the order and the layer `legacy`, is not in `kit.css` and is linked (page head, `X-Base-Styles` of a later part) wherever the written markup holds one of its names (`.class`, `.start-*`, `b-element`, `[data-x]`), also when an app wrote the class by hand. Every rule of the file asks for one of them (`CssPartsTests`). Markup a script builds is not read: name the element of the script too (`b-date` for the month grid). `node scripts/css-check.mjs cost|order|compare` measures the pages, finds rules whose order would now decide and compares what the browser computes.

## A token interface next to the session

- For a device or app with a bearer key: `new ApiDoor("/api/v1", ctx => CheckKey(ctx), maxBodyBytes: 1 << 20)` in `BaseAppOptions.Doors`. The check is required; a door reads no cookie and sets no identity.
- A stream holds no connection and no transaction (`Op.Execute`):

```csharp
[ServiceEndpoint("POST", "/api/ai/v1/chat", Stream = true)]
public sealed class Chat(Upstream upstream) : Service<ChatIn, EventStream<Piece>>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);          // Execute only; the area is User, Admin or Door
    protected override async ValueTask<Result<EventStream<Piece>>> Run(Call<ChatIn> c)
    {
        var answer = await upstream.StartAsync(c.In, c.Ct);                     // anything that can still be refused: before the first byte
        if (!answer.Ok) return answer.Error!;                                   // an ordinary error with its status, in the door's shape
        return new EventStream<Piece>(Pieces(answer.Value, c.Ct));
    }
    private static async IAsyncEnumerable<Piece> Pieces(Upstream.Answer a, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var text in a.ReadAsync(ct)) yield return new Piece(text);        // one `data: {"text":"..."}` event each, flushed
        // throw new EventStreamException(error) here: `event: error`, with the code and message of the error
    }
}
```

## A key of its own for one door (a drive over WebDAV)

- A key opens the door of its scope and nothing else; a tool token never opens yours (SEC-10). Declare the scope, list every method as a door, map it behind `KeyDoor`:

```csharp
TokenScopes = [new("drive", "files.drive_key", SelfService: true, "files.read")],          // text key in de and en; the right it needs
RawDoors = [new("PROPFIND", "/dav/{**path}", DoorProof.ScopedKey, "drive"), ...],          // one entry per method
app.MapMethods("/dav/{**path}", methods, (HttpContext ctx) => KeyDoor.RunAsync(ctx, "drive", (scope, caller) => Dav(ctx, scope, caller)));
```
- Your settings page calls `CreateOwnKey(new("drive", computer, days))` (answer: the key, once), `ListOwnKeys("drive")`, `RevokeOwnKey(id)`; its forms carry `Confirms = CreateOwnKey.Purpose` / `RevokeOwnKey.Purpose`.
- The scope's right is asked when a key is made and at every call (403 without it); what else the person may do (writing, the owner of a file) your services check. Only HTTPS, no browser; a read-only key gets GET, HEAD, OPTIONS, PROPFIND.
- One key has 1200 calls a minute at these doors, then 429 with `Retry-After`; set `CallsPerMinute` on the scope for another number.
- A new password, a new or removed authenticator and "sign out all others" end these keys (never tool tokens).
- Serve a person's file with a fixed content type and `Content-Disposition: attachment`, and bound the body size yourself.

## The tool door: a model uses your app as one person

- Every app has `POST /api/mcp/v1`; people make access tokens on `/settings/access-tokens` (the client sends `Authorization: Bearer <token>`). Nothing to wire.
- Mark services `[Tool(Main = true)]` for about ten a model sees first (at most 15), `[Tool]` for the rest, `[NoTool("why")]` for never.
- Every statement must name the owner (`where user_id = $1`, `c.UserId`), or a token reaches others' rows. A token never opens a page.
- The door takes out of an answer what looks like a key. A digest the next call needs is marked on the output record, `record Plan([property: NotSecret] string Digest, ...)`: hex or base 64, at most 128 characters, a `string` whose name is not one of a secret (else the start stops). Never mark a key or a token.

## Tools through the hub: the connect key and the statement

- The hub's `ai` app uses your tools: it needs a connect key with scope `tools` (seen and revocable on `/settings/connected-apps`) and a signed statement per call naming the person; the hub must be switched on. A wrong chat statement is refused (`chat_invalid`, `chat_app`, `chat_end`).

## Writes through the tool door: freed tools, undo and preview

- Every write asks first; a person may free a tool or set "do it, tell me, let me undo" on `/settings/ai-tools`. A `Dangerous` tool and one that `GoesOut` always ask, and a write that does not say `GoesOut` counts as one that does: say `GoesOut = false` for what stays inside. A critical one never runs.
- Count the write tools of an app that say nothing (from the app's folder; a count from the source, a service that builds its `Info` with a helper is not seen): `grep -rlZ '\[Tool\b' src --include=*.cs | xargs -0 -r perl -0777 -ne 'while(/\[Tool\b[^\n]*\]\s*(?:\[[^\n]*\]\s*)*[^\n]*?class\s+(\w+).*?ServiceInfo\s+Info\s*=>\s*([^\n]*)/sg){my($n,$i)=($1,$2);print "$n\n" if $i=~/Op\.(Write|Execute)/&&$i!~/GoesOut|ReadsOnly\s*=\s*true|Danger\.(Dangerous|Critical)|StepUp/}' | wc -l`

```csharp
[Tool(Main = true)]
public sealed class SetItemDone : Service<DoneChange, None>
{
    public override ServiceInfo Info => new(Op.Write, "items.write") { Undo = typeof(UndoItemDone) };
    // ...
}
[Tool]                                                         // the undo is a tool too; it takes the id of the entry
public sealed class UndoItemDone : Service<Guid, None> { /* ... */ }
[Tool(Main = true)]
public sealed class DeleteItem : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "items.write") { Danger = Danger.Dangerous, Preview = typeof(PreviewDeleteItem) };
    // ...
}
```
- The undo works from the id alone, as the person; if it would change nothing it returns an error (`item.unchanged`), never ok.
- A service never asks by `Caller.Via`: the framework decides from way in, `Danger` and approval.

## AI changes: before and after, the archive, the notice

- The base records every AI change and keeps deleted rows. In a write tool, say what changed; build the before/after sides only `if (c.Recording)`. A restore answers with an error when a row with that id exists again.

```csharp
[Tool(Main = true)]
public sealed class DeleteItem : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "items.write") { Danger = Danger.Dangerous, Restore = typeof(RestoreItem) };
    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var rows = await c.Tx.QueryAsync("delete from sk_items where id = $1 and user_id = $2 returning id, title, note, done, created_at", Row, c.Ct, c.In, c.UserId);
        if (rows.Count != 1) return Error.NotFound();
        c.Archive("item", c.In.ToString("D"), rows[0]);       // false and nothing stored for a page
        return new None();
    }
}
```

## Connecting to an address a person names

```csharp
var rules = new OutboundRules(AllowPrivate: true, AllowLiterals: true, AllowLocalNames: true);   // a runner on the LAN (192.168.x.x, runner, runner.lan); the default is public addresses only, any port, names only
var ok = Outbound.CheckAddress(input.Url, rules);                                     // Result<Uri>: in the form, v.Fail("url", ...) when !ok.Ok
var http = new HttpClient(Outbound.CreateHandler(rules)) { Timeout = TimeSpan.FromSeconds(10) };   // no redirect, no proxy, no cookie, checks the address the socket connects to
```
- Always `Base.Web.Net.Outbound`: check the typed text at save, let the connection judge the resolved address. Plain http only to private addresses with `AllowPrivate`.
- Never raise the HTTP version on this client (HTTP/3 skips the connect check).

## The AI through the hub

- `await ai.AskAsync(person, "tasks.sort", system, text)` (`HubAi`): text or a fixed error code. The administrator enters hub address and app key on the connections page.
- Files need "Files" ticked at the hub; a drawing takes 45 to 60 s (5 minutes at most): call from a job, never while a page waits.

## Large AI jobs: an order

- Above the daily limit (100 calls): an order, off until setting `ai.order_calls` is above 0; ends after 7 days, one per person.

```csharp
// the write service of the person's button (AiOrders and Jobs are injected)
var calls = pages.Count + Math.Max(2, pages.Count / 10);      // a margin: a call cut off or answered without use counts, and the piece is asked again
var order = await orders.StartAsync(c.Tx, c.UserId, "novel.figure", calls, c.Ct);
if (!order.Ok) return order.Error;          // ai_off, ai_orders_off, ai_order_too_large (field max), ai_order_running
var now = clock.GetUtcNow();                                   // TimeProvider
foreach (var (page, i) in pages.Select((p, i) => (p, i)))      // one a minute: see below
    await jobs.QueueAsync(c.Tx, "figure", $"{order.Value}:{page}", new FigureJob(order.Value, page, pages.Count), now.AddMinutes(i), c.Ct);
// the handler of the kind "figure"
public async Task RunAsync(JobContext job, CancellationToken ct)
{
    var work = job.PayloadAs<FigureJob>()!;
    if (!await figures.HasAsync(work.Order, work.Page, ct))                   // stored under its key: never made twice on purpose
    {
        var picture = await ai.InOrder(work.Order).DrawAsync("novel.figure", "A fox on page " + work.Page, ct: ct);   // may throw JobLaterException: let it through
        if (!picture.Ok)
        {
            if (picture.Error!.Code == "ai_order_stopped") return;                  // stopped: the other jobs end here too
            if (picture.Error.Code == "ai_order_spent")
            {
                await orders.FinishAsync(work.Order, ct);                           // else the person waits 7 days for the next order
                return;
            }
            throw new InvalidOperationException(picture.Error.Code);                // the queue tries again with its back-off
        }
        await figures.SaveAsync(work.Order, work.Page, picture.Value, ct);
    }
    // also for a run again after the piece was stored
    if (await figures.CountAsync(work.Order, ct) == work.Total) await orders.FinishAsync(work.Order, ct);
}
```
- Store each piece under its key and finish the order when spent, else the person waits 7 days; a job may run twice.

## Let other apps connect

- The base builds the granting half of connect: the person signs in here once, ticks rights, the other server fetches its key with a one-time code (`ConnectOptions`; its hooks must not write). Keys are listed at `/settings/connected-apps`.

```csharp
Connect = new ConnectOptions { Scopes = [new("things.read", "connect.scope.things_read"), new("things.write", "connect.scope.things_write")] },
Doors = [new ApiDoor("/api/things", ctx => ctx.RequestServices.GetRequiredService<ConnectedApps>().PassAsync(ctx, "things.read"), 64 * 1024)],
```
- Rights that only some may give: `OnGranted` runs at every exchange; check ALL of `grant.App.Scopes` when `grant.KeyMade` (kept rights are handed out again), with `GrantedByBefore` and `ScopesBefore` for what the connection was. A throw refuses it and the old key stays.

## Connect to the hub or to another app

- `/settings/connect` in the person menu: address, "The centre (JulOS)" or "Another app", tick, Connect. One connection to the hub carries every right: never add the hub as "Another app" too.
- If the other side cannot be told on removal, the page offers "Forget without telling it".

## Error reports to the hub

- A linked app reports crashes and 5xx without message, value or person; no code to write. `BaseAppOptions.ErrorReports = false` keeps and sends nothing.

## Installed by JulOS

- Nothing in code: the installer writes `install.json` (mode 0600) into `BASE_DATA` and the app links itself at first start; if that fails it is a fresh installation with the setup code in the log.

## Passkeys

- Nothing in code. The administrator sets the address on `/settings/installation`: a host name (not an IP), `https` (`http` only for localhost), no path.

## The parts of a desktop

- A workspace page names its kind: `[Page("/desktop", Permissions.Session, Workspace = Workspace.Desktop)]` with `page.Add(new WorkspaceStart(...))`; without it the page fails.
- Images (`ImageHref`, `Image`, `Gallery` `Src`) are image routes of this server that change nothing on GET.

## A widget for the desk

```csharp
[Part("/widgets/open", Permissions.Session)]
public sealed class OpenWidget(ReadCounts counts) : Widget
{
    private int _open;
    protected override async ValueTask LoadData(PageContext c) => _open = (await c.Run(counts, new None())).Value.Open;
    protected override IComponent Content(string size) =>
        new El(Tag.Div, new El(Tag.B, new Text(_open.ToString())), new El(Tag.Span, new Text("open"))).Class("d-big");
}
```
- A tile is 1x1, 2x1 or 2x2 with a fixed height; `Content(size)` fills it; the page is `/widgets/<name>` with its permission.

## An app that is itself a hub or a sign-in centre

- Own raw doors (an endpoint you map that is no page or service) are declared: `BaseAppOptions.RawDoors = [new RawDoor("POST", "/oidc/token", DoorProof.Code)]`.
- `new Place(..., Check: c => c.Name == owner)` shows a place to one person; `HubPeople.SubOfAsync` / `ActiveAsync` give hub `sub`s.

## An app that takes people in by itself

- `Registration = new RegistrationOptions { Role = "member" }` (a role of the app, not admin). The hook is also called for a hub person's first sign-in; an error makes nobody.

## Answering a file behind the session

```csharp
app.MapGet("/covers/{id:guid}", (HttpContext ctx, Guid id) => FileAnswer.GuardedAsync(ctx, "notes.read", async (scope, caller) =>
{
    var found = await scope.Run(readCover, id, ctx.RequestAborted);        // your own service: the owner's rule is yours
    return found.Ok ? FileAnswer.Stream(File.OpenRead(found.Value.Path), "image/png") : found.Error!;
}));
```
- Declare the raw door, guard first. SVG and HTML never run script in your origin; a stream is closed on every road.

## HTML that is not yours: the locked frame

```csharp
// the page of the mail: the frame, the way to the pictures, the plain-text variant
page.Add(mail.HasHtml
    ? new LockedFrame($"/mail/{id}/body") { OutsideImages = images, LoadImagesHref = $"/mail/{id}?images=1" }
    : new PlainTextBody(mail.Text));
// the endpoint of the frame: a page whose Load answers the HTML (the session and the permission were checked before Load runs, SEC-03)
[Page("/mail/{id:guid}/body", "mail.read")]
public sealed class MailBody(MailReader reader) : Page
{
    public override async ValueTask Load(PageContext c)
    {
        if (c.RouteGuid("id") is not { } id || await reader.GetAsync(id, c.Ct) is not { } mail) { c.Fail(Error.NotFound()); return; }      // your own rule: may this person read this mail?
        c.File(LockedHtml.Answer(mail.Html, LockedHtml.ImagesRequested(c.Request)));
    }
    public override void Define(PageBody page) { }
}
```
- Foreign HTML only in `LockedFrame` with `LockedHtml`: `src` is a path of your app, the endpoint is a guarded page, never public. Never clean HTML with a package.

## An app whose people already exist: import with the old password

- `PeopleImport.ImportAsync(name, legacyHash, role, blocked)` once (ASP.NET Identity hashes); people move over by signing in. A blocked person cannot sign in until let in.

## The second factor

- Default `SecondFactorMode.Optional`; `Required` lets nobody in by password alone and keeps the last factor.

## Handing a sign-in back to a native app

- Name each scheme once in `HandBackSchemes`, answer with `PageResult.HandBack`; an unlisted scheme is a 500. The code in the address is short-lived and single-use.

## Hooks for people: card, deleted, changed

- `IPersonCard` (`LoadAsync(context, personId)`) adds a card on `/people/<id>`: keep no people list of your own.
- `IPersonDeleting` offers two to four choices in the delete dialog; an exception refuses the delete (fail closed).
- `IPersonChanged.ChangedAsync` runs in the web process only, with a token that is never cancelled; it cannot stop the change.
- `IAccessEnding.EndAsync(tx, person, ct)` ends what only your app knows when a person's access ends (the hub's `access_ended`, a block, a delete): share links, keys of your own tables, open connections. It runs INSIDE the transaction that ends base's sessions, keys and links (write through `tx`, never commit; a throw undoes everything). Register with `services.AddSingleton<IAccessEnding, MyHook>()`. Your own statements on `users` ask it through the next line.
- **"This person's access holds"** (active AND not ended by the hub) is asked through `PersonAccess` (`Base.Accounts`), never written by hand: `join users u on u.id = x.owner_id and {PersonAccess.Holds("u")}` where the statement reads `users`, `where {PersonAccess.HoldsFor("mail_account.owner_id")}` where it does not (the column with its table, or a parameter). In C# it is `UserRow.AccessHolds`. An app's own helper for this can go. `check-app.sh` finds `state = 'active'` without the second half (`tools/access-guard.py`); a statement that rightly asks the state alone stands in the app's `scripts/access-allow.txt`: the file, a tab, a piece of the line, with a `#` line that says why.

## Groups of people and sharing one thing

- A person sees only the names of their own groups: offer `ListOwnPeople`, never `ListPeople`. The share is (`kind`, item id as text), never your table.

```csharp
// share: a write service of the app
var own = await c.Tx.QueryAsync("select 1 from lists where id = $1 and user_id = $2", static r => 1, c.Ct, c.In.List, c.UserId);
if (own.Count == 0) return Error.NotFound();
var done = await shares.ShareAsync(c.Tx, c.UserId, c.In.Person, "list", c.In.List.ToString(), c.In.MayWrite, c.Ct);
// read the own and the shared rows in one statement: person_shared_with($1, kind) gives owner_id, item, may_write, created_at
var rows = await c.Sql.QueryAsync("""
    select l.id, l.title, l.user_id = $1 or s.may_write as may_write
    from lists l
    left join person_shared_with($1, 'list') s on s.owner_id = l.user_id and s.item = l.id::text
    where l.user_id = $1 or s.owner_id is not null
    order by l.title limit $2
    """, ReadList, c.Ct, c.UserId, limit);
// before a change of one row (MayReadAsync for a read); the owner comes from the row
if (!await shares.MayWriteAsync(c.Tx, c.UserId, ownerOfTheRow, "list", id.ToString(), c.Ct)) return Error.NotFound();
// delete the thing: its shares end in the same transaction, so nobody has it, not even if the item comes again
if (await c.Tx.ExecAsync("delete from lists where id = $1 and user_id = $2", c.Ct, id, c.UserId) == 0) return Error.NotFound();
await shares.UnshareThingAsync(c.Tx, c.UserId, "list", id.ToString(), c.Ct);
```

## A second process of the same app

- Use `SessionReader`, never `SessionStore.ResolveAsync` (it rotates cookies and writes `last_seen`); the second process never sets a cookie.

## Files of a person and links to them

- `BaseAppOptions.Files = new FilesOptions()` (`Share: false` for no links). Bytes lie in `BASE_DATA/files`: back the volume up with the database. No door of your own.

## Pictures and background work

- `ImageDerivatives.WebpAsync(path, 256, edit, options, ct)` makes smaller copies (HEIF only when asked). The job queue may run a job twice: a second run must find the work done.

## Reading text from pictures and PDFs

- Optional `Base.Ocr`: add `<ProjectReference Include="..\..\base\src\Base.Ocr\Base.Ocr.csproj" />` and the project to the solution; `IOcr.ReadAsync` / `ReadPageAsync`, `maxPages` caps a PDF (1 to 500).

## Reading documents from Paperless

- Optional `Base.Paperless` (GET only), referenced like `Base.Ocr`; runs every `paperless.interval_minutes` (default 60). The same find may come twice.

```csharp
// in BaseAppOptions
PartAssemblies = [PaperlessModule.Assembly], Migrations = [Migrations, PaperlessModule.Migrations], UsesJobs = true,
Settings = [.. PaperlessModule.Settings],            // address, interval, own networks: put PaperlessModule.Fields on your installation settings page
// before AddBase
builder.Services.AddPaperless(new PaperlessOptions("receipts.write", [new PaperlessKind("receipt", "receipt.kind", "rechnung|kassenbon|beleg")]));
builder.Services.AddSingleton<IPaperlessConsumer, ReceiptConsumer>();   // one per kind
sealed class ReceiptConsumer : IPaperlessConsumer
{
    public string Kind => "receipt";
    public async Task<PaperlessVerdict> TakeAsync(PaperlessFind find, CancellationToken ct)
    {
        var file = await find.SaveOriginalAsync(ownerKey: "receipt:" + find.Summary.Id, ct: ct);    // a file of find.Person
        if (!file.Ok) return PaperlessVerdict.Again(file.Error!.Code);
        // your rows, keyed by (find.Person, find.Summary.Id): the same find may come twice after a restart
        return PaperlessVerdict.Taken;
    }
}
```

## If nobody can sign in: the emergency access

- Needs only access to the server, nothing in code; the README made by `new-app.sh` says the three lines. The new account is local; the hub never changes its role.

## Choose from a list: the pick field and the check tree

One of many (a category, an account, a contract) is `new PickField(name, labelKey, Form, rows) { Start, NoneKey, NewHref, Source }`; several behind a field are `new PickManyField(name, labelKey, Form, rows) { Start, NoneKey, HintKey, NewHref, NewKey, Source }` (its `Source` is a page whose content is a `CheckTree` of the rows) (decision 1142: the same rows and window, "Apply" takes them over and with nothing ticked says `NoneKey`; the page reads them with `GetAll(name)`), and a tree that stands on the page is `new CheckTree(name, labelKey, rows) { Selected }` (decision 1102). A row is `new PickRow(id, name, parentId) { Icon, Colour, Sign, Sub, Choosable, EditHref, AddHref }`, the list flat in the order shown; `End` stands at the end of the name's line and, where that is too narrow, goes behind the second line. A row without a `Sign` under a heading that has one shows the heading's in the closed field. The app gives the addresses of its own dialog pages for new and edit; `Source` is a page of the app whose content is a `PickList` of the same rows, and the page that saves a new one redirects to an address with `?made=<id>`, so the new one is chosen. A window whose only question is the choice is a `PickList` in a `Form` in a `DialogCard`: with script a press on a row sends it. Without script the field is radio buttons under its label. `CategoryPicker` is the old page form of both and stays only for the pages that have it.

## Choose a file: the pick with its sources

- `BaseAppOptions.FilePick = new FilePickOptions()` maps `/base/pick`; never write an upload dialog and never read `Request.Form.Files` of that field yourself (other sources and the intake would be missed). A failed source is an error with a code and text.

## Connect an outside account: Google and others

- OAuth with PKCE and token storage are the base's; the administrator enters client id and secret (`SaveOutsideClient`, step-up, sealed). The person returns with `?outside=<name>&result=ready|denied|failed|noclient`.

```csharp
Outside = new OutsideOptions([OutsideProviders.Google(
    scopes: ["https://www.googleapis.com/auth/tasks"],          // exactly what the app needs: a grant with more or less is refused and revoked
    returnPath: "/settings/google",                               // a local path of the app: where the person lands after the callback
    readAccount: async (r, ct) => await ReadDefaultListIdAsync(r.AccessToken, r.Http, ct) is { } id ? new OutsideIdentity(id) : null,
    permission: "items.write")])                                  // who may connect (default: any signed-in person)
```

## The JSON door, formats and the live channel

- `[ServiceEndpoint("GET", "/api/v1/items")]` for what something other than a page calls (guard of a page; a change needs `Origin` and `X-Base: 1`; body 64 KiB). A `Door` service runs only behind a key of `Doors`; a `System` service only from inside.
- `MapLiveStream(path, permission, call => topic, ...)` pushes news in this process only (several instances: not built).

## Small things worth knowing

- A post without a form body answers a calm 400 `invalid`. Several forms on a page: give each an `Id`.
- Times written by a page are in the person's zone; `<time datetime>` stays UTC.
- A secret in a row of your own: `RowSecret.Seal(table, rowId, plain)` / `Open(...)`, never your own cryptography.
- A browser library: copy its built files to `src/<App>/Vendor/<library>/` with a `VERSION` file; no npm, no build step.
- Settings areas: a `Place` with `SettingsGroup`; the side menu swaps to Back and the areas.
- A dialog page is a page that calls `page.AddDialog(...)`; an ordinary link to it opens it as a window over the page (DIALOG-01), nothing to mark. `[Page(..., Window = PageWindow.Never)]` is for a list or a whole page that shows a dialog only in a rare case (each press on a link to it would ask twice); `Always` and `Dialog = true` on a link are for a card the search does not see (one put on with `page.Add`). A page opened so runs in the page under it: its own script starts from `onPage` or a custom element, not once at load. Its card brings no scripts of its own: a part adds its module with `h.Use` when it writes, the answer names them (`X-Base-Scripts`) and the dialog loads them before it shows the card (decision 1085); so nothing imports a field's module "for dialogs".
- The look of a dialog is `Components/Sheet/Sheet.css` alone (decision 1121): no other file, and no app, styles `.sheet*`. The body is one column with one gap; a part placed in it needs no margin, and one that stacks its own blocks takes `class="stack"` or a card. A new kind of block is checked on "Dialog: everything at once" (`/base/catalog/dialog`) with `tools/dialog-measure.js`.

## Finished parts with their own page in the catalogue

- `MarkChoice` (colour and symbol in a form; every symbol must be in the sprite), `ItemBar` (bar over the pages of one item), `JobPanel` / `JobKey` (a long job), `PickBoard`, `WorkRow`, `TriPane`, `RuleCards` (sorting many things).
- `UpdateHero`, `UpdateList`, `StepTimeline` (updates), `NeedsList`, `DocGrid`, `GroupColumns` with `TaskRow`, `Agenda.Runs`, `DayMarks`, `WhenPick`, `ClockPick` (a time on a clock face; `FormControl.Dial()`), `CalendarPick` (the date picker open in a card), `SwitchTable`, `WidgetBoard` (start page cards).
- "This app" (`/base/catalog?group=this-app`, decision 1137) lists the app's own components with no work of the app. To have one drawn too, mark a static method without parameters that returns it; the group name is not read, the types say which parts it shows:

  ```csharp
  [Example("This app", "Day card", "A day with its sum.", typeof(DayCard))]   // using Base.Web.Catalogue;
  internal static IComponent DayCardExample() => new DayCard(new DateOnly(2026, 1, 5), 12);
  ```

## A chat: the thread, the composer and a streaming answer

`ChatView` is the chat as a part of a page (decision 1143); try it at `/base/catalog/chat`. The app keeps the messages, runs the model and the tools; the part draws and streams.

```csharp
// the page: ChatHead is the head, ChatView the thread and the composer
page.ChatHeader(chat.Title, "/chat", "/chat/new", MenuItem.Link("chatpart.rename", $"/chat/{id}/rename", Ic.Edit, dialog: true), MenuItem.Post("chatpart.delete", $"/chat/{id}/delete", Ic.Trash, danger: true));
page.Add(new ChatView(messages)          // ChatMessage.Me(text, at, question), ChatMessage.Answer(markdown, at, question) or { Body = [new ChatText(..), new ChatFigure(..)] }
{
    Action = $"/chat/{id}", Turn = $"/api/chat/{id}/turn", Resume = $"/api/chat/{id}/resume", Stop = $"/api/chat/{id}/stop",
    Run = runs.Find(caller, id) is { State: ChatState.Running } run ? run : null,          // loaded in the middle of an answer
    Choices = new ChatChoices([new ChatChoice("model", "chat.model", options, chosen)], [new ChatSwitch("tools", "chat.tools", true)]),
    Chats = new ChatList(items) { Search = "/chat", Query = q },          // on a phone the list is its own page with the same ChatList
});
```

- **The page without script** posts the form: `ChatAsk.From(form)` (null: only spaces), store, run the whole turn, redirect back.
- **The turn** (`[ServiceEndpoint("POST", ..., Stream = true)]`, input `{ text, id, lang, again, ...choices }`): refuse with `409` (an error code of the app, with its text) while `runs.Find(caller, chat)` is running (before anything is stored), store the question **once per `id`** (the same id again is the same question: "again" after a failure sends it anew), `runs.Start(caller, chat, id, lang)` (null: one runs already, answer a conflict), start the engine **apart from the request** (`_ = Task.Run(..)`, so leaving the page ends nothing) and return `run.Stream()`. The engine calls `run.Write(words)`, `run.Step(key, words, state)`, `run.Add(block)`, `run.Note`, `run.Approval` and ends with `run.Done()` or `run.Fail(words)`; it gives `run.Stopped` to the model call and stores `run.Markdown` and `run.State` at the end (with the failure words, if any).
- **Resume** (`GET`, input `{ after, question }`): `runs.Find(caller, chat, question)` then `run.Stream(after)`, else `Error.NotFound()`. **Stop** (`POST`, `{ question }`): `runs.Find(..)?.Stop()`.
- **One renderer.** The server writes the Markdown (`ChatText`) for the stored answer, the page without script and every step of the stream: the events carry `{ n, keep, html }`, so nothing is written twice and nothing jumps at the end. While it runs, half-typed marks are held back.
- **Blocks** of an answer are `ChatFigure`, `ChatRows` (three seen), `ChatChart` (plot at most 140 px), `ChatSource`, `ChatStep`, `ChatNote`; nothing in an answer is larger than a card row.
- A run lives in memory (ten minutes after its end, a bounded number): after a restart the app's stored answer is what there is. A block that needs a file of its own gets it with the event.

## Sign-in through the hub without a page

- A person signed in at the hub never sees the sign-in page, and a framed app signs in with one tap; nothing to set.

## Sign in through any OpenID Connect provider

- Only environment variables `OIDC_AUTHORITY`, `OIDC_INTERNAL_URL`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`, `OIDC_NAME`, `OIDC_ROLE_CLAIM`, read once at start; all empty means off (AUTH-19).

## The platform contract

- `BaseAppOptions.Platform = new PlatformOptions { State = [...] }` declares your numbers; nothing is on unless the platform sets the variables (CONTRACT-05).

## An encrypted backup: the shared kit

- `Base.Web/Backup`: `EncryptedStream.EncryptAsync(plain, output, masterKey, ct)` and decrypt, recovery key, targets, retention. The app writes the dump, schedule and SFTP target.

## The guided setup

- Declare first jobs for the administrator or each person; the base makes the page, banner and end page. Keep no wizard of your own.

## Calendar files (.ics)

- `Base.Core.Ics` is the only reader and writer; nothing is fetched and no rule is expanded into dates.

```csharp
using Base.Core.Ics;
var file = await IcsReader.ReadAsync(upload, personZone, ct: ct);     // or IcsReader.Read(text, personZone, new IcsLimits { MaxEvents = 1000 })
if (file.Refused is not null || !file.IsCalendar) return Result.Fail(...);
foreach (var e in file.Events) { var from = e.Start.ToInstant(); var to = e.End.ToInstant(); }
var text = IcsWriter.Write(events, new IcsWriteOptions("-//Example//Calendar//EN", time.GetUtcNow()) { Method = "PUBLISH", Name = "Family" });
```
