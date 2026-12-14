# How an app uses the base

What a developer of an app needs beyond the README: how to make an app of 1.0, how a page, a service, a component and the texts are written, how a part arrives late, the budgets,
the tools, and the parts that come without writing a file. The rules are in [RULES.md](RULES.md); the parts of the interface with their code are at `/base/catalog` of every running app.
Every file of the start project is an example of what is written here.

Where this guide says "step 7d" and the like, it means the order of work in [DESIGN-1.0.md](DESIGN-1.0.md) section 8: steps 0 to 10 are done (1.0.0 is released), step 11 (the other apps) is open.

## Make an app

```bash
scripts/new-app.sh notes ../notes --accent 152
```

That writes a complete repository: the app's own project (`src/Notes/`, a copy of the start project under its new name), a copy of the base (`base/`), its tests (`tests/Notes.Tests/`, with the page budgets),
the Dockerfile and Compose file, the CI workflow, the agent rules (`CLAUDE.md`), a README and `docs/`. Names are kebab-case (`notes`, `school-notes`) for the repository, the folder, the image and the Compose
project; the name people see is free: `--title "School Notes"`. Then, in the new folder:

```bash
docker compose up -d --build
```

```bash
docker compose logs app
```

Open `http://localhost:8080`, enter the setup code from the log, create the first account. The app runs. Now replace the example feature (a list of things to remember: list, detail, form, settings) by what
the app is for, and keep the pattern. `--accent` is the colour of the app as an angle on the colour wheel (0 to 359), or `--color '#00e5ff'` a colour itself; `--title "..."` the name people see. Write what the app is
for in `Description` of its definition: the sign-in card, `/api/about` and the manifest show it.

## What an app is made of

```
my-app/
  base/                    the copy of the base: never edited (CODE-07)
  src/MyApp/
    MyAppHost.cs           the app's definition and the four calls
    Data/Items/            records: parameters, inputs, rows; an input checks itself
    Logic/                 writes and rules that are more than one statement; takes a Tx
    Service/Items/         one class per operation: the only door into the data
    Pages/Items/           one class per page, with its .css and .js beside it when it needs them
    Components/            parts of the app's own subject only (no stopgaps, CODE-07)
    Integrations/          only when needed: code that talks to another system (the hub, another app, an outside service)
    Workers/               only when needed: work without a request (background and timed jobs)
    Texts/de.txt en.txt    every text a person reads, in both languages
    Migrations/NNN_name.sql
    Assets/app.css         the colour of the app (one variable) and what is special to this app
  tests/MyApp.Tests/       the page budget test and the app's own tests
  scripts/  dev/  docs/  Dockerfile  docker-compose.yml
```

Dependencies point one way: a page calls services; a service calls logic; nothing in `Pages/` or `Components/` touches the database. `base/` knows no app.

**The layout (decision 330 D).** The top folders are the layers; inside a layer, one folder per topic (`Data/Items/`, `Service/Items/`, `Pages/Items/`). A layer that holds more than eight files directly in it, with no topic folder, is too flat: make the topic folders. Below that, keep the files flat; a topic folder for three or four files is fine too (the start app has them, so a new topic has a place to go). **The namespace follows the topic, not the folder path:** `namespace MyApp.Items;` in `Service/Items/ReadItems.cs`, `Pages/Items/ItemsPage.cs` and `Data/Items/ItemRow.cs` alike, so a topic is one namespace across its layers and moving a file between folders changes no `using`. `Integrations/` holds every `HttpClient` (the hub, another app, an outside service: they fail by the network, so they time out and are retried there, not in a service or a page); `Workers/` holds every `BackgroundService` and timed job (they run without a person, so they take their own scope and never a request's caller). An app that has neither kind of code has neither folder. `scripts/check-app.sh` **warns** about: a top folder that is none of the layers, `Integrations`, `Workers`, `Properties`, `bin`, `obj`; a layer folder with more than eight files and no topic folder; an `HttpClient` or `IHttpClientFactory` outside `Integrations/`; a `BackgroundService` or `IHostedService` outside `Workers/` (base's own parts under `base/` are not looked at). The warnings do not fail the check until base 1.2, so an app that is half moved is not red; **with base 1.2 they become findings.** The missing layer folders and a database touch in `Pages/` or `Components/` fail already.

### The four calls

The app's definition (id, name, colour, menu, roles with their permissions, settings, migrations) is one `BaseAppOptions`; the base does the rest in four calls:

```csharp
var builder = WebApplication.CreateSlimBuilder(args);
builder.AddBase(MyAppHost.Options);      // the data sources, accounts, the door, the guard, headers, texts and files
var app = builder.Build();
app.UseBase();                           // the pipeline
app.MapBase();                           // the pages and services of the base and of the app
await app.StartBaseAsync();              // migrations, the setup code in the log while there is no account
await app.StartAsync();
```

The roles and their permissions are the one table of SEC-03: a person has one role, a page and a service name a permission, `admin` holds all of them.

## A page

A page loads, then renders (PAGE-02): all data is there before the first byte is written, and rendering awaits nothing. It calls a service, never SQL.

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

A form is a `Form` of fields (`FormControl`, `FormSelect`, `FormCheck`, ...) that posts to the same page: override `Post(PageContext, FormData)`, call the service, answer `PageResult.Redirect("/", "hint.saved")` or `PageResult.From(error)`, which shows the form again with every wrong field named (FORM-02). An error that belongs to no field ("this name is taken": `PageResult.Again(error)`) shows at the top of the first form of the page as a notice with the text `err.<code>` (else `err.failed`); a page that wants to place it itself reads `Form.Problem` and the forms write nothing of their own. A step that needs a proof (`StepUp`) leads to the confirm page and back. By default the form is empty when the person returns; a page that wants the plain text they typed back names those fields on purpose: `[Page("/hosts/new", "hosts.write", KeepOnStepUp = ["name", "note"])]`. Only named fields are kept (an allowlist, no guess by name); a password, a `NoEcho` control or a hidden field can never be named (the page fails when it is written), so a secret is typed again and the page says so before it asks. What is kept lives in the server's memory for ten minutes, for that session and that page, and is taken once; never in the address or the browser. **One press is enough (1.2):** a post that needs a proof is run again after it. When a post is refused with `stepup.needed`, the server keeps the whole post (path, query, route values and every field, a secret too, in its memory only) for that session, two minutes, once, and leads to `/confirm?...&resume=<id>`; after the proof it runs your page's `Post` again with the kept form and the answer is that post's own (its redirect and hint), so the person presses once. Nothing to do in a page. Three things to know: during the run after the proof `c.Request` shows the original path, query, route values and form (the headers and cookies are the confirm request's); a page that cannot be run again (an upload, a header only the first request had) says `ResumeOnStepUp = false` and the person presses again as before; and a `Post` that WRITES before it reaches the step-up repeats that write on the run after the proof, so put the service with the step-up first, or opt out. Cancel on the confirm page drops the kept post. When the kept post is gone (too old, the server started again) the confirm page says "press again" and links back. The person of the hub without an authenticator confirms with a new sign-in at the hub, which replaces the session, and presses again.
**Leaving for another server (1.4):** `return PageResult.RedirectOut(new Uri(authorizationUrl), "bank.example.com");` sends the person to an address the server only knew after its own call (a provider's authorization page). The hosts are written in the code of the page or service, never taken from a request. The address must be absolute, `https`, on the default port, without a user, and its host must equal a listed host exactly (case does not matter, a Unicode host and its punycode are the same; no wildcard, no subdomain, no trailing dot); an empty list or anything else is a 500 and a log line with the host and the path only, never the query or the fragment. The answer is a page that moves on by itself (`GoOn`), not a 303: a browser refuses a 303 that answers a form to another server (`form-action 'self'`). The session stays as it is; the cookie is `SameSite=Strict`, so a page that the provider sends the person back to is marked `BounceCrossSite = true`. For a fake provider in development: only when the host environment is Development, a loopback host in the list (`"localhost"`, `"127.0.0.1"` or `"::1"`) may use `http` and any port (`http://localhost:5199/authorize`); a non-loopback host never may, and in Production nothing changes.
What a post leaves the page with (read from the host): `PageResult.Redirect` leaves for another request, which loads as a visit. `PageResult.Again(error)` and `PageResult.From(error)` with fields (`ShowAgain`) render the same page object again with what was entered, and run `Load` once for it (after `Post`, never before it; a post does not load first), so a field that `Post` set stays set, and `Load` may overwrite it. `PageResult.Render()` runs **no** `Load`: the page is written as `Post` left it, so what the answer needs (a code to show once, the row just made) must be in the page's own fields, set by `Post`; nothing is kept for a later request. A page that answers a post with `Render` and reads its list in `Load` shows an empty list unless `Post` filled it.
A page works without script (PAGE-01): links lead somewhere and forms can be sent. A file `ItemPage.css` or `ItemPage.js` beside the class is linked exactly when the page is shown; a script only improves a page that already works.

**The look (Lavender crisp, 1.1).** A flat page colour (no gradient, decision 368), frosted cards with accent lines, round buttons, Inter Tight bundled in the base (nothing is asked from another server), and on a phone one floating pill with the places, the "+" (the primary link of the page's `ActionBar`) and the "⋯" (its other actions). An app changes none of it except its colour (`--accent-color` or `--accent-hue`, COLOR-01); `--font` and `--font-head` are tokens, not something to set. A row button with the check icon (`RowKind.Main`, `Ic.Check`) is a round tick left of the title on a phone, `RowKind.Done` is the same ticked, for a done row. The main button of a row of buttons is the last one, at the right.

Look at `/base/catalog` for the parts: `PageHead`, `Card`, `Table`, `Form`, `EmptyState`, `Pager`, `Badge`, `StateTag`, `Capsule`, `Tabs`, `ActionBar`, `DialogCard`, `Confirm` and more. A permission a page names must exist in the table of roles; a role the table does not know has none.

## Page templates (decision 412)

An app made by `scripts/new-app.sh` starts from the start app, and its pages are the templates: each one is a real, working page built only from catalogue components, with its service, texts (German and English), budget and walkthrough line. To make a page of a kind, copy the file, the service it calls and its texts, rename, and replace the entries by what your app keeps. Every template follows the same rules: a page calls services (PAGE-02), stays within 3 calls and 100 kB (PERF-01), works without script (PAGE-01), does not jump (SHELL-02), uses colours of the tokens only and parts rows by tint and space, not by lines (decision 387). On a wide screen a page uses the room (`columns`, a table, side-by-side cards); on a phone (375 px) it is one column.

| Kind | Copy this (start app, `samples/StartApp/`) | Built from |
|---|---|---|
| list | `Pages/Items/ItemsPage.cs` + `ItemsPage.css`, `Service/Items/ReadItems.cs` | `Table` with `Column`, `Capsule`, search form, `Pager`, `RowAction`, bulk `TableSelection`, `EmptyState`, `ActionBar`, `Deferred` numbers (`ItemCountsPart`, `LiveRegion`) |
| detail | `Pages/Items/ItemPage.cs`, `Service/Items/ReadItem.cs` | `Card`, facts list, `Attachments`, a toggle form, links to the edit and delete questions |
| form (dialog page) | `Pages/Items/ItemNewPage.cs`, `ItemEditPage.cs`, `ItemDeletePage.cs` | `DialogCard`, `Form`, `FormControl`, `FormCheck`, `Confirm`; a failed post shows every wrong field (FORM-02) |
| settings | `Pages/Items/SettingsPage.cs` | `Card`, `FormSwitch`, the base's `AppearanceCard` and `AiCard` |
| overview | `Pages/Items/OverviewPage.cs`, `Service/Items/ReadOverview.cs` | `NumberStrip`/`NumberBox` (each a link to the list it counts), `Chart` (eight weeks, two layers), `RowList` with `ListRow` and `Moment`, a link tile; `Layout("columns")`; ONE statement for the numbers and the weeks |
| wizard | `Pages/Items/ItemsImportPage.cs`, `Service/Items/CreateItems.cs`, `Data/Items/ImportLines.cs` | `FlowSteps`, `Form`, `FormControl`, `Counted`, `Notice`; every step a form post, the state in hidden fields, never trusted |
| timeline | `Pages/Items/TimelinePage.cs` | `Timeline`, `DayList`, `PeriodStepper` |
| files | the base's own `/files` page (the `Files` option of `BaseAppOptions`, decision 407) | `Files`, `FileDrop`, `Attachments` |

**The wizard's rules.** A step is a form post to the same address; step 1 posts what the person typed, step 2 (the review) is the answer to that post and carries the text in a hidden field, the choices as check boxes. Nothing from a hidden field is believed: the last step parses the text again and ONE write service checks it once more (its `Validate`, FORM-02), writes everything in ONE transaction (SVC-01, DATA-03: the owner in the statement) and has a cap on the count (here 50; a longer paste is refused with a wrong field, never cut quietly). The summary is a page of its own after a redirect (`?done=N`, only a number to show, clamped), so a reload writes nothing twice. The form token and the origin travel as with every form (SEC-04). **The overview's rules.** Numbers and chart come from one service and one statement; a number that is slow moves into a `Part` behind a `Deferred`. Its rows link to the detail, its tiles to the page that lists what they count.

## A service

One class, one operation. The framework checks the input, takes the caller, checks the permission in memory, runs a read on the request's one read connection or a write in a transaction of its own (one call, one transaction), commits and counts the call and its trips.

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

The order of a call: the caller, the permission, then the input check (`Validate`), then the step-up proof if the service declares one, then the work: a wrong input never asks for a proof. `c.Client` has the address key (`Address`, an IPv6 as its /64, for limits) and the real address (`Ip`, as `ProxyTrust` resolved it: the forwarded address only from a trusted proxy; for "this would block you out") and the host the caller names (`Host`: the Host header, lower case, no trailing dot, a port only when it is not the default of the scheme, `null` in a job; the caller chooses it, so show or compare it, never decide a right on it). A write service is told to the live listeners by the framework after its commit; an `Op.Execute` service that wrote through its own transaction calls `c.Wrote()` after the commit. `PersonRequestNotifier.Subscribe(async r => ...)` is the one hook after the request of a signed-in person (`r.UserId`, `r.Client`): it runs after the answer from a queue of the host, with its own time limit and try, with no scope of the request, so it adds no trip and can never fail or slow the request (a full queue drops the news and counts it in `Dropped`).

**Danger and tools (SVC-02, TOOL-01).** A service has a danger, one property, `Info.Danger`: a read is `None`, a write or execute is `Routine` unless it says `{ Danger = Danger.Dangerous }` (a delete, a block, a change of rights or of where traffic goes), and a service with a step-up is `Critical` by itself (declaring less stops the start). A service whose answer or work shows a secret says `Secret = true`. Every service of the areas User and Admin also carries one mark: `[Tool]` lets the owner's AI call it through the tool door, as the person it works for, with the same checks as a page (`[Tool(Main = true)]` for the about ten main ones, at most 15; every tool needs a line in `Texts/tools.en.txt`, see "The tool door" below); `[NoTool("why")]` says it never will. `check-app.sh` warns for a service with neither. A service of the area Public, Door or System, one with a step-up, one marked secret and every service of the accounts can never be a tool: `[Tool]` on one stops the start. The tool's name is the class name in snake case (`SaveItem` is `save_item`, at most 48 characters, unique in the app).

```csharp
[Tool(Main = true)]
public sealed class DeleteItem : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "items.write") { Danger = Danger.Dangerous };
```

SQL stands in the service or in a `Logic/` method it calls (DATA-01); every statement names the owner (DATA-03). A list is one bounded page by cursor (LIST-01: the server clamps the size, the next page is a link with the key of the last row). LIST-01 says nothing about counts; what it avoids is a count over all rows of a list that grows, asked on every request (its cost grows with the list). A count the page needs for a few groups (`TableGroup.Count`, a number beside a group's title) may come from one grouped count in the page's own read (`select group_id, count(*) ... group by group_id` in the same batch as the rows), not from a service call per group. Expected failures are a `Result`, not an exception (CODE-04). A page that needs several facts reads them in one service, whose statements travel as one batch.

## A component of your own

A part the base lacks or has broken is never built in the app: the base chief is told at once and the base builds it with priority (CODE-07); `Components/` holds only parts of the app's own subject. A component writes into the answer's buffer, so a row of a list is never an object:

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

No LINQ and no string building on the write path. The writer encodes every value and refuses an `on...` attribute, a `style` and an unsafe address, so a page cannot be written against SEC-02. Sizes and colours come from classes and the tokens; the colour of the app is one variable in `Assets/app.css` (COLOR-01).

## Texts

`Texts/de.txt` and `Texts/en.txt`, lines `key = value`, lower-case keys (letters, digits, dots, dashes), `#` for a comment. Both files hold exactly the same keys (the start fails and `check-app.sh` says so otherwise); German is the default. Use `h.T("key")` or the key where a component takes one; a number or a word goes in as `{name}`. A key that the base has too stops the start, naming the key and both files; take a new name, or write `#! override` on the line above the key in both files to replace the base's text on purpose. A code the server sends (`Error.Invalid("too_many", ...)`) needs `err.too_many` in both files (I18N-02).

**A third language** (decision 561): set `Languages = ["de", "en", "id"]` in the `BaseAppOptions` and add `Texts/id.txt` (it must exist, or the start stops) with only the keys you have a sure translation for; any key it lacks, and every text of the base, reads as English. Every line needs its English twin, `#! override` is checked like for de and en, and a language other than `id` needs `lang.<code>` (its own name) in the app's de and en files. The language menu, the preference, the sign-out cookie and the browser's `Accept-Language` then pick among these languages; `id` writes numbers and dates as id-ID does (the base ships those lines). The start app has a small `Texts/id.txt` as an example (it lists no `id` itself).

## Sending a notification (decision 399, SHELL-05)

Every app has the bell, the page `/notifications` and the toast; the app only says what to tell whom. Inject `Notifier` and call it AFTER the write it tells about has committed (in a page's `Post` after `c.Run` returned, in a worker when its job is done), never inside a write's transaction:

```csharp
await notifier.SendAsync(personId, new NotificationDraft("backup.late", "The backup is late", "It has not run since yesterday.", "/settings", "warn"), ct);
```

`kind` is your word for the sort (`a-z`, digits, dot, dash, underscore), the title and body are plain text in the person's language as you choose it, `link` is a path of this server or an https address, `level` is `info`, `ok`, `warn` or `danger`. Give a `Key` when the notification is a state that is told again (a disk at 90 %, then 94 %): the later one replaces the earlier. A wrong draft is an `ArgumentException` at the line that made it. For the phone's push (the next slice) register an `INotificationSink` with `AddSingleton`; the base ships none and a failing one never fails the send. The start app sends one when an entry is ticked off (`ItemDonePage`).

## Phone push (decision 403, SHELL-05)

Every notification you send with `Notifier.SendAsync` also reaches the phones of that person that switched push on, in the background and encrypted; the app writes no code for it. What the app needs:

- **The address.** The instance setting `site.address` (an https origin, set on `/settings/installation`; the install link of the hub pre-fills it). The VAPID identity of the app names it. Without it there is no push: no card, no sending, the doors answer 503.
- **The base's worker.** `BaseAppOptions.Installable` (the default) and NO `sw.js` in the app's own `wwwroot`. A worker of its own wins over the base's; then the app has no switch (a worker that does not handle `push` would show the browser's own "updated in the background" message). An app that must keep its worker adds two handlers: `push` that ALWAYS calls `registration.showNotification` with plain text from `event.data.json()` (`{v, t: title, b: body, u: path of this site, g: tag}`) and `notificationclick` that opens the link only when its origin is the worker's own; copy them from `Pwa.PagesWorker` and keep the tests of `PushTests` for them.
- **The person's choice.** On `/account` a card "Push to the phone" lists the person's devices (each can be removed, also without script) and has the switch for THIS device (script, a browser with push, on an iPhone only for the app added to the Home Screen). Nothing is asked of the app.

What a person gets is what the notification holds: a title (100 characters), a body (300) and, when `link` is a path of this server, a click that opens it; a link to another origin stays in the bell only. Write both for a lock screen (`level` `danger` wakes the phone, `warn` is normal, the rest is low). Nothing secret belongs in a notification: it passes the browser vendor's push service, encrypted, but it is shown on the lock screen. At most 60 messages per person and hour are pushed; more stay in the bell. A test of an app that sends notifications needs no push service: `PushSink` only queues, and nothing connects out while no person has a device; to see what is sent, register your own client before `AddBase` with `builder.Services.AddSingleton(new PushHttp(new HttpClient(fakeHandler)))` (as `PushTests` does).

## Messages to people through the hub (decision 404, CONTRACT-04)

When the app belongs to a hub (JulOS), it can tell people things on their phones through the hub, even when the person has the app closed. This is not the bell of `Notifier` (a person of THIS app, in this app's own list): it is a message the hub delivers to a person it knows, with the app's name in front, within its limits (20 messages an app and hour, 5 a person, quiet hours). The app writes no contract code.

1. **Say so.** `BaseAppOptions { SendsHubMessages = true }`. The connect page then has the tick "Messages to people through the centre" (the sign-in is asked for with it), and the connections page has the card with the state. Without the option there is no tick, no worker, and `QueueAsync` is refused.
2. **Queue inside the write that causes it.** Inject `HubMessages` and call it with the transaction of that write (a `SqlTx`, as in a logic method of the three layers):

   ```csharp
   await messages.QueueAsync(tx, new HubMessage("event.crash", "Web stopped", "Stopped at 03:12, exit code 137.",
       HubAudience.OfRole("admin"), href: "/stacks/web", dedupe: "crash-web-2026-12-07"), ct);
   ```

   `kind` is your fixed word (a log may say it), `title` is one line of at most 60 characters and `body` at most 200, plain text and nothing private (it goes to a lock screen). `href` is a path of THIS app (`/stacks/web`, no scheme, no `//`, no space): the hub joins it with the address it has for the app. The audience is `HubAudience.OfPerson(hubSub)` (the `sub` of the person's sign-in through the hub; for a person of the app `users.hub_sub`) or `OfRole("admin")`; the hub reaches only people who hold a role in this app. Give a `dedupe` key when the same thing can happen many times: the same key for the same audience is dropped by the hub for 30 minutes, and by the outbox while one still waits (`QueueAsync` answers false then). A wrong message throws an `ArgumentException` (check it with `message.Problem()` first when you want a message instead).
3. **That is all.** `HubMessageFlusher` sends the outbox in the background while the app is connected to the hub with the right `notify`, and waits (a day at most, 500 at most) when the hub is away or says slow down; a refusal of the hub drops the message with its code. `ReadHubMessages` (a service, the administrator's) tells the app's own settings page how many wait and the last problem. The base keeps no text of a message in a log.

## A list as an explorer: sort, panel and row menu (decision 421)

`Table.Explorer = true` is the same table as a card with a bar (`Head`: a `Toolbar` and `Chips`), dense tinted rows with no lines, a foot (`Foot`: the count and the `Pager`), and two-line rows on a phone. On top of it, each part is optional:

- **Sort:** give a column `SortKey = "title"` and the table `Sort = new TableSort(key, descending, addressWithoutSortAndAfter)`. The header is a plain link (`?sort=title&dir=asc`). Read the query with `TableSort.Parse(c.Query("sort"), c.Query("dir"), allowedKeys, defaultKey, defaultDescending)`: a key that is not declared is the default. The service must whitelist the key again and choose one of its own fixed statements; a sorted list still pages by cursor (LIST-01), so the cursor holds the sort value and the id (`Cursor.Encode(value, id)`; see `ReadItems`).
- **Panel:** `Panel = new TablePanel<R>("/items/", "/panel", static r => r.Id) { IsOpen = r => r.Id == openId }`. Write a `[Part("/items/{id:guid}/panel", permission)]` that answers a `SidePanel`, and let the page write the same panel when its address has `?panel=<id>` (`TablePanel<R>.Query`); build it in ONE function both use. With script a click on a row fetches the part and shows it beside the table, `history.replaceState` keeps the address, Esc or the close link closes it; without script the title link goes to the entry's page, and `?panel=` works by itself (a page with the panel written by the server, so PAGE-01 holds). On a phone the panel is a full sheet with a back arrow.
- **Panel, the smallest code (grouped tables too):** an app writes two things. (1) The panel's builder, a function `static SidePanel Build(Row r, string closeHref, string next)` that returns `new SidePanel(closeHref, parts) { Title = r.Name, Foot = buttons }`. (2) A part that calls it, `[Part("/routes/{id:guid}/panel", permission)] sealed class RoutePanelPart : Part { Load: read the row with its service (the owner is in the SQL); Define() => Build(row, "/routes", "/routes?panel=" + id) }`, and on the page `Panel = new TablePanel<R>("/routes/", "/panel", static r => r.Id) { IsOpen = r => r.Id == openId }`, with `openId` read from `c.Query(TablePanel<R>.Query)` (the page then writes `Build(...)` itself: that is the way without script). A table with row groups (`TableGroups`) works the same: every row of every group carries the address. A row that has no panel (a placeholder row of a group, a node that is no entry) says so with `Has = static r => r.Route is not null`: it gets no address and a click follows its link (decision 432).
- **Row menu:** `RowMenu = new TableMenu<R>(static r => r.Id, MenuItem.Link("common.edit", "/items/" + TableMenu<R>.IdMark + "/edit", Ic.Edit), ...)`. The menu is written ONCE as a template (a menu per row would be most of the page's bytes, PERF-04); script copies it into every row with the row's id, shows the "⋯" there and opens it at the pointer on a right click, a long press or the menu key. `TableMenu<R>.HereMark` stands where a form's `next` belongs. Without script the row's page has the same actions. **Row actions in fixed places (UI-19):** write every action of `Actions` in the same order in every row and a `RowAction.Gap(ref h)` where a row lacks one, so the same icon stands exactly above the same icon; a group head writes its `Actions` at the places of the rows' same actions (a Gap before them). When every action is visible set `Button = false` on the `TableMenu`: no "⋯" is drawn, the right click, long press and menu key still open the row's menu.
- **Selection in the page's pill:** with `Selection = sel` on the table, give the page's pill the same selection, `new ActionBar(...) { Pill = true, SelectionForm = sel.FormId, SelectionActions = sel.PillActions() }`: ticked rows turn the pill into "N selected, actions, clear" and the table shows no bar of its own (a page without such a pill keeps the table's bar; without script the bulk buttons stay in the form, PAGE-01). Escape clears the ticked rows of an explorer table also when it is not in the "Select" mode and when the pill, not the bar, shows the choice (decision 559); an open menu, dropdown or dialog takes the key first.
- **Columns:** `Key = "items"` keeps the widths the person gave the columns in the browser (a grip on the header, by script); without script the widths are fixed by the stylesheet.

```csharp
page.Add(new Table<ItemRow>(rows, Columns, "items.empty") { Explorer = true, Key = "items", Head = bar, Foot = foot,
    Sort = new TableSort(sort.Key, sort.Descending, "/"), Panel = new TablePanel<ItemRow>("/items/", "/panel", static r => r.Id),
    RowMenu = menu, Selection = bulk });
```

## A part that arrives late

What a page cannot afford in its own request (a count, a slow query) is a `Part`, a component of its own address, and the page holds its room with `Deferred` of a fixed height:

```csharp
[Part("/items/counts", "items.read")]
public sealed class ItemCountsPart(CountItems count) : Part { /* Load calls the service, Define returns the component */ }

page.Add(new Deferred("/items/counts", 40, 40));      // 40 px for one row of numbers (B2 draws them as text, a label over a value), on a wide screen and on a phone: a multiple of 40
```

The part is asked after the page, counted as its own request, and has 100 ms. Without script its place is a plain link to the part's address (PAGE-01). The page never jumps when it arrives (SHELL-02).

## Post and swap, the bottom sheet and the add bar (decisions 731, 732)

**A form that posts in the background (decision 731).** Name the parts of the page the answer changes, mark them, and say it on the form; without script it is the plain post that leads back (PAGE-01):

```csharp
new SwapPart("today-groups", groups)                                   // data-swap="today-groups", written by the server, the same on every load
new Form("/today/add", field, button) { SwapParts = ["today-groups", "today-side"] }
new TickButton(action, done, "tick.label") { SwapParts = ["today-groups", "today-side"] }   // or TickButton.Write(ref h, ..., swapParts: names) in a list
```

With script the form posts the same body (the token field stays, SEC-04), the redirect is followed, each named part the answer and the page both carry is replaced, the scroll place and the focus stay, the answer's toast is shown (its Undo swaps too) and said in a polite live region, and the menu's counts (`.nav-badge`) are taken over. A fault before the post is sent: the form is sent as it is; after it (the request was made, a rejected fetch or an answer without the parts): the current page is opened with a get, never a second post. A page answer of any status is swapped (field errors of a 4xx page show in their part). An element you write yourself takes the name with `Swap.PartAttr`. Names are `a-z 0-9 . _ -`, at most 40 characters, at most 20 per form. If the post moves the focused control to another place of the part, the script finds it by the same `id`, else by `data-swap-focus` (optional, `TickButton.SwapFocus = itemId`), else by a submit with the same form action, else the part keeps the focus.

**A sheet over its page (decision 732).** `new BottomSheet("quick-add", "up.add", content)` writes a hidden sheet; any link to `#quick-add` opens it (`BottomSheet.Opener(id)`), by `:target`, so it works without script; the scrim and the close button are links to `#`. A phone gets a card rising from the bottom over the pill, from 600 px a centred card. `new AddBar("quick-add", "up.add")` is the add bar of a phone: a wide link with the round plus, fixed above the pill (a plain bar on a wide window); write it and the sheet side by side. A BottomSheet stands outside the swapped parts (a sheet inside one would be replaced while open); a swap form inside the sheet closes it before its parts are swapped.

**How Todo switches.** `TickInPlace` (component and `TickInPlace.js`) goes: the lists carry `SwapPart` names (the old selectors `.today-groups`, `.today-side`, `.day-line`, `.table-bar-head`, `.explorer-main`, `b-table` become names) and the tick forms, the toast's Undo and the add forms say `SwapParts`; nothing else posts by script. `AddBar` and the `.quick-sheet`, `.qa-scrim`, `.qa-card`, `.add-bar` rules of `app.css` go: Todo writes `new AddBar("quick-add", "up.add")` and `new BottomSheet("quick-add", "up.add", quickForm)`; the base uses the same class names, so only Todo's own `.qa-input`, `.qa-mirror`, `.qa-chips` stay in `app.css`, and `QuickAdd.js` stays Todo's own domain logic (it marks the words of the line). The base's sheet has a head with a title and a close button, and a body of the kit's padding.

## Budgets

Every page has four: service calls, trips to the database, HTML size, and server time.

| Budget | Default | Guarded by |
|---|---|---|
| Service calls | 3 | `PageBudgetTests`, in CI |
| Trips to the database | 3 (the session with the shell, two for the page) | `PageBudgetTests`, in CI |
| HTML, uncompressed | 100 kB | `PageBudgetTests`, in CI |
| Server time, warm | 30 ms (a part 100 ms) | the walkthrough of `check.sh`: named, never a gate |

**Every connection is counted.** `X-Base-Counts` ends with `conns=` (every connection the request took from a pool) and `fconns=` (those the framework did not open: a service declared `Execute` that opens its own, for example one that wraps an old store while the app moves from 0.x). Their statements and trips are in `trips=` and `statements=`. `Execute` is for work outside the database (a password hash, a call to the hub or the AI); if the service reaches the database, make it a `Read` or a `Write`, or declare the page's `[Budget]` with the reason as a comment (`X-Base-Budget` then says `declared=1`). A page with `fconns` above 0 and no declared budget is red in `PageBudgetTests`. The renewal of the session (every 10 minutes of use) shows as `rtrips=` and is not part of the budget. Work outside a request (start, background jobs) is not counted.

A page that really needs more declares it, with the reason as a comment: `[Budget(Calls = 5, Trips = 4)]` on the class. `tests/MyApp.Tests/PageBudgetTests.cs` asks every page with a fixed address as an administrator with 10 000 made-up rows behind it (`budget-seed.sql`: put the rows of each new list there) and compares the counts in its answer headers (`X-Base-Counts`, `X-Base-Budget`) with its budget. Counts are the gate, time is the measure: a count is the same on every machine, milliseconds on a shared machine are not.
`scripts/measure.sh` in the base repository prints the table of times and counts of a release build.

**The page size of a list against the 100 kB.** `PageRequest.DefaultLimit` is 50 rows and `MaxLimit` 200; whether 50 rows fit depends on what a row writes. A plain row of a table costs well under 1 kB, a row with a form of its own (a switch, a tick, a take-back button) about 2.5 kB (the pilot app's measure), so 50 such rows are over the budget and a limit of 30 is the answer, not a larger `[Budget(Kb = ...)]`. Do not guess, measure with the budget test you have: `PageBudgetTests` reads `bytes=` from `X-Base-Counts` of the page with the 10 000 seeded rows, which is the first page of the list. Run it with the page's limit at 10 and again at the limit you want (print `bytes` or assert it in a throwaway line); the difference divided by the difference of rows is the cost of a row, the rest is the frame. Take the largest limit with the frame and the rows under 100 000 bytes with some air (a longer title, a name with more letters), set it in the page's query (`new ItemsQuery(after, 30, ...)`) and let the test hold it. A row that costs more than 3 kB is better as a shorter row with a link to its page.

## Keep an app up to date

```bash
scripts/check-app.sh ../notes
```

shows whether the app's copy of the base was edited there, how far it is behind the newest release of the base (loudly from three missed releases on), and the rules it can check from the files: no build step for the browser, no inline style or script, Texts complete in both languages, every error code with a text, the four calls, the time from a `TimeProvider`, Compose and Dockerfile, README, the layers (SVC-01: `Data/`, `Service/` and `Pages/`, and `Logic/` as soon as a rule needs more than one statement) and no SQL in a page (PAGE-02). All of these are findings, except the layout inside the project (topic folders, `Integrations/`, `Workers/`), which is a warning until base 1.2; `base/tools/check.sh` also demands that the app has its `PageBudgetTests` (PERF-02).

```bash
scripts/sync-base.sh ../notes
```

renews the copy from the newest stable release (a tag `vX.Y.Z`) of the app's own major version, never from what is still being built on `main`, and never into another layout: an app of 0.x is refused with a hint. `--pre` also takes pre-release tags, `--head` the working tree as it is (to try something unreleased; sync again after the release). Read [CHANGELOG.md](../CHANGELOG.md) first; then build and look at the app.

```bash
scripts/migrate-1.0.sh ../old-app
```

moves an app of 0.x to 1.0 on a branch `migrate-1.0` of its repository (a clean tree is required; it never commits). It renews `base/`, rewrites the project references and the solution, makes the folders, turns `i18n/de.js` and `en.js` into `Texts/de.txt` and `en.txt`, and writes `docs/migration-1.0.md`: a service stub for every mapped endpoint, a page stub for every page of the router, every own colour, inline size and script trick, and what `check-app.sh` finds. The rest is hand work, in the order the report gives. The database does not change, so the old version can start again from the old branch.

## Check an app before a push

```bash
base/tools/check.sh
```

run inside an app, is the one check before every push: the build, the file rules above, the app's tests (the page budgets among them) and a walkthrough in a browser. Every step answers in one line, the last line is `check: green` or `check: red (...)`. The walkthrough (`base/tools/walkthrough.sh`, also on its own) starts a throwaway instance of the app, opens every place of the menu at 375, 820 and 1440 px, with script and without, and reports a page wider than its window, a table that scrolls the page, layout that jumps while loading, console errors and failed requests. It reads the server time of every page (the median of ten warm requests) and prints one table with the calls, trips and size; a page over its budget in calls, trips or size is red, a page over 30 ms is named and not red. Its pictures go to `~/.local/share/base-walkthrough/`. It needs Docker and a Chromium on the machine, and is skipped with a note where they are missing. Rows for it are in `scripts/walkthrough-seed.sql` (the ids in it are the app's own: two branches of one app that both seed rows with the same made-up ids meet in one merge, so a branch that adds rows uses ids of its own, for example a new block of the same shape), deeper pages in `scripts/walkthrough-pages.txt`; `dev/screenshots.sh` makes the README's pictures from the same rows.

In an app the walkthrough goes to the page a person lands on, `/` unless `scripts/walkthrough-pages.txt` says `@start /routes`; the behaviour of the colour swatches looks for the appearance card among the pages it walked under `/settings` (an own settings page of the menu, or the base's `/settings/appearance` when the pages file lists it) and, when none holds it, is skipped with a named line in the summary; the layout shift of a page is a fault above 0.05 (SHELL-02), measured with script on; every app gets the general passes (sizes, light and dark, script on and off, layout shift, console, failed requests, budgets, time). The behaviours of the start app's own pages (rows with choosing, the head over a long list, a deferred part that fails) run in the base repository only, or in an app whose pages file says `@behaviours`. The tests of an app start it with `AppKit.StartAsync()`; `AppKit.StartAsync(background: false)` leaves out the hosted services the app lists in `BackgroundWork` (a scheduler, an importer), and `AppKit.Database()` is the one way to the test database (`BASE_TEST_DB`).

## Installable: manifest, icons, offline

An app is a PWA without writing a file: the base serves `/manifest.webmanifest`, the icons and `/sw.js`, all made from the one `BaseAppOptions` of the app's definition.

- **Manifest:** name, short name (the name, or its first word when it is longer than 12 characters), the description (German when given), start path, `standalone`, the page colour of the app as theme and splash colour (from the accent).
- **Icons:** `/icon.svg` and `/icon-maskable.svg` draw the app's `Icon` (a name of the base's icon file, `Base.Ui/Icons/icons.svg`) on its accent colour; PNGs for 192, 512, maskable 512 and the `apple-touch-icon` (180) are drawn by the base itself from the same shapes (no image library). The colour is `AccentColor = "#rrggbb"` when the app names a colour (the same as `--accent-color`, `check-app.sh` compares), else its `AccentHue`.
- **More icons (2.0.1):** the icon file also has `image`, `video`, `music`, `archive`, `share`, `link`, `calendar` and, for mail and documents, `reply`, `reply-all`, `forward`, `send`, `paperclip` and `draft` (`Ic.Reply` and so on); the catalogue shows every one in both packs.
- **Offline shell:** `/sw.js` keeps only the static shell (SEC-08): the files under the build id, the manifest, the icons and the page without a network; a file the app brings itself in its `wwwroot` is served as it is. Never a page or an answer that needs a session; `Installable = false` leaves the worker out. The cache is named after the app, its version and the version of the base, and old caches go when the new worker takes over.
- **In the page:** the page of a signed-in person loads one small module that registers the worker; it shows a quiet "Offline" line when there is no connection. A new version needs no click (decision 742): pages are never kept and the files are under the build id, so the next page load is the new version; a new worker takes over by itself and nothing reloads the page the person is on.
- **An app's own file wins:** a `manifest.webmanifest`, `icon.svg`, PNG or `sw.js` in its `wwwroot` is served instead of the base's (the base maps no endpoint for it), so an app with its own artwork keeps it; for the installed app it brings the PNGs too, since the base cannot draw them from an SVG. An old `sw.js` that calls `skipWaiting()` keeps working, but gets no "new version" offer.
- Not checked by a browser in the base's tests: installing itself (it needs a real device or Chrome's tools); `PwaTests` check what is served, the icons' pixels and the worker's text.

## Your own icons in the one icon file (2.0.1)

An app that needs a symbol the base lacks (its own mark, a thing of its trade) adds it to the one icon file; it never draws one with CSS or ships a second sprite (KIT-01, decision 677).

- **Where:** `Assets/icons.app.svg` beside `app.css` (embedded as `assets/icons.app.svg` like the app's other assets): `<svg xmlns="http://www.w3.org/2000/svg">` with `<symbol id="name" viewBox="0 0 24 24">` and `<symbol id="name-filled" viewBox="0 0 24 24">`, both packs for every name. At start the base merges the file into the served `icons.svg` (the build id changes with it) and never serves it alone.
- **How to draw:** a 24 grid, lines with the stroke the pack gives (2, round caps and joins; the page's CSS sets them, so draw no stroke width), `fill="none"` or `var(--icon-area,none)` for an area, `currentColor` for a dot; no colour of your own. The filled pack fills the areas (copy the `defs`, `clipPath`, `mask` pattern of the base's `-filled` symbols if a line must cut a gap).
- **What is allowed:** path, circle, ellipse, rect, line, polyline, polygon, g, defs, clipPath, mask, with the attributes `d cx cy r rx ry x y x1 y1 x2 y2 width height points class`, `id` (only in `defs`), `maskUnits`, `fill`, `stroke`, `mask` and `clip-path` (only the `url(#id)` of the same symbol's defs). A name of the base, a missing `-filled`, another viewBox, script, style, href, `on*`, entities or another `url(` stops the start with the symbol's name in the message (the file is served as same-origin SVG, SEC-02).
- **Use:** `new Icon("name")`, `AppInfo.Icon = "name"`, a menu place's icon and the desk glyph take it like a base name; `IconSprite.Require` checks it.
- **Finanzen's switch:** draw its logo from `Assets/fullworth-logo.svg` as `fullworth` and `fullworth-filled` in `Assets/icons.app.svg` (lines, no fill colour); set `Icon = "fullworth"` in `FinanzenHost`; delete lines 9 to 12 of its `app.css` (the mask over `.btile`) and `fullworth-logo.svg`; replace its decision 110.

## A token interface next to the session

An app that serves a device or another app (a bearer key, no cookie, no `Origin`, paths with ids such as `/api/v1/assets/{id}`) declares a door in `BaseAppOptions.Doors`: `new ApiDoor("/api/v1", ctx => CheckKey(ctx), maxBodyBytes: 1 << 20)`. The check is required. Under a door the base asks for no `X-Base` header, never reads the session cookie and sets no identity; it only limits the body and answers 401 when the check says no. Everything else of `UseBase` stays. The base's own paths cannot be a door (SEC-07).

**A door that speaks the app's own shape** (1.2): the body of the door's refusals is base's `{"error": code, "message": ...}` unless the door has a writer: `new ApiDoor("/api/ai/v1", CheckKey, 1 << 20) { Refuse = (ctx, error) => { ctx.Response.ContentType = "application/json"; return ctx.Response.WriteAsync(Json(new { error = new { code = error.Code, message = error.Message } })); } }`. The guard (401, 413) and every `[ServiceEndpoint]` of the area Door (the input, an error result) use it; you write the content type and the body, the status stays the guard's (`error.Status`). A writer that throws is answered in base's shape.

**Stream an answer** (1.2): a service that makes its answer piece by piece (a chat answer) returns an `EventStream<T>` and is declared with `Stream = true`:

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

The guard, the input check and `Run` come before the first byte, so a refusal is a status (and the door's shape); once the first event went out the status is 200 and a failure is `event: error` (an `EventStreamException` tells its code, any other exception tells `stream.failed` and is logged). `event: done` with the number of items ends the stream. `RequestAborted` is `c.Ct`: the client leaving cancels the enumeration, so pass it on to the outside server. A stream holds no connection and no transaction (it must be `Op.Execute`); the heartbeat (every 15 s), `no-store`, `X-Accel-Buffering: no` and no compression are the host's. Items of type `SseEvent(name, data)` are written as they are, so an app can speak the events of its own contract; `new EventStream<T>(items) { ErrorData = e => ..., SendDone = false }` shapes the error event and leaves `done` out. The counts of a stream go to the log (decision 343), not to `X-Base-Counts`.

**Limits of a stream (1.2).** `[ServiceEndpoint("POST", "/api/v1/chat", Stream = true, MaxOpen = 4, MaxSeconds = 600)]`: a caller (the person for a session endpoint; the key for a door, named by `ApiDoor.Key`, which a door with a stream MUST set: the id of the key its check accepted, never the key) may have `MaxOpen` streams of this endpoint open; the next is `429` in the door's shape before any byte. A stream ends after `MaxSeconds` with `event: error` and the code `stream.too_long`; the client opens it again. A person's stream also ends with `stream.session_ended` when the session ended or the role changed (looked at every heartbeat). Set both on the attribute; a long chat sets `MaxSeconds` higher, a monitor lower.

A page that takes a large body (a form with a file) declares it on the class: `[Page("/files", "files.write", MaxBody = 5 << 20)]` (SEC-04; the default is 64 KiB, the door's pages 4 KiB). The 0.x endpoint attribute `WithMaxBody` and `LargeBodyPaths` are gone with the JSON endpoints.

An app that already owns a table called `schema_migrations` sets `MigrationTable` to another name (DATA-04).

**Restoring a dump of an older version (2.0.1).** An app that restores a dump must not migrate the empty target to the newest schema and then copy the old rows in: the data steps (`update ...`) of the newer scripts would never see those rows. Take one connection and one transaction and call, on the app's `Migrator`: `RunUpToAsync(conn, tx, dumpIds)` with the ids of the dump's own migrations table (it applies only those scripts; an id this version does not know is a dump of a newer version and refuses with `InvalidOperationException` before anything runs); copy the rows (not the migrations table: the migrator writes it); then `RunRemainingAsync(conn, tx)`, which applies the newer scripts on the restored rows; then commit. A failure anywhere rolls the whole restore back. Both calls hold the migrator's advisory lock until the transaction ends, so a normal start waits for the restore and the other way round. `RunAsync()` stays the normal start. Pass the dump's migrations table as id to checksum; a newer id or another checksum is refused. Drop the target's schema (and its migrations table) in the same transaction first: a target that already holds a script the dump lacks is refused, because its rows would skip that script's data step.

## Access tokens for the tool door (1.3)

A person's key to the tool door (see the next section) is an access token. Nothing to wire: every app that shows the settings pages (`BasePageSet.Settings`) has `/settings/access-tokens` in the person menu of every signed-in person, who sees their own tokens there and can take them back (also without `base.settings`); making a token needs `base.settings`, and an administrator may make one for another person, anyone else only for themself. The token is shown once and only its SHA-256 is stored.

What a service or an app author needs to know:

- **`Caller.Via`** says how a caller came: `Browser` (every session, the default), `Token`, `Hub`, `Rule`. **A service never asks** (`if (c.Caller.Via == ...)` is the wrong place): the framework decides from the way in, the service's danger (`ServiceInfo.Danger`) and the approval. A token caller is exactly one person with that person's role, and every statement of a service names the owner (`where user_id = $1` with `c.UserId`, DATA-03), so one person's token never reaches another's rows.
- **A step-up never passes a token** (`Caller.ConfirmedAt` is empty): a service with `StepUp` can never be run with a token, and is never a tool (TOOL-04).
- **To use the reader yourself** (an own door; the tool door already uses it): `TokenCallerReader` is registered as itself. `ReadBearerAsync(sql, header, ClientAddress.Key(ip), ct)` gives `Accepted` (with the caller), `Refused` (401), `Locked` (429, `WaitSeconds`) or `NoCredentials`. It is NOT the app's `ICallerReader`: a page never reads a bearer header, and the session cookie is never read on a door (SEC-07).
- **A token of a person who is blocked, deleted, or not set up yet is refused**; a changed role applies at once; a token past its date or taken back is refused.

## The tool door: a model uses your app as one person (1.3)

Every app has `POST /api/mcp/v1`. A model (Claude Code, any client that speaks MCP over HTTP) calls the services you marked `[Tool]`, as exactly one person, with that person's rights: the person makes an access token on `/settings/access-tokens` and gives it to the client as `Authorization: Bearer <token>`. Nothing to wire. The door never reads the session cookie, a token never opens a page, and a person's token never reaches another person's rows as long as every statement of your services names the owner (DATA-03).

**What you write for each tool:**

1. Mark the service (TOOL-01): `[Tool(Main = true)]` for the about ten tools a model should see first (at most 15), `[Tool]` for the rest, `[NoTool("why")]` for what must never be one.
2. Describe it in `Texts/tools.en.txt` of your project: one line `key = text` per tool, where the key is the name of the tool (the class name in snake case: `SaveItem` is `save_item`). English only, written for a model: what the tool does and when to use it, in one or two sentences. One line `tool.argument = text` per argument says what it means (`read_items.after = The "next" of the previous page`); the argument is a member of the input record in the spelling of the JSON (`openOnly`). The start stops when a `[Tool]` has no line, when a line names a tool or an argument that does not exist, and when a text is empty or longer than 1000 characters.
3. Make sure the file is embedded with `WithCulture="false"` (the start app's `.csproj` has it; without it MSBuild takes `.en` for a language and leaves the file out, and the start says so): `<EmbeddedResource Include="Texts\*.txt" LogicalName="texts/%(Filename)%(Extension)" WithCulture="false" />`.

```text
# Texts/tools.en.txt
create_item = Adds a new entry to the person's list and returns its id. This changes data.
create_item.title = The title of the entry, required.
read_items = Lists the person's entries, newest first, one page at a time.
read_items.after = The "next" value of the previous page. Leave it out for the first page.
```

**What the model sees** is made once at start from your input record: the JSON schema (the names the JSON door reads; a constructor parameter of a record that has no default and is not nullable is required; `Guid`, dates, numbers, lists, nested records and dictionaries are mapped; an enum is a number unless its type carries `JsonStringEnumConverter`, because that is how the JSON door reads it). A service whose input is a single value takes it as one named field (`id` for a `Guid`, `values` for a list, else `value`); a service that takes `None` takes no field. So write inputs a model can fill in: optional members with defaults (`int Limit = 50`, `string? After = null`), not a required cursor that only a page knows how to make. A list that pages should answer with `Page<T>` (its `next` is what the model passes back).

**A tool whose answer is only for the moment (mail, the AI):** set `Transient = true` in its `ServiceInfo`. The list entry and every result of the tool then carry `"_meta": {"transient": true}`, so a client keeps only the name, the state and a short line in the conversation (TOOL-01).

**Which tools a person sees:** `tools/list` shows the main tools the person's role holds the permission for; `{"all": true}` shows every tool they may use (in pages of 50 by name, `nextCursor`). A token that only reads sees only reads.

**What runs:** a read runs through the same path as a page (the caller, the permission, the check of the input, the service), as the person of the token. A write goes first through the gate of TOOL-03 (below): it runs only when the person freed that tool, or (later, with the hub's statement) approved this call with these values; otherwise it is refused with `approval_needed` (nothing is written, not even a transaction opened), and a token that only reads always says `read_only`. A wrong shape of arguments is a tool error `invalid_arguments` (with the missing names), never a 500.

## Tools for a model that works through the hub: the connect key and the statement (1.3, SEC-07)

An app that is run together with the hub (JulOS) can be used by the hub's `ai` app: the person asks a model, the model calls your tools, and each call runs as that one person. Two things prove it: the **connect key** (the `ai` app connected to your app with the scope `tools`, visible and revocable on `/settings/connected-apps`) proves WHICH app asks, and a short **statement the hub signed** (a JWT of the type `tool+jwt`, valid for a minute, sent in the header `X-Hub-Statement`) names the person, the tool, the fingerprint of the arguments and how the call claims its right (`read`, `approved`, `freed` or `chat`). Your app checks both; you write nothing for it.

**What you do:** list the scope in the options, once: `Connect = new ConnectOptions { Scopes = [ConnectScope.Tools] }` (it also switches on `/connect` and the list of connected apps). The person (an administrator) then connects the `ai` app on its page, and the consent page shows its id at the hub (the `client_id` it gave). The hub must be connected and switched on (Settings, Connections): its keys and its address are what the statement is checked against. Behind a proxy the public address of your app must be the one the hub knows it by (the statement's `aud`).

**What is checked, in this order:** the key (scope `tools`); the type and the signature against the hub's keys (a new key of the hub is found by its `kid`, read again at most once a minute); `iss` (the hub), `aud` (your app's own origin exactly as it was when the app connected, which the app kept, never the `Host` of the request; an app connected before 1.3 must connect again), `exp` and `iat` (a minute, 30 seconds of skew); `azp` (the id the connected app gave at connect, so a statement made for another caller is no use with this key); then, with the request, the tool and the arguments (`base64url(SHA-256(RFC 8785 JCS))`, so a model cannot change a value after the person approved it), the `jti` (a statement is used once: in memory until it cannot pass, and for a write also in the database, in the write's own transaction, so a restart cannot make it write twice), the person (the hub's `sub`; no account is `not_found`), and the mode at the gate of TOOL-03: `approved` runs a routine write for exactly the approved values, and a dangerous one too (the person's press is the confirmation, no second factor; decision 610), `freed` only what the person freed in your app, `chat` (the person's "yes for this chat": the statement names the chat, your app's id and the end, at most 24 hours; decision 394) a read and a routine write but never a dangerous tool, `read` only a read, a critical tool never. A chat statement whose chat, app or end is wrong is refused with the word `chat_invalid`, `chat_app` or `chat_end`. Anything wrong is 401 `invalid_statement` with the word of the check in `data.reason`. A connect key without the statement is refused, and an access token with the header is refused.

**What is written down:** the same line as for a token, with `via=hub`, the client's name and id (`client=`, `cli=`) and the `mode` (in the mode `chat` also `chat=<id>`); never a value.

**For a person without the hub:** nothing changes, an access token still works (the section above).

## Writes through the tool door: freed tools, undo and preview (1.3, TOOL-03)

**By default every write asks first.** A person decides, tool by tool, on `/settings/ai-tools` (in the person menu of every signed-in person, nothing to wire): the tool stays "ask first", is **free** (it runs when an AI calls it) or "**do it, tell me, let me undo**". Freeing asks the person to confirm who they are; going back to asking does not. A dangerous tool shows as "always asks" and can never be freed; a critical one never runs through the door (and `[Tool]` on one stops the start). What an AI did is on `/settings/ai-activity` ("what my AI did"), with an Undo button for a call that ran in the mode "do it and tell".

**What you write for each write tool:**

1. **Its words for the person:** `aitool.<tool>.title` and `aitool.<tool>.text` in `Texts/de.txt` and `Texts/en.txt` of your project (a short name and one sentence, `aitool.create_item.title = Add an entry`). The page "AI tools" shows them; the start stops for a write tool that lacks one, in either language. (Reads, critical tools and the undo of another tool are not on that page.)
2. **Which tools you offer as freeable:** the routine ones whose result a person can see and take back easily (add an entry, tick one off, rename one). Leave `Danger.Dangerous` on what deletes, hands out rights, sends something outside or cannot be taken back; such a tool always asks.
3. **An undo, for the tools where one is simple** (`Undo = typeof(UndoItemDone)` in the `ServiceInfo`): this is what makes "do it and tell me" possible. The contract, checked at start: the undo is a service marked `[Tool]` that changes something and takes ONE `Guid`. That id is what the history keeps for the call (TOOL-05): the `Id` the tool's answer names (a tool that answers with a `Guid`, or a record with a `Guid` `Id`), else the `Id` it was given. The undo works from that id alone, as the person, and must be safe: a tool that would change nothing says so with an error (`item.unchanged`), never "ok", so the undo can never flip something the tool left as it was. A tool that names an undo is routine.
4. **A preview, for a tool that is dangerous or hard to judge from its arguments** (`Preview = typeof(PreviewDeleteItem)`): a read with the SAME input type as the tool that says what it would do with exactly these arguments (the title of the entry that would go). When the door refuses the write for lack of an approval, the refusal carries the preview's answer, so a client can show it before the person approves. The preview is a read of the person's own rows like any other service (DATA-03); mark it `[NoTool("...")]`.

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

**Why the history may hold an id:** TOOL-05 says no value and no answer. An id the app made (the id of an entry it created) or an id the call was given (a `Guid`, written in one form, never any other text) is neither: it says WHICH thing, not what it holds. It lets the person find it again and lets the undo work without storing what was changed (decision 350).

**The fingerprint of the approved values (for the hub's statement, see the section above):** `base64url(SHA-256(JCS(arguments)))`, JCS being the canonical JSON of RFC 8785 (`ToolArgs.Fingerprint`). A write with the mode "approved" runs only when the statement's fingerprint equals the one of the arguments the door was given.

`ToolArgs.Fingerprint(JsonElement)` is public (decision 578): a hub that writes statements calls it instead of copying the canonical form; input RFC 8785 forbids throws a `FormatException` with the reason.

**What leaves the app:** the service's answer as JSON text, cut at 32000 characters and cleaned: anything shaped like a key, a token or a password is replaced by `[removed]` (a member named `password`, `secret`, `credential`, `authorization`, or ending in `token`, `key` or `cookie`; a text that looks like a random secret; the cursor under `next` or `cursor` stays), and a second line of the answer says what was removed or cut. This is a net: a service that shows a secret is marked `Secret = true` and is never a tool (TOOL-04). Name your own members so that a name that holds a secret says so, and a cursor `next`.

**What is written down:** one line per call in the history of the person (`tool.call` for a call that ran, `tool.call.refused` for one that did not: the way in, the name of the token, the tool, the result code and, for a write that ran, how it ran and the id of what it made or changed; never a value or an answer, TOOL-05; a write's line is written in the write's own transaction), at most the newest 500 and 200 such lines of each person. **The arguments are checked first:** a name used twice in one object (also in another case), a name the tool does not take, and a number a double does not hold exactly (an integer above 2^53, a decimal of more than 15 digits: send it as a text) are refused with `invalid_arguments` before anything runs. **Limits:** 60 requests a minute per token (`BaseAppOptions.Tools = new ToolDoorOptions(CallsPerMinute: 120)` changes it, as do `MaxAnswerChars`, `MaxBodyBytes` and `ListPage`), ten wrong tokens from one address and the address waits (a right token never does).

**What breaks:** an app that already maps `/api/mcp/v1` itself (the `ai` app does) must move its own door; the path is the base's now and the start stops when an own door or an endpoint of the app lies on it.

Protocol: JSON-RPC 2.0 over HTTP, stateless, no stream, written by hand: `initialize` (answers the version the client asks for out of `2025-06-18`, `2025-03-26`, `2024-11-05`, else the newest), `notifications/initialized` (202), `ping`, `tools/list`, `tools/call`. A batch is refused with 400, any other method is the JSON-RPC error `-32601` on a 200, a failed tool call is a result with `isError`. The tool's own `readOnlyHint` and `destructiveHint` come from its operation and its danger.

## AI changes: before and after, the archive, the notice (1.4, TOOL-06)

**An AI may change anything the person may; the base records it, keeps what it deletes and tells the administrators once.** Nothing to wire for a tool that only creates or changes data: it gets a plain row on the page "what my AI did". What an app adds, to make that page useful:

1. **Tell what you changed.** In a write tool, after the change: `c.Changed("update", "item", id.ToString("D"), before, after)` (`before` and `after` are `JsonNode`s with the fields a person needs to see; null before a create). `c.Recording` is true only for a call through the tool door, so build the sides only then (`c.Recording ? Shown(...) : null`); a page's own call records nothing and costs nothing. Secrets are taken out of both sides as the answer of a tool is cleaned, and a side over 16000 characters is replaced by a note. The words on the page come from `aiact.entity.<entity>` in your texts (a thing's name, "Entry"); a kind has `aiact.kind.create`, `update`, `delete` from the base.
2. **Archive what you delete.** A delete tool calls `c.Archive("item", id.ToString("D"), rowAsJson)` in the same transaction (the row may come from `delete ... returning`) and names its restore: `new(Op.Write, "items.write") { Danger = Danger.Dangerous, Restore = typeof(RestoreItem) }`. The base keeps the row exactly as given and records the change `delete` itself, so do not also call `Changed`. The restore is a service `Service<AiArchived, None>` marked `[NoTool("...")]` that writes the row back FOR THE CALLER (`c.UserId`): `AiArchived` has the entity, the id and the row as JSON text. It answers with an error when it cannot (a row with that id exists again). The start checks the shape; at the call, a tool that names a restore and archives nothing, or archives without naming one, is refused and rolled back, and so is a row over 262144 characters or a person whose archive holds 2000 rows. A page's call gets `false` from `Archive`: delete as you did.
3. **Words:** `err.<code>` for the errors of your restore (the person may meet them), and `aiact.entity.<entity>`.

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

**What the person sees and does:** `/settings/ai-activity` lists the changes (and the calls); a change opens a dialog with the values before and after, **Undo** (for a call that was done and told) and **Restore** (for a deleted row). Both are normal posts with the person's own session, once, for their own rows; the restore runs your restore service as them. **Keep time:** the instance setting `ai.keepDays` (default 90, 7 to 365): the archive and the changes older than that are purged by a hosted job; a person keeps at most 500 changes and 2000 archived rows.

**The notice:** at most one per person and 15 minutes, only when something changed, "The AI made N changes" / "Die KI hat N Änderungen gemacht" with the link `/settings/ai-activity`, for the administrators, through `IAiChangeNotifier` (`AiChangeNotice`: the person, the count, the start, the link, the names of the administrators, both texts). The default writes a line to the person's history. To send it elsewhere register your own `IAiChangeNotifier` (it replaces the default; one that throws is tried again next minute). **What breaks:** a delete tool's preview text said "for good"; the start app's now says that a copy is kept. A `ToolWriteFrame` and `WriteHooks` carry a journal; `AuditStore.AddToolCallAsync(tx, ...)` now returns the number of the line.

## Connecting to an address a person names (decisions 575 to 577, SEC-09)

Whenever the server connects to an address a person types or a hub names (a Paperless address, a runner on the LAN, a mail server), use `Base.Web.Net.Outbound`; do not check addresses yourself. Check the typed text when it is saved, and let the connection judge what the name resolves to when it is used:

```csharp
var rules = new OutboundRules(AllowPrivate: true, AllowLiterals: true, AllowLocalNames: true);   // a runner on the LAN (192.168.x.x, runner, runner.lan); the default is public addresses only, any port, names only
var ok = Outbound.CheckAddress(input.Url, rules);                                     // Result<Uri>: in the form, v.Fail("url", ...) when !ok.Ok
var http = new HttpClient(Outbound.CreateHandler(rules)) { Timeout = TimeSpan.FromSeconds(10) };   // no redirect, no proxy, no cookie, checks the address the socket connects to
```

```csharp
var mail = new OutboundRules(Ports: new HashSet<int> { 993, 465, 587 });              // typed servers: Outbound.CheckHost(host, port, mail) when saving
await using var raw = await Outbound.ConnectAsync(host, port, mail, ct);              // resolves, judges every address, connects to a checked one
await using var tls = new SslStream(raw); await tls.AuthenticateAsClientAsync(host);  // TLS is yours; a refusal is an OutboundRefusedException
```

`OutboundRules`: `AllowPrivate` (this machine and private networks), `Ports` (null: any), `AllowLiterals` (a number instead of a name), `AllowLocalNames` (`localhost`, a name without a dot, and the suffixes `.localhost`, `.local`, `.internal`, `.lan`, `.home.arpa`), `SkipRefused` (use the addresses of a name that pass, skip the others). Never allowed whatever the rules say: 0.0.0.0 and ::, 0/8, multicast and the reserved range above it (224/4 and 240/4), link-local (169.254/16, fe80::/10), fec0::/10, the metadata addresses `fd00:ec2::/32`, the single metadata addresses of Alibaba and Oracle, and an address of `64:ff9b:1::/48` that does not carry an IPv4 address as RFC 6052 says. Plain http goes only to a private address, and `CheckAddress` refuses it at once without `AllowPrivate` (`outbound.plain_http`). **Never raise the HTTP version on this client** (`DefaultRequestVersion`, `DefaultVersionPolicy`, or the version of a request): HTTP/3 does not use the connect check. A refusal at the connection is an `OutboundRefusedException` with a `Code` (`outbound.address`, `.host`, `.port`, `.literal`, `.local_name`, `.plain_http`, `.private`, `.unresolved`); each has its text `err.<code>` in the base. In a test of your own app, give the class that connects an `HttpMessageHandler` of its own (a fake server in memory) so no network is touched.

## The AI through the hub

An app asks the AI of the hub in one line and gets the text or a fixed code (AI-01): `await ai.AskAsync(person, "tasks.sort", system, text)` (`HubAi`, registered by the base; the start app's question page shows it in a service and a page). The administrator pastes the hub's address and the app key on the connections page of the base (`/settings/connections`); when the AI lives in the system app `ai` at an address of its own (1.0.3), the card "AI at its own address" there takes that address and key instead, and while it is off the AI uses the hub's connection; each person switches the AI on in the account. With pictures (2.0.1): `await ai.AskAsync(person, "meter.read", system, text, [new AiImage("image/jpeg", bytes)], ct)`: up to four png, jpeg, webp or gif pictures go as image parts after the text; a large photo is shrunk first (over 4 MB or 2048 px), and an unreadable or other picture is `ai_unsupported_input` before anything is counted. The hub must allow files for the app (else `ai_files_not_allowed`: the owner ticks "Files" for the app at the hub) and the model must read pictures (else `ai_unsupported_input`). The base brings no upload page: the app uses its own FileDrop or Capture. Without a hub every AI feature says "not available" and everything else works. The prompts and reading the answer stay in the app. The plan and the hub's answers: [docs/AI-CLIENT.md](AI-CLIENT.md).

## Let other apps connect (CONTRACT-03, 1.1)

An app that other apps of the family may ask for a key (to call its own door, `BaseAppOptions.Doors`) offers *connect* instead of pasting keys: the person signs in once at this app, ticks what the other app may do, and the other app's server fetches its key with a one-time code. The base builds the whole granting half; the app declares its scopes and checks the key at its door.

1. **Declare the scopes** in the options, each with the key of a text for the consent page (German and English, in the app's `Texts/`; a missing one stops the start):

```csharp
Connect = new ConnectOptions { Scopes = [new("things.read", "connect.scope.things_read"), new("things.write", "connect.scope.things_write")] },
Doors = [new ApiDoor("/api/things", ctx => ctx.RequestServices.GetRequiredService<ConnectedApps>().PassAsync(ctx, "things.read"), 64 * 1024)],
```

2. **Check the key at the door** with `ConnectedApps` (registered by the base): `PassAsync(ctx, scope)` is the check of an `ApiDoor` (wrong keys are counted per address, a revoked key stops at once, and `ConnectedApps.Current(ctx)` names the app that passed); `CheckAsync(bearer, scope, ct, client)` is the same for code that has the key in hand (give it the address key of the caller and it counts and limits wrong keys too). A right key is never locked out by the wrong keys of others; the base lists the connected apps for the administrator at `/settings/connected-apps`, where a key can be taken back. A route under `/api/things/…` maps as any route under a door (SEC-07).
3. **That is all.** The base maps `GET /connect` (the consent page: for the person with the permission of the settings, with a fresh proof, tickable scopes), `POST /api/connect/token` (the exchange) and `DELETE /api/connect/me` (the app unlinks itself); an app without `Connect` has none of them. The asking app sends the browser to `https://<this app>/connect?app=<name>&return=<url>&want=things.read&state=<random>&code_challenge=<S256 of its verifier>&code_challenge_method=S256`, and gets `return?code=…&state=…&iss=<this app's origin>` back; its server then posts `{code, code_verifier, return}` to the token door and keeps the key (it is shown once; this app keeps only a hash). The steps, the limits and the answers are CONTRACT-03.
4. **Extras:** `ConnectOptions.Extra` may add fields to the answer of the exchange (a hub's sign-in client, say); it cannot change `appId`, `scopes`, `key` or `base`. `ExtraForAsync(app, made, ct)` is the same but may await, and `made` says whether the exchange made a key (used before the other two). `OnChanged(tx, app, scopesBefore, scopesAfter, ct)` runs inside the transaction of a revoke, an unlink and an exchange that changes the scopes, so what you keep beside a grant (a second key, a table) follows it without a trigger; use `tx` for your statements, do not commit it, and a throw undoes the whole change. **A hub (an app that makes sign-in clients for the apps it grants to)** adds three things (decisions 405 and 406): `Extras = ConnectExtra.Signin` (the base checks `signin_redirect`, `signin_post_logout`, `signin_backchannel_logout` on the origin of `return`, and `signin_roles` as a role list, shows them on the consent page and keeps them with the code), `CheckExtras = (want, extras) => want.Contains("signin") && !extras.ContainsKey("signin_redirect") ? "signin_redirect is needed." : null` (your own cross-check, an error page), and `OnGranted = async (tx, grant, ct) => { /* create the client with grant.Extras, in tx */ return new Dictionary<string, JsonNode?> { ["signin"] = new JsonObject { ["issuer"] = ..., ["clientId"] = ..., ["clientSecret"] = ... } }; }`, which runs in the transaction that makes the key (a throw undoes the key too) for a consent and for an install alike (`grant.Via`, `grant.KeyMade`, `grant.GrantedBy` null for an install). For the Docker app's installs set `Install = async (tx, call, ct) => { /* look the code up by its hash in your own table, refuse a used, expired or foreign one (burn it on a wrong origin), mark it used, all in tx */ return ConnectInstallResult.Granted(new ConnectInstallGrant(scopes, name, clientId, publicBase, extras)); }` (or `ConnectInstallResult.Refused(known: true, why: "expired")`); `call.Existing` is the live connection of that origin if you want to refuse a takeover. The base makes a fresh key, cuts the rights to your `Scopes`, runs `OnChanged` and `OnGranted` and answers the connect answer; name the public address of your app in `ConnectInstallGrant.Base` (an installed app calls you by it, and your container may only know an internal name). Without `Install` the door answers `400 unsupported_grant_type`.
5. **Two framework pieces you may use in your own steps:** `ServiceInfo.SpendsProof` on a `Write` service with a step-up (the confirmation is used up by the call, so one press of the button of the step, or of `/confirm`, is one step; the page asks no password, code or passkey, decision 418), and `PageResult.GoOn(url)` for a post that goes on to another origin by a page that moves on (a 303 would be refused by `form-action 'self'`); use it only for an address the request itself checked. `[Page(..., BounceCrossSite = true)]` marks a page other sites send people to, so a signed-in person is not asked to sign in again after a cross-site arrival (the cookie is `SameSite=Strict`).

The start app grants one demo scope behind the flag `--connect-demo` (off by default): `dotnet run --project samples/StartApp -- --connect-demo`.

## Connect to the hub or to another app (CONTRACT-03, 1.1)

Every app can ask the hub (JulOS) or another app of the family for a key instead of pasting one: open **Connect to another app** in the person menu (`/settings/connect`, for the permission of the settings), type the address, choose "The centre (JulOS)" or "Another app", tick what to ask for and press **Connect**. You go on to the other side, sign in there once and allow it; the app's server then fetches the key itself with a one-time code and you land back on the page with a line that says how it went. Nothing to build: the base maps the page, the way back (`/connect/back`) and the services. The return address the other side sees is always `https://<this app>/connect/back` (http only for this machine), so a granter that remembers it never sees it change; the app must be reached over https for this.

- **The hub:** type the hub's public address exactly as it names itself (the answer must come from the address you typed; one hub at a time, unlink the old one first). Ask for "Signing in with the centre" and/or "The AI of the centre". The key and its address become the hub connection (`hub.api_url`, `hub.app_key`, the AI of the hub as before), the sign-in client becomes the central sign-in of the app (`hub.url`, `hub.client_id`, `hub.secret`, switched on), and an AI of its own address that the hub hands over becomes `ai.*`. The hub is told the addresses of the sign-in through the hub and the roles of the app; you do not enter them there.
- **More rights of the hub (decision 416):** an app that needs rights of JulOS beyond the three above (say `vault`, `hosts`, `agent`) names them once: `BaseAppOptions { HubScopes = ["vault", "hosts"] }` (a scope name each, none of `ai`, `signin`, `notify`, no duplicate; a wrong list stops the start). The page then shows one more tick per name; label it with a text `linkto.want.vault` in both `Texts` files, or the tick shows the plain name. There is ONE connection to the hub and it carries every right: connect as "The centre", never as "Another app" to the same address (that is refused, and so is the other way round; an address is one kind). The hub's key is read like any other: `await connections.GetAsync("https://julos.example", ct)` gives `Key`, `Base` and the granted `Scopes` while the connection still holds the hub's key.
- **Another app:** name the rights it should give (the names the other app declared in its `ConnectOptions`, separated by commas). The key is stored sealed; read it in your code with `AppConnections`:

```csharp
var link = await connections.GetAsync("https://things.example", ct);       // AppConnections, registered by the base; null when this app is not connected there
if (link is not null) { /* send link.Key, as Bearer, only to link.Base; link.Scopes says what it may do */ }
```

- **Disconnect** (`/settings/connect`, the link in the list): the other side is told to take the key back, then this app forgets it; what the connect made at the hub (the sign-in client, the AI connection) is removed too, but only if it is still as the connect made it. It needs a fresh proof like the connect itself. If the other side cannot be told, nothing is forgotten and the page offers "Forget without telling it".
- **The connected hub without its address:** `await connections.GetHubAsync(ct)` is the same answer as `GetAsync` for the hub's origin (decision 580): `link.Base` is the address to call, `link.Key` the key, `link.Scopes` the rights; null when this app is connected to no hub.
- **Errors are words, never the other side's text:** an expired link, a denial, an answer from another address than the one you asked, a refusal, an answer that is not valid, a side that cannot be reached; each is a sentence in the person's language and the form to start again is on the same page.
- **For tests of your own app:** `new ConnectClient(handler)` takes a handler that reaches the other side in memory; register it before `AddBase` (it is `TryAdd`). `tests/Base.Tests/ConnectAskTests.cs` runs two hosts of the base against each other.

## Installed by JulOS (decision 370)

An app that the Docker app of JulOS installs needs nothing in its code: it links itself to the hub at its first start. The installer writes `install.json` into the app's data folder (`BASE_DATA`, mode `0600`, readable by the user the app runs as):

```json
{"hub": "https://hub.example", "origin": "https://app.example", "code": "jos_inst_..."}
```

The file may carry one more member, `"hubInner": "http://hub:8080"` (decision 406): the address under which the app's container reaches the hub when it cannot reach the public one (same Docker host, hairpin). It has the form of an inner address of a connection (https, or plain http to a private address or a name without a dot; an origin and nothing else), is not the hub's public address nor the app's own, and is used only for the app's own calls: the install exchange goes there, and it is stored as the hub's inner address for every later call. The sign-in, the redirects, the issuer and every check stay the public hub.

The base reads it right after the migration and **deletes it at once**, whatever follows. It is used only when all of this holds, and otherwise ignored with one warning in the log (never with the code):

- the app is fresh: no account, no hub setting (`hub.*`) and no connection row;
- the file is exactly `hub`, `origin` and `code`, nothing more, nothing twice;
- `hub` and `origin` are lowercase https origins (no path, query, fragment or user) and are not the same; `origin` is the address people use for this app, as the hub made the code for it;
- `code` starts with `jos_inst_` and has a plain shape.

Then it posts `{grant: "install", code, origin}` to `{hub}/api/connect/token` (at most fifteen seconds; the start never waits longer) and keeps the answer only when `base` and the sign-in issuer are that hub and the key is a real one. The key, the sign-in client (switched on) and the AI connection are stored sealed in one transaction, like a connect from the settings page, and the history has one line `connect.install`.

The file must be a regular file with content (a FIFO, a device, a link or a file over 4 KiB is refused unopened) and it is deleted even when reading it fails. "Fresh" also means that no AI connection was typed by hand (`ai.api_url`, `ai.inner_url`, `ai.app_key`). If the hub answers but this app cannot store the answer (it is not the named hub, the app is no longer fresh, the database fails, or no answer arrives in time), the hub may hold a link for the app that nobody here has: the log then says `The hub <hub> may hold a link for <origin>: unlink it there, or reinstall with replace`, and the installer or the owner takes it back at the hub. **Start time:** the link adds at most fifteen seconds (the whole exchange, the connect timeout included) to the start, before the page is served. The Dockerfile of the app template has `--start-period=40s` and then three failed checks of 30 s before the container is called unhealthy, so a slow hub cannot make a restart loop and the template is unchanged. 

After that the first person who signs in through the hub **with the role `admin`** becomes the administrator (the hub gives its owner that role in every app); a central sign-in with another role is refused until an administrator exists (AUTH-09). If the link fails the app is a fresh installation: the setup code in the log still works. An app that wants to test this against its own tests registers `new ConnectClient(handler)` first, as for the asking half, and writes the file before `StartBaseAsync` (see `tests/Base.Tests/InstallLinkTests.cs`).

## Passkeys (decision 388, AUTH-17)

Passkeys work in every app that has the base's accounts and no extra code. Two things are the app's: the address and the room.

1. **Set the address.** An administrator enters the address of the app (for example `https://example.com`) on `/settings/installation`; the origin of `install.json` is the default. It must be a host NAME (not an IP address), `https` (`http` only for `localhost`) and have no path. Without it the passkey buttons are not written and the doors answer 503. A passkey is bound to this host: changing it later makes the old passkeys useless (the password way still works).
2. **Nothing else.** The sign-in page and `/account` show the button and the list by themselves, only to people with a local account. A passkey signs in and is added or removed; it no longer confirms a step (decision 418: `/confirm` is one button). In your own pages use `new Passkey(PasskeyMode.SignIn)` or `PasskeyMode.Add` as the catalogue shows, and ask `PasskeySite.Available` first.

## The parts of a desktop (decision 389, PAGE-01, KIT-04)

Slices 1 to 3 of the desktop shell give an app the parts; the page that composes the desktop is the app's own (JulOS's).

- **A workspace page** names which of the four script-by-nature things it is and writes its first state: `[Page("/desktop", Permissions.Session, Workspace = Workspace.Desktop)]` and `page.Add(new WorkspaceStart(Workspace.Desktop, new AppGrid(apps, desk, c.Query("q"), "/desktop")))`. The remote picture, the terminal and the file explorer write `new WorkspaceStart(Workspace.Terminal, links: [...])`: a notice that script is needed and the links to the server pages around it. A page that writes a `WorkspaceStart` without naming it fails.
- **An app's icon** is `new AppIcon("/icon.svg", name)` (or `AppTile`, which writes icon and name as a link); the address is a path of this server, another app's icon comes through your own address that serves it. A hub that lists other apps sets `DeskOptions.AppIcons` (app id to `ForeignAppIcon(Origin, Icon, AccentHue)`, from its own memory) and puts `DeskPaths.Icon(id)` into `AppEntry.IconHref`: the base then fetches the app's own `/icon-192.png` (a small PNG only, no redirect, kept for hours) and shows it, or draws one from the symbol and the hue (decision 414). The shape is `--ico-r` of the stylesheet: put the class `ico-round` on a container to get the circle.
- **The grid** is `AppGrid(apps, desk, query, action)`; `apps` are `AppEntry(id, name, iconHref, href, keywords)`, `desk` is the person's `DeskState`, `query` the value of `?q=`, `action` the path of the page.
- **The desk of a person.** Set `Desk = new DeskOptions()` in `BaseAppOptions` (together with `Connect`). `ReadDesk` gives the `DeskState` (one trip); `ChangeDesk` takes a `DeskChange` (kinds `pin`, `favourite`, `folder`, `folders`, `order`, `dock`, `windows`, `widget`, `sources`), from a script at `POST /api/desk` (header `X-Base: 1`) or from a form without script: `c.Run(changeDesk, DeskChange.FromForm(form))`.
- **The frame of the desktop (slices 4 and 5, SHELL-03).** `[Page("/desk", Permissions.Session, Workspace = Workspace.Desktop)]`, in `Define`: `page.Title("...").Desktop(new DeskFrame(desk, apps, "/desk") { Query = c.Query("q"), Windows = [...], Widgets = [...], Glance = ..., Notices = ... })`, where `desk` comes from `ReadDesk` and `apps` are your `AppEntry`s. The page's `Post` gets the forms of the desk (a pin, a favourite, the dock side: the fields of `DeskChange.FromForm`) and calls `ChangeDesk`, then redirects to the page. A window body is the app's own markup (a page inside a window keeps its own shell). `Launcher`, `DeskDock` and `ContextMenu(kind, menu, host)` are also parts of their own (see the catalogue, `/base/catalog/desk` shows all of them).
- **Icons on the wall and the first four (decision 506).** Nothing to do: from 600 px `DeskFrame` writes the person's grid (`Launcher.HomeSet`, the phone's tiles and folders) as icons on the wall (`.d-icons`); a click selects, a double-click or Enter opens (`Desk.js`), without script an icon is a link. A taskbar of a person who pinned nothing shows the first four apps (`Launcher.DockIds`).
- **Windows of the desk's own places (decisions 507 to 509).** A page the desk frames from its own origin (with `OwnPlaces`) writes no side menu or pill of places; its window's title follows the page's `<title>` (same origin; another origin uses `baseDesk.title`). Nothing to do in an app.
- **Two opt-ins of the content policy (SEC-02, decision 450).** An app that runs vendored WebAssembly in the browser (also in a Web Worker its own server serves) sets `AllowWasm = true` in its `BaseAppOptions`: `script-src` then has `'wasm-unsafe-eval'` on every answer, nothing else changes. An app whose browser code talks to another server of the owner's (a vault, say) sets `ConnectSources = sp => cached` with the https origins (`https://host[:port]`, at most 10): they follow `connect-src 'self'`. The function runs on every request, so return a value the app keeps in memory from its settings, never one that does I/O; what is not an https origin is dropped, a throw gives none, and a request value never goes in.
- **Windows and the frame policy (slices 6 and 7, SEC-02, decisions 390 and 391).** The host lists the programs a window may show: `Desk = new DeskOptions { AppOrigins = () => ["https://notes.example.com", ...] }` (https, origin form, no path; a program that refuses framing is not listed). The desktop page takes the list from the service `DeskFrames` and passes it on: `new DeskFrame(desk, apps, "/desk") { Frames = frames.Origins(), SaveTo = "/api/desk", Windows = [new DeskWin(app, place, body) { Live = true }] }`. The page's content policy then frames exactly those origins and nothing else, and an app whose origin is listed opens in a window of the desk; every other app is a link in a new tab, which is also what works without script. Never put a value of a request into the list. A host that is also the sign-in centre of those apps (the app's frame goes to its own `/oidc/authorize`) sets `FramesOwnSignIn = true` in `DeskOptions`, so the page also lists `'self'` (decision 464); the `frame-ancestors` of every page stay as they are. `desk` comes from `ReadDesk`, whose windows are those of THIS device (the base sets a device mark cookie when the desktop is first shown; another device's layout is never returned, and `ChangeDesk` kind `windows` writes only this device's). `SaveTo` is where the script posts the layout; leave it out for a desk that keeps nothing (the catalogue's demo).
- **Folders in the grid (slice 8, decision 392).** `DeskFrame` and `Launcher` draw the grid arranged (`AppGrid.Manage`): the person drags apps into folders with `b-grid` (give `DeskFrame.SaveTo = "/api/desk"`, else the change only lasts until the page is left), and without script the folder's form and the new-folder form post to the desktop page; the page's `Post` must hand them on: `await c.Run(changeDesk, DeskChange.FromForm(form))` (fields `kind=folder`, `name`, `was`, `apps`, `delete`). A folder holds exactly the apps checked; one app left means no folder.
- **The switcher (slice 9, decision 395).** Nothing to do: `DeskFrame` writes the `b-switch` element, the overview button of the menu bar and the home bar of a phone, and links `Switch.js`. What the page needs for good cards: list the origins of the programs in `DeskOptions.AppOrigins` and mark the windows `Live = true` (a program that is not framed is no card), and pass `SaveTo` so the windows are kept per device. **Keys on a PC:** Alt+Tab where the page gets it; Alt+` (the key above Tab; Shift goes backwards) everywhere, because a browser never gets Alt+Tab from the system: hold Alt, press the key again and again, let go of Alt to switch, Escape to cancel. **Alt+O** or the button in the menu bar opens the overview of all windows (arrows and Enter, a click, Delete or the close button of a thumbnail). A key pressed while a framed program has the focus goes to that program. **Phone:** the recents button of the launcher opens the cards (sideways to browse, up to close, tap to open, "close all"); a tile of the launcher opens its program full screen, and the bar at its foot is home (tap) and recents (swipe up). "Close all" closes the programs and the cards and shows the home screen; a swipe up from the bottom edge of the home screen opens the cards too; Back (decision 467) closes an open panel, else leaves the program in front or the cards for the home screen (the program stays in the overview), and never leaves the page. The home screen shows every app when the person has no favourites and the first four in the dock when nothing is pinned. At most 6 programs stay alive on a phone. The demo shows its two framed windows with `/base/catalog/desk?live=1` (example addresses: a test routes them) and a desk nobody set up with `?empty=1`.
- **The search of the desk and how a later app adds a source (slice 10, decision 398).** Set `Desk = new DeskOptions { Apps = caller => myApps }` (the apps the search finds: `AppEntry`, the icon a path of this server) and `SearchAt = "/desk/search"` on the `DeskFrame`: the menu bar's search button, the phone's pill and Ctrl/Cmd+K open the panel of the search of every source; `/desk/search` (page) and `/desk/search/results` (part) are the base's and exist with a desk. A source is a class: `public sealed class NoteSource(NoteStore notes) : ISearchSource { public string Id => "notes"; public string NameKey => "notes.search"; public string Permission => "notes.read"; public bool OnByDefault => false; public async ValueTask<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery q, CancellationToken ct) => ...; }`, registered with `builder.Services.AddSingleton<ISearchSource, NoteSource>()` before `AddBase`; `NameKey` is a text of the app in both languages, `Id` the shape of a desk id. `SearchQuery` gives the words (`Text`, `Folded`), the person (`Caller`, `Allows(permission)`), the limit (8) and `RankOf(text)`/`RankOfKey(textKey)`; a hit is `new SearchHit(title, href) { TitleKey, Sub, Icon, Image }` (text as it is, never markup; the address a path of this server or https, else it is dropped). A source that reads other people's contents or files says `OnByDefault => false`: the person switches it on at `/desk/search`. A source runs on the request's read: keep it to one statement or one call, it is asked on every key of the live search.

## A widget for the desk (decision 402, SHELL-04)

A widget is a tile of the desk and of a phone's home, in one of three sizes: 1x1, 2x1 or 2x2. You design what is in it; the base gives the frame with a fixed height, so nothing jumps. Three steps:

1. Write a `Widget` (a part) at `/widgets/<name>` with its permission. `Content(size)` returns what fills the tile for `WidgetSize.Small`, `Wide` or `Large`; `LoadData(c)` fetches the data first.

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

2. Declare it once in `BaseAppOptions.Widgets`: `new WidgetInfo("open", new Localized("Open tasks", "Offene Aufgaben"), [WidgetSize.Small, WidgetSize.Wide], "/widgets/open", Permissions.Session)`. `/api/about` tells id, name, sizes and path (never the permission).
3. Set `Embeddable = true` so the connected hub may frame the page (the same site as the hub, as for a window).

The widget page has no shell, a transparent background and one box of the exact tile size (`wg-page`): use the kit's parts (`RowList` with `ListVariant.Dense`, `Meter`, `Spark`, `d-big` for a big number), keep a part's height inside the box, and give it no scroll. The text is the person's language through `Texts` as on every page. Your own desk (an app with `Desk`) lists its widgets with `WidgetCatalog.Own(options, c)`; a hub reads another app's with `WidgetCatalog.FromAbout(appId, appName, origin, about.widgets, language)` and passes both lists as `DeskFrame.WidgetCatalog` (the origin of the other app must be in `Frames`, else the tile is a link). The desk page also passes `WidgetsOpen = c.Query("widgets") == "1"` for the picker, and posts go to `ChangeDesk` as for the other changes of the desk.

## Windows of an app in the desk's taskbar (decisions 475, 500, 501, SEC-05)

An app that runs in a window of the hub's desk can ask the desk for another window of its own (for Remote: one per session) and set the title of its window. The desk shows them grouped under the app's icon in the taskbar, with the list of their titles. Three steps:

1. Declare it once: `Dock = true` in `BaseAppOptions` (it needs `Embeddable = true`; the start stops otherwise). The page then loads `dock.js` itself and names the desk's origin, taken from the hub the app is connected to, in `<meta name="base-desk">`; nothing is sent when the page is not framed.
2. Ask from the page's script:

```js
baseDesk.open('/sessions/7', 'Session 7');   // another window of THIS app at that address (relative, or absolute at this origin)
baseDesk.title('Session 7 · build');          // the title of this window; '' gives the app's name again
```

3. The shape is fixed: `url` is an address of the app's own origin (anything else is not sent, and the desk drops it again), `title` is text of at most 120 characters. A window that shows the same address already is brought to the front instead of a second one.

How it stays safe: the desk takes a message only from the iframe it made for that window, from exactly that window's origin (`DeskOpenFilter.js`, a pure function tested in node), and only for an address of that origin; it draws titles with `textContent`, never markup; it never answers (no message goes back). The pills of decision 475 are gone: `baseDock.set` and `baseDock.onPick` remain as calls that do nothing, and `base.dock` messages are ignored (breaking for an app that showed pills).

**An app's own places as windows (decisions 502 and 503).** An app with a desk sets `DeskOptions.OwnPlaces = true` and gives the desk page `Places = <the app's own entry>`. Its pages (not the desk, a workspace, a door or a never-framed page) are then framed by their own origin only, a link to one of them inside the desk opens a window, and a visit from the address bar leads to the desk with that window open (`/?open=/hosts`; `?nodesk=1` keeps a visit on its page). The desk page never opens inside a window.

## An app that is itself a hub or a sign-in centre (decision 400)

Four small things the move of JulOS needed; any app may use them.

- **Own raw doors.** An endpoint you map yourself that is no page and no service (a token door, a hook) goes on the one list: `BaseAppOptions.RawDoors = [new RawDoor("POST", "/oidc/token", DoorProof.Code), ...]`. Map the endpoint yourself; compare `RawDoors.Of(options)` with `EndpointDataSource` in your own test (the base's `HubPageTests` does it for `/api`). The start stops for a wrong declaration, and an `ApiDoor` of yours may not cover one.
- **Return addresses on this machine.** `GoOn.Allowed(url)` and `GoOn.WriteAsync` take `http://calendar.localhost:5001/...` as well as `http://localhost` and https; a foreign http host, `a.localhost.example` and a user name in front are refused. Check the address you are sent to against your own registered list first: `GoOn` is the last gate, not the list.
- **`Facts`.** `new Facts(("people.col.role", new Text("Member")), ("people.col.state", new Badge(...)))` writes the list of facts; replace your stopgap with it.
- **A place for one person.** `new Place("/centre", "centre.title", Ic.Key, "base.people", Check: c => c.Name == owner)` shows the place only to the owner in the menu and the search; the page must still check, a hidden place is no guard.
- **A person's hub `sub` (decision 579).** Inject `HubPeople`: `SubOfAsync(userId)` is the `sub` of an active person of the hub (null otherwise) and `ActiveAsync()` lists `HubPerson(UserId, Sub)` of all of them, by name; no copy of the SQL. It has no caller of its own: a page that shows it checks `base.people` first.

## An app that takes people in by itself: registration, approval and the hook (decision 401, AUTH-11)

For an app whose accounts are local and that lets people come in without the administrator doing it for each (JulOS is the example; an ordinary app with a hub keeps the hub's flow).

1. **Switch it on:** `Registration = new RegistrationOptions { Role = "member" }` in `BaseAppOptions` (the role must be one of the app's and not the administrator). From then on `/settings/installation` has the choice "How people come in" with four words: `invite` (the default), `members` (a signed-in person invites at `/people/invite`: link that page where members are), `approval` (`/register` is open, an administrator lets people in at `/people/{id}/approve`; a person who waits is shown on `/people` as "Waiting"), `open` (`/register` is open and signs the person in). Without the option none of these pages exists.
2. **Link it:** the sign-in page links `/register` itself when a stranger may ask. An app that hosts several things sends `/register?for=<word>`; the word (letters, digits, `._:-`, at most 64) comes back to the hook as `PersonJoined.Hint`.
3. **Write your own rows in the same transaction:** `services.AddSingleton<IRegistrationHook, MyHook>()` with
   ```csharp
   public ValueTask<Error?> CanRegisterAsync(string? hint, CancellationToken ct) => ValueTask.FromResult<Error?>(null);        // optional: say no before step 1
   public async ValueTask<Error?> JoinedAsync(SqlTx tx, PersonJoined joined, CancellationToken ct)
   {
       await tx.ExecAsync("insert into my_members (person, ...) values ($1, ...)", ct, joined.UserId);     // commits with the person, or not at all
       return null;                                                                                        // an Error (its message is shown) or a throw undoes everything
   }
   ```
   It is called when an invited person finishes (`InviteFinished`, `InvitedBy` is the name of who invited), when a registration finishes (`Registered`; `Pending` true in mode `approval`) and when an administrator approves (`Approved`). Keep it short: it runs inside the transaction.
4. **The history** says `register.asked`, `register.done`, `register.approved`, `register.refused`; the limiter key per address is `register:<ip>` (AUTH-05).

## Answering a file behind the session (decision 586, `FileAnswer`)

A picture, a cover drawing or an export that your app makes itself (not a stored file of the file part) is answered by a raw door you map yourself. Declare it on the one list (`RawDoors = [new RawDoor("GET", "/covers/{id}", DoorProof.Session)]`, see "Own raw doors") and map it with the guard:

```csharp
app.MapGet("/covers/{id:guid}", (HttpContext ctx, Guid id) => FileAnswer.GuardedAsync(ctx, "notes.read", async (scope, caller) =>
{
    var found = await scope.Run(readCover, id, ctx.RequestAborted);        // your own service: the owner's rule is yours
    return found.Ok ? FileAnswer.Stream(File.OpenRead(found.Value.Path), "image/png") : found.Error!;
}));
```

- **The guard comes first.** `GuardedAsync` answers 405 for anything but GET and HEAD, 401 without a session and 403 without the permission, all before your lambda runs; an error your lambda returns is the app's error page, never a byte of the file. **Answer `Error.NotFound()` both for a file that is not there and for one the person may not read**: the same answer, so the address tells nobody which files exist (`Forbidden` only where the person knows the thing is there). A door that changes something is a page or a service, which check the form token.
- **`FileAnswer.Bytes(data, type, name?)`** and **`FileAnswer.Stream(stream, type, name?, length?)`**: a name makes it a download (`attachment`, the name cleaned and encoded, `filename*` for umlauts), no name makes it `inline`. The type is `type/subtype` without parameters (a wrong one throws at once). A stream is copied in 64 KiB pieces, closed at the end and sent with its length when it is seekable or you give it; the database connection is released before the first byte.
- **Always the same headers**, written by the one writer a stored file of the file part uses too: `Cache-Control: private, no-store`, `X-Content-Type-Options: nosniff`, and `Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; sandbox; frame-ancestors <the connected hub when your app is embeddable, else 'none'>` (an inline PDF has no `sandbox`: the browser's viewer cannot draw in one). An SVG or HTML file therefore never runs script in your origin; as a picture in an `<img>` an SVG still draws. Show a cover as `<img src="/covers/...">`, offer a ZIP with a name.
- **A page can answer a file too.** A page such as `[Page("/sites/{id:guid}/download", "sites.read")]` calls `c.File(FileAnswer.Stream(stream, "application/zip", "site.zip"))` in its `Load` (the session and the permission of the page were checked before `Load`; check yourself that the person may have THIS file, as for any page, and answer `c.Fail(Error.NotFound())` for a file that is missing as for one they may not read), and a page's `Post` answers `PageResult.File(FileAnswer.Bytes(csv, "text/csv", "export.csv"))` (the origin and the form token were checked). Same headers, same streaming; the page's connection is released before the first byte, and a stream is closed on every road, also when your page then fails or redirects. No `GuardedAsync` there: the page is the guard.
- Map a handler that takes only the `HttpContext` as a `Func<HttpContext, Task<IResult>>` (a cast), or the compiler takes it for a plain request delegate and drops the answer.

## Handing a sign-in back to a native app (decision 587, `PageResult.HandBack`)

A phone or desktop app that signs a person in through your app's pages (a pairing code, a state it sent) is called back through its own address scheme. Name the scheme once and answer with it:

```csharp
// Program.cs: BaseAppOptions { HandBackSchemes = ["junotes"] }
return PageResult.HandBack("junotes", "paired", [("code", code), ("state", state)]);      // junotes://paired?code=...&state=...
```

- **One list.** `HandBackSchemes` is the only place a scheme is named; without it nothing is handed back. A scheme of the wrong shape (lower case letters, digits, `+ - .`, a letter first) or one on the short list of web, browser and dangerous schemes (`http`, `javascript`, `data`, `file`, `ssh`, `smb`, `ldap`, `ms-msdt`, `search-ms`, `shell`, `jar`, `resource`, `chrome-extension`, `moz-extension`, `market`, `itms-services`, ...) stops the start. The short list only catches a slip; your own list is the guard. A scheme that is not on the list is a mistake of your code: the page answers 500 and the log names the scheme, never the query.
- **What is written.** Status 200 with `Refresh: 0; url=<address>` and the door card with one button that has the same address (`handback.title`, `handback.line`, `handback.go` in de and en), `no-store`, no script. A browser moves on by itself; a browser that does not shows the button.
- **Encoded.** Every name and value is percent-encoded (`&`, `=`, `#`, spaces, umlauts stay inside their value). The host is a plain name (`paired`), without port or path; no query gives `scheme://host`; an address over 2000 characters or a pair with no name throws at the call.
- Only a `Post` of a page can answer it, after you have checked what the native app asked for (its registered scheme and the state it sent). The code must be short-lived and single-use: it is in an address the operating system hands to the app.

## What an app does when a person is deleted (decision 548, IPersonDeleting)

An app that keeps a person's data in tables of its own (mail, receipts) asks the administrator what becomes of it, in the delete dialog of `/people/<id>/delete`: `services.AddSingleton<IPersonDeleting, MyHook>()` with `Choices(personId)` (two to four `PersonDeleteChoice(key, textKey, isDefault)`, or none when there is nothing to ask for this person) and `OnDeletedAsync(personId, chosenKey, ct)`. Each hook's choices are a group of tiles in the dialog (in the order the hooks were registered; the default is set); a key the hook did not offer is refused (400) before anything is deleted; `OnDeletedAsync` is called once, after the delete committed and never when it failed or was refused. It cannot undo the delete: a fault in it is logged. No hook, no change to the dialog. `DeletePerson` takes a `DeletePersonInput(person, chosen)`; a `Guid` converts to it.

**A veto (decision 588).** A hook may also forbid the delete: `ValueTask<string?> VetoAsync(Guid personId, Caller admin, CancellationToken ct)` (a default method that returns null, so an existing hook changes nothing). `PeopleService.DeleteAsync`, the one place that deletes a person (the people page and any other caller use it through the `DeletePerson` service), asks every registered hook (also one with no choices) after the cheap refusals (not yourself, the person exists) and before the lock that serialises changes of people, so a hook may call a change of a person itself; under the lock the base checks again what it protects (the person is still there, the last active administrator stays). Return null to allow it, or the key of a text of your app that says why not (`"teacher.has_pupils"`): the delete is refused with a conflict (409, code `person.delete_vetoed`, `Error.TextKey` is your key) and the dialog shows your words; nothing is deleted and no `OnDeletedAsync` is called. The first veto wins. An exception in the hook refuses too (fail closed, logged; the dialog shows the base's own words). **A veto is advice at that moment, not a lock on your data:** between the answer and the delete your own rows can change (a pupil is added to the teacher a moment after the hook said there were none), so a rule that must hold for ever is also protected where you keep the data (a foreign key, a check when you write). Refusing a person who still waits for approval is not a deletion of a person with data and asks no hook.

## Files of a person and links to them (decision 407 to 409, FILE-01 to FILE-06)

An app that keeps documents (an invoice on an entry, a photo on a task) takes the file part of the base and writes no door of its own. Four steps.

1. **Switch it on.** `BaseAppOptions.Files = new FilesOptions()` (`Share: false` for an app that must not send a file out by a link). The bytes go to the `files` folder of the data volume (`BASE_DATA`, OPS-01), so the volume must be backed up with the database. Two settings appear on `/settings/installation`: the largest file (`files.max_mb`, 50) and the space of a person (`files.quota_mb`, 2048). Add a place `/files` to your menu if people should find their files in one list.
2. **Show the files of a thing.** In the page of the thing call the service `ListFiles` once (`new FileQuery(ownerKey)`, the key is your own label: `"item:" + id`; it is checked: `kind:id` of letters, digits, `_` and `-`), map the rows to `AttachmentEntry` and put `new Attachments(ownerKey, entries, returnTo)` in a `Card`; `CanUpload = false` for a person who may only read. The owner key is a LABEL, not a permission: the base checks that the file is the person's own, your page checks that the person may see the thing (`Items` shows how). Count it as one service call and one trip (a batch of three statements) in your page budget.
3. **Let another person read a file** only through your own rule: `services.AddSingleton<IFileAccess, MyAccess>()` with `MayReadAsync(caller, file, ct)`. It is asked only when the file is not the caller's own, so an owner is never slowed by it and a missing rule means nobody else reads. Do not read the table yourself.
4. **React to a file** with an `IFileObserver` (`SavedAsync`, `RemovedAsync`): the place for an index; the thumbnails of pictures are made by the base's own observer (FILE-06). An exception in an observer is logged and does not undo the file.

5. **Save a file the app made itself** (a mail attachment, a rendered receipt) with `FileSaver.SaveAsync(personId, stream, name, ownerKey)` (inject it; 2.0.1). It takes the road of an upload (FILE-01, FILE-02): the same sniffing of the type, the largest file, the space of the person, the number of files, the hash and the observers, and answers a `Result<StoredFile>` with the same refusals (`files.too_large`, `files.quota`, `files.too_many`, `files.empty`). A failed save leaves no row and no bytes.

What you get without writing it: a thumbnail for every png, jpeg, gif and webp file (`GET /files/<id>/thumb`, a WebP of at most 256 px beside the bytes, made in the background after the upload under the same read rule as the file; `Attachments` shows it in a fixed square; a picture over its limit (200 megapixels for a JPEG, 40 for a png, gif or webp) or one that cannot be decoded just has none, and the door then answers the picture icon as an SVG instead of a 404 (decision 474); files stored before the update have none), `POST /files/upload` (a plain multipart form; with script `FileDrop` takes dropped files), `GET /files/<id>` for the owner, `/files` (the list and the space), the confirm and delete questions, the card on `/account`, and, with `Share`, the link pages and `GET /f/<token>`. What you must know: a file is served as an attachment with the type its bytes say, never the type the browser declared; the name shown is cleaned; a person deletes a file and it is gone for every link at once, its bytes a day later. The public address of a link is made from the request's origin: set `site.address` and a proxy that tells the app its host (`ProxyTrust`) before you hand out links.

## Pictures and background work: derivatives, facts and the job queue (decision 739)

Three parts of the base that an app with many pictures (a photo library) shares with the file thumbnails; none is on unless the app calls it.

1. **Smaller copies.** `await ImageDerivatives.WebpAsync(path, 256, edit, options, ct)` returns a WebP of at most that many pixels on its longest side (`MinSide` 16 to `MaxSide` 4096; never enlarged) from a file PATH, turned upright by its EXIF orientation, with no metadata at all (no place, no camera). Several sizes of one picture: `WebpAsync(path, [256, 1600], ...)` gives a dictionary by size. `ImageEdit(Rotate: 0|90|180|270, Mirror, Crop: new ImageCrop(left, top, width, height))` is a simple edit in pixels of the UPRIGHT source picture, applied in this order: crop, mirror (left to right), turn (clockwise); keep the edit as JSON beside the photo and the original is never touched. It is the locked-down libvips of FILE-06 and the file thumbnails use the very same call: only the four loaders of FILE-02 (png, jpeg, gif, webp) run, a picture above the pixel cap (`PictureLimits`: 200 megapixels JPEG, 40 the rest) is refused from its header, one derivative at a time per process on one thread, 20 seconds at most. Everything wrong is an `ImageRefusedException` whose `Reason` says `TooLarge`, `Unreadable` (also SVG, PDF, TIFF and garbage: blocked), `NotAllowed`, `BadEdit`, `TooSlow` or `Unavailable`; the caller's own cancellation stays a cancellation. Another loader (HEIF) only on request: `new ImageOptions([ImageLoader.Heif])` for that call; it works only when the native libvips carries it, and the default list never changes. Run it in a job (below), not in a page.
2. **Facts of a picture.** `ImageFacts.Read(path)` reads the header only, no pixel is decoded, and never throws: `Width`, `Height` (as stored), `Orientation` (1 to 8, null when there is none), `TakenLocal` (EXIF DateTimeOriginal, the camera's clock time) with `Offset` (OffsetTimeOriginal, `+02:00`) and the helpers `Day`, `TakenAt` (an instant, only when the offset is known) and `Upright`; `Latitude` and `Longitude` in decimal degrees (south and west negative; no hemisphere letter or 0 and 0 gives null); `Make`, `Model`, `Lens`. A missing or wrong field is null and the others stay. A file that is no picture of the four types gives `ImageFacts.Empty`.
3. **Jobs.** For work that must happen once, later and also after a crash or a restart (the derivatives of every new photo, an import of 200 GB, a nightly job): `BaseAppOptions.UsesJobs = true` (off: no worker, the table stays empty), register one handler per kind, `services.AddSingleton<IJobHandler, DeriveHandler>()` with `Kind`, `RunAsync(JobContext job, CancellationToken ct)` and optionally `Lease` (how long one run may take, default 15 minutes) and `MaxTries` (default 5), and queue INSIDE the write that causes the work: `await jobs.QueueAsync(tx, "derive", fileId.ToString(), new { size = 256 }, runAfter: null, ct)` (`Jobs` is injected). A job is queued once per kind and key (false when it already waits or runs; a job that is done or failed is queued again by the next call), `job.PayloadAs<T>()` reads the payload. One worker per process takes the oldest due job (`FOR UPDATE SKIP LOCKED`: several processes never run one job twice) and runs it; a handler that throws is tried again after 30 seconds, 2 minutes, 8, 32, then an hour, and the job is `failed` after `MaxTries` runs with the error kept in the table; a run cut off by a restart is taken again when its lease ran out (a handler must be safe to run twice, and should watch the token). A job queue must not hold what cannot be repeated: write the handler so that a second run finds the work done. `Jobs.CountsAsync(read, kind)` gives waiting, running, done and failed for a progress page; done jobs are deleted after a week, failed ones after a month. Migration `web/006_jobs`.

## Reading text from pictures and PDFs (decisions 564 to 566, OCR-01)

An app that needs the text of a photo or a PDF (a receipt, an invoice) takes the optional module `Base.Ocr`; every other app carries none of it. Three steps.

1. **Opt in.** Add `<ProjectReference Include="..\..\base\src\Base.Ocr\Base.Ocr.csproj" />` to the app's project and the line `<Project Path="base/src/Base.Ocr/Base.Ocr.csproj" />` to its solution (`new-app.sh` leaves the module out of the solution on purpose), and register it: `services.AddBaseOcr()` (or `AddBaseOcr(o => o.MaxPdfPages = 5)` to lower a limit; the defaults are in `OcrOptions`). The models (about 14 MB) are copied into the build and publish folder by the project reference; the Dockerfile needs no change.
2. **Read from your own worker, never in a request.** Inject `IOcr` and call `await ocr.ReadAsync(path, mediaType, ct)` with the path of a stored file (`FileSaver`, FILE-01) and its media type (`image/png`, `image/jpeg`, `image/gif`, `image/webp` or `application/pdf`). A read takes seconds, up to a minute, and a second caller waits for the first: put it in a background service with a small queue of your own, and show the person "reading ..." until it is done.
3. **Use the lines.** The result has `Lines` (`OcrLine`: `Text`, the box `X0 Y0 X1 Y1`, `Confidence` 0 to 1, `Page` from 1), `Engine` (`pdf_text` for a digital PDF: exact, confidence 1; `ocr` when any picture was recognised) and `Pages`. Boxes are in pixels of the picture scaled to 1200 px wide (or points of a digital page), y downwards; lines come in reading order per strip, not guaranteed overall, so sort by page and `Y0` before you parse. Low-confidence lines (under about 0.6) deserve a look by the person. A failed read is a `Result` error: `ocr_too_large` (file over 25 MiB, a picture over its megapixel limit), `ocr_too_many_pages` (over 10), `ocr_unreadable` (not a picture or PDF, broken, empty), `ocr_timeout` (60 s); the module has no texts of its own, so word these codes in your own `Texts/<lang>.txt`; a cancelled token throws as usual. The first read loads the engine (a second or two); later reads reuse it.

**Memory (decision 613).** The engine stays in memory only while it is used: `OcrOptions.IdleRelease` (default 2 minutes, `TimeSpan.Zero` keeps it) disposes it after that long without a read, and the next read loads it again (a second or two).

**Only the page count (decision 616).** `PdfPages.Count(path, ct, maxPages: 10)` (or a seekable stream) gives `Result<int>`: the number of pages, or `ocr_unreadable` (no pages found, broken, needs a password) or `ocr_too_many_pages`; the reader asks the same, so a long file is refused with the same word before and after.

## If nobody can sign in: the emergency access (decision 384, AUTH-16)

The hub decides the role, also of the last administrator, so an app can end up with no administrator (the hub took the role, or the hub is gone). Every app has an emergency access that needs only access to the server, and nothing in the app's code. Tell the person who runs the app these three lines (the README that `new-app.sh` writes has them):

1. Create an empty file `emergency` in the data folder and restart the app: `docker compose exec app touch /data/emergency && docker compose restart app`.
2. Read the emergency code in the log (`docker compose logs app`, the line `EMERGENCY ACCESS`), open `/emergency` within 30 minutes and make a new administrator with a password and an authenticator app.
3. The file is deleted at the start and the code works once. The new account is local: the hub never changes its role. Give the role admin to somebody at the hub, or keep this account, and remove it or demote it in the app when it is not needed.

The page does not exist (404) in an app that was not opened this way, and the history shows `emergency.opened` and `emergency.admin`.

## Connect an outside account: Google and others (decision 367)

An app that works for a person at another service (Google Tasks, a calendar, a bank) lets the person connect their account there. The base does the whole OAuth 2 flow with PKCE `S256` and keeps the tokens; the app names the provider and uses the token. Nothing of this is mapped until the app names a provider.

**1. Name the provider** in `BaseAppOptions.Outside`. The hook says which account a fresh grant is for: it gets the access token once and answers a label that is the same for the same account every time (an account id, a default list's id). Without a label nothing is kept and the grant is revoked, because "one account per person and one person per account" cannot be checked.

```csharp
Outside = new OutsideOptions([OutsideProviders.Google(
    scopes: ["https://www.googleapis.com/auth/tasks"],          // exactly what the app needs: a grant with more or less is refused and revoked
    returnPath: "/settings/google",                               // a local path of the app: where the person lands after the callback
    readAccount: async (r, ct) => await ReadDefaultListIdAsync(r.AccessToken, r.Http, ct) is { } id ? new OutsideIdentity(id) : null,
    permission: "items.write")])                                  // who may connect (default: any signed-in person)
```

**2. An administrator enters the client** (the id and the secret from the provider's console) with `SaveOutsideClient` (`base.settings`, behind a step-up; the secret is sealed and never shown again). In the console the redirect address is `https://<address>/outside/google/callback` (`http://localhost:<port>/outside/google/callback` for a real client on your machine). The page for it is `/settings/outside` (in the person menu of an administrator, only for an app that names a provider): the redirect address to copy, the client id, and a secret field that stays empty and says whether one is stored; an empty secret keeps the stored one (decision 381).

**Removing the client** (decision 581): `await store.RemoveClientAsync("google", ct)` is the counterpart of `SetClientAsync`; the client, the open flows and every person's connection of that provider go in one statement and each token is queued for the provider to revoke first. True when a client was stored. An app takes the service `RemoveOutsideClient` (input `OutsideProviderInput`, permission `base.settings`, the same fresh proof as `SaveOutsideClient`), which also writes the history line `outside.client_removed`. A connection or a refresh is kept only while its provider has a client: `SaveAsync` returns false (and queues the new token for revoking) when the client was removed meanwhile.

**3. The page of the app** carries a form that posts to `/outside/google/connect` (a button with the session's form token, like any form of a page). The person goes to the provider, comes back, and lands on the return path with `?outside=google&result=ready` (or `denied`, `failed`, `noclient`: a fixed word, never a word of the provider's). On `ready` the page shows a button that runs `FinishOutsideConnect` (`new OutsideProviderInput("google")`, answer: the label and whether it replaced another account) under the person's own session. `ReadOutsideAccount` gives the state to show (`none`, `connected`, `needs_reconnect`, the label, the scopes; never a token), `DisconnectOutside` takes the connection back (the token is revoked at the provider; a revoke that is not answered is tried again for up to a week).

**4. The workers of the app** ask for a token: `await tokens.AccessTokenAsync(person, "google", ct)` (`OutsideTokens`): null when the person is not connected or must connect again, an `OutsideException` when the provider could not be asked (back off). When the provider answers 401, `await tokens.RejectedAsync(person, "google", token, ct)` says `Retry` (ask for a token again, once) or `Reconnect` (the connection ended: stop for this person). Never log a token or put it in an address.

**5. When the app must do more than the base's services** (keep rows for the account, read its lists, drop them on another account): write its own service that calls `OutsideConnect.FinishAsync(caller, provider, client, ct)` / `DisconnectAsync` and then does its own work; the app's own tables reference `users` with `on delete cascade` (AUTH-12), and `OutsideStore.ForgetAsync(tx, person, provider, ct)` forgets the connection inside the app's own transaction. A deleted person's tokens are queued for revoking by a trigger. A revoke that a live connection of the same account has overtaken is dropped (a provider revokes by grant); in a request use `OutsideRevoker.TryRunDueAsync(person, ct)`, which never waits behind the worker.

**6. Test without any account** with the stand-in: in `Development` only, set `BASE_OUTSIDE_STANDIN` to the origin of the app (`http://localhost:8080`, or `1`) in the local Compose file for development or in a test; the provider's addresses become the stand-in's, only a client whose id starts with `standin-` (and the secret `standin-secret`) is taken, and `OutsideStandInState` (a singleton) lets a test change what the provider does (the account the next consent signs in, the scope it grants, no refresh token, a revoke or a refresh that fails once). Never name the variable in a Compose file of a deployment: a test of the base fails for it, and so should one of the app.

**Todo switches from its stopgap** (Todo's names on the left):

| Todo (stopgap) | base |
|---|---|
| `GoogleDoors` (`/google/connect`, `/google/callback`) | `/outside/google/connect`, `/outside/google/callback` (the redirect address in the console changes) |
| `GoogleStore` client rows (`google_client`) and `SaveGoogleClient` | `outside_clients` and `SaveOutsideClient` |
| `google_oauth_flow` and `GoogleFlow` | `outside_flows` and `OutsideRules.SessionHash/StateHash` (no code of the app) |
| `google_connection` tokens, `status`, `account_label` | `outside_accounts` (`state`, `account_label`); the sync's own columns (cursor, `next_sync_at`, `fail_streak`) stay in a table of the app that references `users` |
| `GoogleTokens.AccessAsync` | `OutsideTokens.AccessTokenAsync(person, "google", ct)`; a 401 goes to `RejectedAsync` |
| `GoogleClient.ExchangeCodeAsync/RefreshAsync/RevokeAsync`, `Pkce` | `OutsideClient` (the app keeps only its Tasks calls) |
| `GoogleRevoker`, `google_revoke_queue`, the trigger `google_person_deleted` | `OutsideRevoker`, `outside_revoke_queue`, `outside_person_deleted` (the app's trigger keeps deleting its own outbox rows) |
| `GoogleStandIn`, `GoogleStandInGuard`, `TODO_GOOGLE_STANDIN`, `StandInState` | `OutsideStandIn`, `OutsideStandInGuard`, `BASE_OUTSIDE_STANDIN`, `OutsideStandInState` |
| `FinishGoogle` | its own thin service around `OutsideConnect.FinishAsync` (it also reads the lists), or `FinishOutsideConnect` when nothing else is needed |
| `DisconnectGoogle` | `DisconnectOutside`, or its own service that deletes its rows and calls `OutsideStore.ForgetAsync(tx, ...)` |
| the check "another person holds one of the account's lists" | stays in the app: it is the app's own table; the hook can also fail (null) when the account cannot be told |

Move the existing rows by a migration of the app: `google_connection` to `outside_accounts` needs the tokens sealed again for the person (open with the old store, seal with `SecretBox` bound to the person's id: the same format, so the values are valid as they are when Todo used `SecretBox` bound to the user id, which it did), `google_client` to `outside_clients` (sealed for the provider's owner id, so enter the client again), `google_revoke_queue` rows with their provider `google`.

## The JSON door of a service, formats, counts in texts and the live channel (1.0, step 7d)

- **`[ServiceEndpoint("GET", "/api/v1/items")]`** on a service that something other than a page calls (a phone app): the host maps it with the guard of a page (session and permission; for a changing request the `Origin` of the app and `X-Base: 1`; a body of 64 KiB, more only behind the session; a step-up the service declares answers `403 stepup.needed` with its purpose). Input and output are JSON (`System.Text.Json`, camel case); a GET reads its input from the query. A path may carry route values (`/api/routes/{id}`): each is a whole segment that binds to the property of the same name (any case) of the input record, typed by it (string, `Guid`, whole numbers, `decimal`, `bool`, `DateOnly`, an enum by its name); a value that does not parse is a `404`, a body or query that names it too must carry the same value (else `400`), and a `{name}` with no such property stops the start. The list a test compares keeps the plain pattern (`PUT /api/routes/{id}`). An error is `{"error": code, "message": English, "fields": ...}`. A service of the area `Door` (`ServiceInfo.Door(op)`) runs only behind a key of `BaseAppOptions.Doors` (no cookie, no `Origin`); a `System` service is only called from inside and never mapped (the attribute on it stops the start). Every mapped address is on the list a test compares (`RawDoors`, `ServiceEndpoints.Declared`, `LiveStreams.Mapped`).
- **Formats:** `h.Num(1234.5, 1)`, `h.Compact(n)`, `h.Bytes(n)`, `h.Percent(f)`, `h.At(time)`, `h.On(time)`, `h.Clock(time)`, `h.Ago(time)`, `h.DayName(time)` write in the language of the request; the times are `<time datetime>` elements. They are in the zone of the person (below), and `datetime` stays UTC. `h.When(time)` is the same words as a string for a text with a moment in it (a frame that is made before the writer exists uses `new SayAt(key, "when", time)`). The words and patterns are the `fmt.*` texts (a new language is a text file). The pure functions are in `Format`.
- **Rates, durations and formats as strings (decisions 650, 651):** `h.Rate(bytesPerSecond)` writes `12 MB/s`, `h.Duration(span)` the largest whole unit, floored (`41 d`, German `41 Tg.`, `2 h`, `5 min`, `59 s`; a negative span is 0 s); the words are the texts `fmt.rate` and `fmt.dur.s`, `.m`, `.h`, `.d`. For a text value (`h.T("key", "n", value)`, a cell, an attribute) the class `Fmt` gives the same as strings: `Fmt.Number(ref h, v, decimals)`, `Percent(ref h, fraction, decimals)`, `Bytes`, `Rate`, `Duration`, `Compact`. `new Markup((ref Html h) => ...)` (`WriteTo`) is a part made of one function, for a cell or a few lines. **An app that had its own `Fmt.cs` and `Markup.cs` switches:** `Fmt.Gb(x)` + " GB" to `Fmt.Bytes(ref h, (long)(x * 1e9))`, `Fmt.Mb(x)` to `Fmt.Bytes(ref h, (long)(x * 1e6))`, `Fmt.Kb(x)` to `Fmt.Bytes(ref h, (long)(x * 1e3))`, `Fmt.Mbs(x)` to `Fmt.Rate(ref h, x * 1e6)`, `Fmt.Percent(v)` to `Fmt.Percent(ref h, v / 100)`, `Fmt.Percent1(v)` to `Fmt.Percent(ref h, v / 100, 1)`, `Fmt.Uptime(minutes)` to `h.Duration(TimeSpan.FromMinutes(m))` (the "–" for null stays the app's); then delete `Components/Fmt.cs` and `Components/Markup.cs`, and the app's `uptime.*` texts go.
- **Counts in texts:** `key.one` and `key.other` with `{n}`, written by `h.Plural("key", n)`. A key a server code chooses: `h.TryT("err." + code)` writes it and says whether there was one.
- **Table:** `OwnLine = true` on a column puts it on a line of its own in a phone row; groups (`new Table<R>(new TableGroups<R>(groups), columns, key)`), `Children` (a tree of two blocks), `Detail` (a row folds open, no script), `Active` (a switch column, one small form per row), `Off`; `Hideable = true` on a column lets the person hide it by a right click on the header, `Hidden = true` hides it at first (decision 445, kept per `Key` in the browser); `Live = new TableLive<R>(stream, row => id)` with `LiveKey` on a column makes its cells follow `LiveHub.PublishCell` (decision 446). See the catalogue.
- **Small parts:** `CopyText`, `DialogCols` in a `DialogCard` of size `'l'`, `page.Badge("/inbox", MenuBadge.Of(n))` (from what the page has read, no trip), `SettingsGroup` (drawn from `SettingField`s; `SettingsGroup.Read` gives the changes for `SaveInstallationSettings`).
- **Live stream:** `app.MapLiveStream("/api/live/items", "items.read", caller => "items:" + caller.UserId)` is a guarded `text/event-stream` (a session and the permission, `no-store`, a heartbeat, at most four per person, it ends after 15 minutes and the browser reconnects, and it gives the request's read connection back before it waits). What goes into it: `LiveHub.Publish(topic, name, data)`; `WriteNotifier.Subscribe` tells you after a committed write. In this process only: with several instances the news must cross by the database's `NOTIFY` and a `LISTEN` in each (not built).

## Parts and fields added after the pilot

- **Timeline:** an entry may have a title that is a link (`Href`), link buttons (`Actions`, an array of `TimelineAction`) and a part that folds open (`Detail`, any component; `DetailKey`, `DetailOpen`). The writer allocates nothing for them; the page allocates the array of an entry that has its own actions (or shares one `static` array) and the component of an entry that has a detail, and nothing for an entry that has neither. `TimelineAction(href, labelKey, icon, NewTab)`.
- **A line of several texts (1.0.1):** `TimelineEntry.TitleParts` and `MetaParts` take a `Words[]` joined by " · ": `Words.Key("dns.change.a", ("name", host))`, `Words.Count("changes", 3)` (`changes.one` / `changes.other`), `Words.Data(actor)` (data, encoded); a piece is always named, a plain string is not a piece, so data is never taken for a key. Parts win over the key, which wins over the plain text. A `ChartPoint` has `TitleKey` and `TitleValues` for the tip title (an hour from `{from}` and `{to}`), which wins over `Title`.
- **Words of the person's language where a component takes a string:** the page's `Define` has no text set, so a part takes a key. `Ring` has `LabelKey` and `TextKey` (`{value}` and `{max}` are filled in), `Meter` `TextKey`, `Spark` and `Avatar` `LabelKey`, a `TimelineEntry` `DayKey`, `TitleKey`, `MetaKey` and `BodyKey` (with `TitleValues` and `MetaValues` for words of the data in them); a key wins over the plain text next to it, which stays for words that come from data. A `FeedItem` takes `Words` for its title and second line (decision 599). Not done: `ChartSeries.Label` stays plain text (it is data, and the chart puts a series name into a sentence).
- **`PostButton`:** a form of one button for one item of a list (take back, resume, forget), with the session's token, optional hidden `Fields`, the button's own `Name` and `Value`, and `ConfirmHref`, the address of the page that asks first (a `Confirm` page): the button is then a link to it and nothing is posted from the list. In a list or a table call the static `PostButton.Write(ref h, action, labelKey, ...)` (or the one with a start, the id and an end for the address): no object and no string per item. `RowAction.Post` is the same form in the look of a table's action cell. `TickButton` and the table's switch are round or a switch by their look and stay what they are. `TickButton` takes `LabelValues` ("Tick off {title}"), a `DoneAction` (the address a done row posts to, a remove) and has a static `Write(ref h, action, done, labelKey, doneAction, labelValues, fields)` for a row.
- **Short date:** `h.ShortDate(day)` for a `DateOnly` and `h.ShortDate(moment)` for a `DateTimeOffset`: `Sun 22 Nov`, German `So., 22. Nov.`, with the year only when it is not this year; the names are the texts `fmt.weekday.1` to `7` and `fmt.month.1` to `12`.
- **A folder upload:** `new FileDrop(action, name) { Folder = true }`; the page reads the files with `UploadPaths.Read(c.Request.Form.Files, name, new UploadLimits(...))`, which refuses a path with `..`, a leading `/` or drive letter, `\`, control characters or empty segments, and a post past the caps. Join the path to your own folder and check it stays inside.
- **A photo from the phone's camera:** `new FileDrop(action, name) { Accept = "image/*", Capture = "environment" }` (or `"user"`) opens the camera instead of the chooser; other words throw.
- **A bar chart:** `new Chart(id, series, points) { Kind = ChartKind.Bars }` draws a group of vertical bars per point (one bar per series, side by side); `ChartKind.BarsHorizontal` draws a row per point. The scale is the highest single value. Default `ChartKind.Area` is the stacked area chart.
- **The phone's bar** (decision 470) is the same in both frames: way back, one title, the page's slot (`TopBarSlot`, now in the menu frame too) and a ⋮ menu with Notifications, Settings and the account. An app writes nothing for it.
- **A hint after a redirect with numbers and one link:** `PageResult.Redirect("/list", "list.moved", [("changed", 12), ("kept", 3)], new HintAction("/list/undo", "list.undo"))`; the text has `{changed}` and `{kept}`; only whole numbers (read back and checked, never words or data) and one path of this server. `ToolbarChip` takes a `TextKey` with `Values`, `CategoryPicker` takes `Fields`, `Confirm` takes `IconName` (a danger button has none unless you say `Ic.Trash`).
- **A hint with words:** `new FormControl(...).Hint("key", ("n", 80))` fills `{n}` in the text of the hint; the values are numbers or texts and the writer encodes them (`FormSelect.Hint` too).
- **Suggestions on a text field:** `new FormControl("host", "k", state).Suggestions(values)` writes a `<datalist id="<control id>-list">` with one option per value and `list` on the input; the person may still type anything. Values are encoded, an empty list writes nothing; two forms with a field of one name give each `.Id(...)` so the list ids differ. Text fields only.
- **A password with an eye, a six-digit code (1.3.1):** `new FormControl("password", "auth.password", Form, ControlKind.Password).Hints("new-password").Reveal()` adds a button that shows the typed password (script turns it on; without script it is the plain field). `new FormControl("code", "auth.code", Form).Code()` is ONE input for six digits (`autocomplete=one-time-code`, numeric keyboard, `maxlength=6`, a pattern) drawn big and centred; do not use it for a recovery code. The base's own pages show recovery codes once with Copy and a download link written by the server (the answer stays `no-store`).
- **A foot button that posts elsewhere:** `new Button("key") { FormId = id, FormAction = "/items/new?more=1" }`: the form's token goes with it, and only a path of this server is accepted (anything else throws).
- **The page head** wraps: a title that has no room beside its actions keeps its own line and the actions stand under it (a phone with two actions); when all fit, the actions stand at the right.
- **A table row without a switch or a check box:** `TableActive.Has` and `TableSelection.Choosable` (static lambdas); the row's cell stays empty and keeps its room, and `IsOn` is not asked for a row without a switch.
- **`NewTab`** on `LinkButton`, on a column's link (`Column.NewTab`, a click on the row follows it into a new tab), on `RowAction.Link` (`newTab: true`) and on a `TimelineAction` writes `target="_blank"` with `rel="noopener noreferrer"`; an unsafe address is still refused.
- **Settings in a read service:** `c.Sql.InstanceAsync(rules, c.Ct)` and `c.Sql.PersonAsync(rules, c.UserId, c.Ct)` (`SettingsRead`, with the `SettingRules` the service takes in its constructor) read the stored settings over the request's connection, only the declared keys, one statement. In a batch the service already makes: `batch.AddInstance()` or `batch.AddPerson(c.UserId)`, then `SettingsRead.Declared(rows, rules, scope)`. The base keeps no copy of the settings in memory (only the trusted proxies), so this is one statement, not a memory read; a service that needs them can be `Op.Read`.

## What the third pilot round added

- **A post without a form body** (no `Content-Type`, a type that is not a form's, an empty body) answers a calm 400 with the code `invalid`, for pages, raw doors and service endpoints alike; never a 500.
- **A page of several forms:** give each `Form` an `Id`; it then posts a hidden `_form`, the controls of the form that was posted show what was entered, the others keep their own starting values, and a failure that belongs to no field stands in the posted form. `Form.Value(name, start)` of a name the posted form did not send is `start`. Forms without ids behave as before.
- **`AuthCard`** (Base.Ui) is the card of the door, public: an app's own public page (signed in, go on; refused) writes `new AuthCard(AppMark.Of(options), "title.key", new T("line.key"), null, 0, 0, body...)`. The door's own pages use the same one.
- **`SettingsGroup`:** `SettingField.List(key, labelKey, maxItems, maxLength)` is one setting of several values, one to a line (a `TextList` rule); `SettingsGroup.Read(form, fields, rules, scope)` also asks the rule of each key, so every wrong field of the card is named at once and nothing is saved.
- **Settings under one Save (decision 432):** `SettingsGroup { Save = false }` leaves out its button (the page's pill saves: `new ActionBar { Pill = true, ... } ` with `new Button("common.save") { FormId = group.Id }`, so give the group an `Id`), `{ Card = false }` leaves out the card and its title. A page of several cards under ONE form is `new SettingsForm([new SettingsSection("title.key", fields) { NoteKey = "hint.key", NoteWords = [("n", "3")], NoteLinkKey = "link.key", NoteHref = "/other" }, ...], stored, c.Form, action)` (`Id` defaults to `SettingsForm.DefaultId`; `Save = true` adds a button at the end instead of the pill's): one form, one Save; read it with `SettingsGroup.Read(form, sections.SelectMany(s => s.Fields).ToList(), rules, scope)`. A `Deferred` in `TableStatus.Text` is drawn small by the kit (one short skeleton as high as the line); give the status `TextCh` (a multiple of 4, 4 to 60 characters) to reserve the width of the text that will come, so the bar does not move (SHELL-02); a table with row groups and columns that show `From` a width keeps the group's buttons and switch in the last visible cells. A status that is wholly deferred and brings its own button (text and action) counts the button's word in `TextCh`; the bar keeps the height of a small button (32 px) from the start, so nothing jumps.
- **`CheckList(name, labelKey, state, rows)`:** check boxes of a form under one name, with an error at the field; `CheckList.Read(form, name, rows)` and `TryRead` keep only values that were offered. `ChoiceTiles` shows its error at the field.
- **The walkthrough's pages file:** a line `403 /path` walks a page that answers that status on purpose; without the mark a 4xx is a fault. `walkthrough.sh --pictures <folder> "name=path" --full-page` pictures the whole page.
- **A table on a phone** keeps the row's main action (`RowKind.Main`) beside the row; the quiet icon buttons are left to the row's own page.
- **The sign-in has two steps (decision 417):** `/sign-in` takes name and password; a right password makes a pending step in a cookie (`PageResult.NextStep(to, token)`, read back by `PageContext.StepToken`, cleared by `PageResult.SignedIn` and `PageResult.StepEnded`) and `/sign-in/code` asks the code. An app changes nothing; a test that signs in through the pages posts to `/sign-in` and then to `/sign-in/code` with the cookie (`PageTestKit.SignInAsync`). `AccountService.LoginAsync(name, password, code, ...)` is both steps in one call for tests and tools.
- **A line under the sign-in card:** `BaseAppOptions.SignInHost` (`Func<HttpRequest, string?>`) answers a host name the app's own server made for this visit (from a cookie or memory of its own, never from the address as it stands); the card shows "Afterwards you go on to {host}" (`auth.go_on`) only for a plain host name, encoded. `PageContext.Request` is the request.
- **A live stream per thing:** `MapLiveStream(path, permission, call => topic, [LiveValue.OneOf / Id / Check ...])` takes the topic from route (`{host}` in the path) or query values the app declares; a value that fails its check is 404. `call.Language` is the language a page would use (a person with `system` gets the browser's). Still on the one list.
- **`LiveRegion(name, partAddress, stream, inner...)`:** a piece of the page asked again when `hub.PublishRegion(topic, name)` names it; the state at load is the page, only what changed is replaced, nothing is emptied. A `LiveFeed` and regions of one page share ONE connection per stream address (`stream.js`).
- **`LiveLog(label, lines) { Stream, DownloadHref }`:** the LogView with a bar (search, times, pause, download); each `hub.PublishLog(topic, text, time, level)` appends a line at the bottom (decision 447).
- **`NumberBox`** takes a text value (`new NumberBox(icon, "1.3 GB", label) { Change = new NumberChange("+12 %", ChangeDirection.Up, "warn") }`); **`Meter`** takes fractions (`new Meter(3.2, 10)`; the width stays a whole class).
- **A menu badge on every page:** register `IMenuBadges` (a singleton); the shell asks it for each place the person may open when the page gave none itself. It must answer from memory: no await, no database. A provider that throws shows no badge.
- **`Deferred`** goes up to 3200 px (steps of 40). **`FeedItem`** has `Href`, `MarkKey` and `At`; its title and second line are `Words` (its moment, shown in the viewer's zone). **`ChartSeries`** has `Tone` (`ok`, `warn`, `danger`, `neutral`); with script the legend keys of a `Chart` hide and show their layers.
- **`DayList` (1.0.2):** `Undated = r => r.Day is null` puts rows without a day in a last group "No date" (give them last; `NoDayKey` changes the label). `SelectInBar = true` leaves out the list's own "Select" and the page offers it in its bar: `new ActionBar(null, null, new DaySelectButton("day"), ...)` (the id is `DayList.Id`; the button needs script and is hidden without it).
- **A place with a fragment:** `new Place("/bookings#today", ...)`; the current place is matched on the path.
- **`Deferred` without script** shows a quiet card of its own height with one line and the link; nothing to do for the app.
- **`SpanChooser(path, current)`** with `BackSpans` (24 h, 7 d, 30 d, 90 d, 1 y, all; `span=` in the address, `Start(span, now)`), beside `PeriodStepper`.
- **An element of your own:** `Tag.Custom("app-tiles")` (a name with a dash, not `b-...`, checked once; make it in a static field).
- **A row with a text key:** `RowAction.Link/Post(ref h, start, "rule-name", end, ...)` and `TableActive<T>.ByKey(...)` take a key of letters, digits and dashes (encoded) besides a `Guid`.
- **When `Load` runs after a post:** `PageResult.Again`, `ShowAgain` and `From(error)` run `Load` once, after `Post`; `Render` runs none; `Redirect` leaves for a request that loads as a visit.

## The month grid and the files view (decision 413, templates `/timeline` and `/files`)

- **`MonthGrid(labelKey, period, today, days)`** is the month as a table: `days` is a `Dictionary<DateOnly, MonthDay>` the page makes from ONE read of the month (`new MonthDay(total, chips, href)`, chips are `MonthChip(text, muted)`), `Add = day => "/items/new?due=" + ...` makes an empty day a link, `FirstDay` and `MaxChips` change the week and the chips. Put it in a `Card` beside a `DayList` inside a `.mg-split` div (the grid in a `.mg-sticky` child) and choose the month with `new PeriodStepper(path, period) { Kinds = [PeriodKind.Month] }`; clamp a year the person cannot mean (`Period.FromQuery`, then a year range). Copy `samples/StartApp/Pages/Items/TimelinePage.cs` and `Service/Items/ReadMonthItems.cs` for an app whose things have a day.
- **The files page** has `?view=grid` and `?sort=name|size|date`; to show files in a grid of your own use `FileGrid` of `FileTile` (`Thumb` only for the types where `FileMenu.HasThumb(mediaType)`, `Actions = FileMenu.Of(entry, canShare, returnTo)`, `MetaPart = new AttachmentMeta(entry)`) and `FileSort.Apply` to order the entries.

## What the release candidate added

- **A person's time zone:** every time a page writes (`h.At`, `h.On`, `h.Clock`, `h.Ago`, `h.DayName`, `h.Moment`, `h.When`, `SayAt`) is in the person's zone; `<time datetime>` stays UTC. The zone is the person's own choice from a short list (`Zones.Offered`, the person setting `zone`, on the appearance card), or "as this device" (the default), or the installation's. A server cannot know a device's zone without script: a small element (`<b-zone>`, written by the shell on every page of a person on "as this device") posts the browser's zone once with the session's token when it differs from what the server knows (the person setting `zone_device`); without script, or until it has run, the installation's zone applies (the installation setting `zone` on `/settings/installation`, UTC until set). Everything is read in the caller's one statement, so a page asks for the zone with no trip. The zone data is the operating system's (`TimeZoneInfo`, `/usr/share/zoneinfo`; `InvariantGlobalization` does not affect it); the runtime image `mcr.microsoft.com/dotnet/aspnet:10.0` the template's Dockerfile uses has it. `Caller.Zone` and `Caller.DeviceZone` are the stored values, `Zones.For(caller)` the zone. The AI's day (`PersonZone`) is the same zone (a page takes it from the caller; a job of the app reads the settings once). Breaks: a time that an app wrote with `Html.MomentText` stays UTC (use `h.When`); `h.Moment` now writes a `<time>` in the zone and the language's date pattern (German: `30.11.2026 14:05`), no longer `2026-11-30 13:05` in UTC.
- **The pilot's findings:** the main action of a table row (`RowKind.Main`) is its icon on a phone (the text stays in a `btn-text` span for a screen reader and as the title), so a row keeps its first line; a first column that is content and cannot be short (an IPv6 address) says `Wrap = true` and breaks over lines instead of ending in dots (the default stays one line). `SettingsGroup.Id` is the form id of a card, for a page of several cards (`FormState.WasPosted(id)`: only the card that was sent shows what was entered and its failure). `SpanChooser.Spans` offers a subset, `BackSpan.Today` is the calendar day of the person's zone (`BackSpans.Start(span, now, zone)`; it is in no default offer) and `BackSpans.FromQuery(text, fallback, offered)` refuses a span that is not offered. A `TimelineEntry` has `At` (its moment, written in the person's zone at write time as the clock; with no `Day` or `DayKey` the day heading and the grouping come from it too) and `TitleValues` (the words of the data in a `TitleKey` text). `ChartSeries.Keyed("key")` names a series by a text key; the chart's sentence takes the key's words (`h.Plain(key)`).
- **Tree rows do not fold (closed, not built):** `Table.Children` shows the children of a row always. A fold would have to hide exactly the rows of one parent, and CSS can only do that for rows that share an ancestor with the parent's check box: that needs a `<tbody>` for each parent with its children, and a group already is a `<tbody>` (they cannot nest), so it would break groups; without that, a sibling selector hides the children of every later parent too, or only the first child, and a deeper level cannot be scoped at all. Script would be the way (a fold that hides rows by their level), and a fold of rows by script is what the page must not need (PAGE-01). A page that needs a fold shows the children on the row's own page (`Detail`, or a link), or uses `TableGroup` (a block folds as a whole).
- **A step-up is one button (decision 418, AUTH-15):** a service that names `StepUp` leads the person to `/confirm`, which shows the words `stepup.for.<purpose>` (give your purpose a text in both languages) and one button; no password, code or passkey is asked, and a step that spends the proof asks for a fresh press each time. The AI never presses it. An app changes nothing for this. **The button of the step is the confirmation (decision 465):** to make the person press once, put `Confirms = "<purpose>"` on the form that posts to the step (`new Form("/apps/install") { Confirms = "apps.install" }`, `new ConfirmDialog(...) { Confirms = "apps.uninstall" }`): the form then carries the purpose, and when it is posted from the page with the session's form token the framework counts the press as the confirmation of the service whose `StepUp` is that very purpose, for that request only (nothing stands in the session afterwards, another purpose is not allowed, a token, the hub's statement and an API call never press), writes the history line `stepup.confirmed` and runs the step; `/confirm` stays for a step that does not start from such a form. Rules for the page: the button names the action ("Install", "Uninstall", "Save"), the page shows what it does (the question or the words `stepup.for.<purpose>`), and one form posts to one step. The press is good for one call: a second call of the same purpose in the same post asks to confirm. A button in a table row says it with `new PostButton(...) { Confirms = "<purpose>" }`, `PostButton.WriteConfirming(ref h, purpose, ...)` or the last parameter of `RowAction.Post`. The steps of the base are all converted (decision 466); a page of yours that showed "confirm first" can drop the note and the link. A test that confirms by the button posts the form with the field `_confirms` (`StepUpRule.ButtonField`) and the token; a test that confirms by `/confirm` posts the page's own form (`purpose`, `next`, `resume`), no proof field.
- **Remember this device (decision 419, AUTH-18):** `/sign-in/code` has a box "Remember this device for 30 days"; ticked, a right code makes a device cookie (path `/sign-in`, `PageContext.DeviceToken`, `PageResult.SignedIn(..., deviceToken)`), and `/account` lists the devices with a button each. The first step then skips the code for a right password and a valid device of that person (`SignInBegun.Done`). An app changes nothing; `TestAccounts` takes a `RememberedDeviceStore` (`new AccountService(..., signInSteps, devices, ...)`, `new PeopleService(users, sessions, devices, ...)`).

## A browser library of someone else: vendor it (decision 420, CODE-06, SEC-02)

An app that needs a library in the browser (a terminal, a chart) copies its built files into the repository; there is no npm and no build step.

1. Put the files in `src/<App>/Vendor/<library>/` as the library publishes them (`xterm.js`, `xterm.css`, `addon-fit.js`), with a `VERSION` file (the version and where the files came from) and the library's `LICENSE`. Only `.js`, `.css` and `.woff2`, each at most 2 MiB; no html, svg or wasm. Update it by replacing the copy and the `VERSION`.
2. Embed them in the csproj (the base's own files and your page files are embedded the same way): `<EmbeddedResource Include="Vendor\**\*.js;Vendor\**\*.css;Vendor\**\*.woff2" LogicalName="assets/v/%(RecursiveDir)%(Filename)%(Extension)" />`. A name or type that is not allowed stops the start.
3. A page links them like its own files, in the order they must run: `h.Use("v/xterm/xterm.css"); h.Use("v/xterm/xterm.js"); h.Use("v/xterm/addon-fit.js");` and then its own `p/<Page>.js`. They come under `/a/<build id>/v/xterm/...` with the strict headers and long caching. A script of the library is a module script: a library that only sets a global (`Terminal`) works; one that needs `window` to be the top-level `this` does not.

If the library writes `<style>` elements (the DOM renderer of xterm does; its WebGL renderer does not), declare it on the page, `[Page("/terminal", "terminal.use", StyleNonce = true)]`. The answer then has `style-src-elem 'self' 'nonce-…'` with a new nonce each time, and `<meta name="style-nonce" content="…">`. The page's script reads it and gives it to the library, or sets it on every `<style>` made while the terminal opens:

```js
const nonce = document.querySelector('meta[name="style-nonce"]').content;
const make = document.createElement.bind(document);
document.createElement = (tag, o) => { const el = make(tag, o); if (String(tag).toLowerCase() === 'style') el.nonce = nonce; return el; };
const term = new Terminal({ cursorBlink: true });   // restore createElement after term.open(...) when it is done
```

`style` attributes made as markup and `script-src` stay blocked as on every page; `el.style.x = ...` in script is not a CSP matter. List the pages of your app that declare `StyleNonce` in a test, so none gets it by accident (see `VendorTests.Only_the_listed_pages_declare_the_style_nonce`).

## The settings menu, the action pill and the tags (decision 422, SHELL-01, KIT-05)

**Settings areas.** A place with `SettingsGroup` is an area of the settings; it is in no menu of places. On every page under your `Foot` place or an area, the side menu shows "Back to the app" and the areas the person may open instead of your places (`permission` and `Check` of a place work as always, and the page still checks its own, SEC-03):

```csharp
Places =
[
    new("/overview", "nav.overview", "activity", "items.read"),
    new("/settings", "settings.title", "sliders", Permissions.Session, Foot: true),              // the foot place: the first entry of the settings menu
    new("/settings/lists", "settings.lists", "list", "items.write", SettingsGroup: "settings.group.app", SubKey: "settings.lists_sub"),   // your own area
],
```

The base adds its own areas (Appearance, Account, AI, Installation, Connections, ...) in the groups "Personal" and "Installation". On a phone put `new SettingsAreas()` first on your `/settings` page: it is the tappable list of the areas, hidden from 900 px where the menu has them. Your area is a normal page: `page.Title(...)`, `SettingsBack.Apply` is for the base's own; use `page.Back("/settings")`.

**Action pill.** `new ActionBar(null, null, discard, save) { Pill = true }` is a round, soft pill at the bottom centre of the content with every action in it (also on a phone). The save button of a form that stands elsewhere names it:

```csharp
page.Add(new Card("settings.list", new Form("/settings", fields) { Id = "list-settings" }));
page.Add(new ActionBar(null, null,
    new LinkButton("/settings", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X },
    new Button("common.save") { FormId = "list-settings", IconName = Ic.Check }) { Pill = true });
```

A bar without `Pill` is as before: on a phone folded into the pill of the places ("+" and "..."). For a list with check boxes: `SelectionForm = "bulk-items"` (the id of the form the boxes belong to) and `SelectionActions = [new Button("common.delete", ButtonKind.QuietDanger) { FormId = "bulk-items", Name = "action", Value = "delete" }]`; with script the pill turns into "N selected, actions, clear" while a box is ticked, without script the pill stays and the form keeps its own bulk buttons.

**A gap around every tag (KIT-06).** A tag, badge, chip or pill never sits glued to a word: the kit parts write `h.Gap()` (one collapsible space) before themselves, and after when text may follow. A part of your own that writes such an element by hand starts with `h.Gap()` too; the walkthrough reports one that touches its neighbour.

**Tags.** `new Badge("state.open", "wait")` has its icon by itself (`ok` check-circle, `warn` alert, `danger` x-circle, `wait` clock, `no` pause, `info` info); a badge without a kind is a label and has none. `IconName` names another, `IconName = ""` takes it away. A column of tags is even with `Fixed = true` (or `Badge.Write(ref h, key, kind, fixedWidth: true)` in a cell); `StateTag` has `Fixed` too. **Tabs** (`Tabs`) are links in a pill track, the active tab raised; no script.

## The patterns of the family sheet: dialog over the page, undo, confirm, details (decisions 483 to 490)

**A dialog over the page (decision 483, P3).** A link whose address is a dialog page (a `DialogCard`) is marked `Dialog = true` (`LinkButton`, `MenuItem.Link(..., dialog: true)`; the choosing of rows: `TableSelection { Dialog = true }`). With script (`DialogHost.js`) a click fetches that address (this origin only, `DialogUrl.js`), takes the card out of the answer and shows it as a modal `<dialog>` over the page; the form posts by fetch; on success the page underneath loads again in place (and the toast of the redirect shows there), or, when that page is gone (the entry was deleted on its own page), the person goes where the redirect says; a card that comes back (a mistake in a field) replaces the dialog. Without script the same address is a page of the shell. A dialog opened by its address posts the same way and replaces its history entry, so Back never returns to a saved form. The page that answers a post needs nothing: `PageResult.Redirect(...)` as before.

**The bin and Undo (decision 484, P4).** A table that has a bin has `user_id` and `deleted_at timestamptz` and every read says `deleted_at is null`; `Bin.DeleteAsync`/`RestoreAsync`/`PurgeAsync` do the three steps (the table name is the app's, checked), `services.AddBinPurge("my_table")` runs the purge hourly. A step that can be undone is posted at once; the page answers `PageResult.Redirect(next, "hint.deleted", action: new HintAction("/items/{id}/undo", "common.undo", Post: true), item: new HintItem("item", id))`, and the undo page calls `Bin.RestoreAsync` (404 for another person's row and for one older than 30 days). The toast waits while a pointer or a key is on it and goes after about 8 seconds. Texts say what happened ("Entry deleted"), never just "Saved". **A toast that names its thing (decision 571).** `item: new HintItem("item", id)` puts only a kind and an id into the hint cookie (never a word of the thing). The app registers `services.AddScoped<IHintNames, MyNames>()`; `NameOf(kind, id, caller, ct)` returns the title only if this caller may read it, through the app's own read service (for an entry just deleted it reads the bin row), else null. The page that shows the hint asks it once, cuts the name to 40 characters (the last "…") and writes it as text where the hint's text has `{name}` ("Entry “{name}” deleted"). Without a name (no `IHintNames`, null, an error) the text `<key>.plain` is shown (`hint.deleted.plain`: "Entry deleted"); a text with `{name}` and no `.plain` text writes nothing, so give both.

**A bin for rows of a household or a team (decision 585).** Name the owner column and pass the keys the caller may act for: `Bin.DeleteAsync(tx, "home_items", id, "owner_key", callerHouseholds, now, ct)` and `Bin.RestoreAsync(...)` alike. A row whose key is not in the list is not found (false); an empty list touches nothing. The rest (the 30 days, `AddBinPurge`) is as above.

**Asking before what cannot be undone (decision 485).** `Confirm` and `ConfirmDialog` are the small dialog; `Confirm.TitleValues` names the thing in the title ("Delete {n} entries for good?"), the button names the action (`common.delete_for_good`). A bulk form marked `TableSelection { Dialog = true }` shows it over the list.

**Details on their own page (decision 486, UI-22).** A table without `Panel` follows a row's link: the item's page shows the facts and, in one row (`.actions-row`), its actions with Delete at the right. `SidePanel` is for lists a person switches through often. A detail page that can be opened from more than one place names the one the person came from: `page.Place("/today")` after it checked `from` itself (decision 570). The shell marks that place in the pill, the side list and the desk window only when this person may see it; any other value is ignored, so the longest matching path holds the page as before.

**The person menu (decision 487, UI-14).** The foot of the side menu holds the settings place and a person button that opens `#foot-menu` (a popover): Account, Look, Sign out.

**Settings inside the app's menu (decision 488, UI-12).** An app's `/settings` page writes `new SettingsAreas()` (the areas as sections, personal first, then Administration); a place can stand under another one (`Place.Parent`); a page under the settings gets the way back to `/settings` from the frame; `new ActionBar(...) { Pill = true, ShowOnChangeOf = "form-id" }` shows Save and Cancel only after a change.

**Page actions in the head on a computer (decision 489).** `new ActionBar(...) { Pill = true, InHeadWide = true }`: on a computer its own actions are written in the page head at the right of the title and the bar floats only while rows are chosen; on a phone the pill and its round button stay.

**The foot of a dialog (decision 490).** Delete as a danger button in the first group of the foot, Cancel and the main button in the second: one row on every width.

## A round mark in a form: colour and symbol (decision 680, KIT-01)

For a thing that carries a small round mark (a category, a collection): `new MarkChoice(state, symbols, color, icon)` in the form writes two radio rows, the ten category colours and the app's symbols, "none" first in each, with no script. `symbols` is the app's list (sorted by the app; every name must be in the icon sprite, else the page's write throws); `color` is `"0"` to `"9"` or empty and `icon` a symbol or empty. After a failed post the part shows what was entered. The post names are `MarkChoice.ColorName` (`color`) and `MarkChoice.IconName` (`icon`).

```csharp
new MarkChoice(state, CategoryDefaults.Symbols.Order(StringComparer.Ordinal).ToList(), c?.Color?.ToString(CultureInfo.InvariantCulture) ?? "", c?.Icon ?? "")
// when the form is posted:
var (colour, icon, valid) = MarkChoice.Read(form, symbols);   // colour null = none, icon null = none
if (!valid) return /* the page's own error, FORM-02 */;
```

**Symbols alone (no colour):** `new MarkChoice(state, symbols, icon: current).SymbolsOnly("icon", "myapp.icon.label").NoneShows("terminal")` writes only the symbol row; it posts under the given name, the row is named by the given text key, and the "none" button shows the given symbol (still posting empty, for "the kind's icon"). Read with `MarkChoice.ReadSymbol(form, symbols, "icon")` (`(Icon, Valid)`; a name outside `symbols` is not valid).

*An app that has its own copy (Finanzen) switches over:* use the line above on its three pages (categories, collections, merchants), call `MarkChoice.Read` where each page reads the post, then delete `Components/MarkChoice.cs`, the four `.swatch-dot.swatch-cat / .none / .swatch-symbol` lines of `app.css` and its `mark.color`, `mark.symbol`, `mark.none` texts.

## An item bar over the pages of one thing (decision 652)

**`ItemBar`** is the bar over the pages that belong to one item (a machine, a site, a drive): the switch between the items, a line of what the item is, the Live mark and a few icon buttons. All parts are optional and an empty part is not written.

```csharp
new ItemBar
{
    Switch = new Chips("machine.switch", items.Select(m => new Chip(path + "?host=" + m.Id, null, m.Id == current.Id, m.Name, "monitor")).ToArray()),
    Facts = [new BarFact("mb.cores", ("n", "8")), new BarFact("mb.memory", ("gb", "16"))],   // a wrapped line, hidden below 900 px
    Live = true,                                                                              // a dot and the word bar.live
    Buttons = [new BarButton("/soon/restart", "refresh", "mb.restart")],                      // links; label and tip from the key
}
```

- **Without a switch** (the page of all items): `NameIcon = "monitor"`, `Name = new BarFact("mb.all", ("n", "3"))` and `Summary = new BarFact("mb.count", ...)`; the summary is the one fact that stays on a phone, right after the name.
- **The words are the app's** (`BarFact(key, (name, value)...)`: every value is encoded). The base brings only `bar.live`.
- **The switch is links** (`Chips`), so it works without script; the bar adds no script.
- **Look:** the Live dot is a static mark in `--ok`, never colour alone (the word stands next to it); the buttons are 44 px on a phone (MOBILE-01).
- **Rechner's change:** `MachineBar` builds an `ItemBar` (`Switch` = the chips it built, `Facts` = the `mb.*` items as `BarFact`, `Summary` = `mb.count`, `Name` = `mb.all` with the icon `monitor`, `Live` as before, `Buttons` = restart and shut down); `Components/MachineBar.cs` stays only as the app's mapper from `Machines` to an `ItemBar`, its stopgap comment and markup go, and `.mbar` and `.mb-*` leave its `app.css` (the base has `.item-bar` and `.ib-*`).

## A long job on its page: `JobPanel` (decision 679)

`JobPanel(JobProgress? job, string then, string retry)` shows a long job: while it runs the step in words and "n of m" with a bar, when done the way on (`then`), when failed the reason (`err.<Error>` when the text exists, else `err.failed`) and "try again" (`retry`), when gone (state not `running`, `done` or `failed`) a way to start again. `then` and `retry` must be paths of this server (`ArgumentException` otherwise). `JobProgress(State, Step, Done, Total, Error)` is what the page reads; the registry of jobs stays the app's.

- **The step text is the app's:** key `StepPrefix + step` (`StepPrefix` default `job.step.`), and `+ ".n"` with `{done}` and `{total}` when `Total > 0`. The base ships only `job.step.starting` (no step given); the app drops its own copy of that key and keeps the others.
- **Live:** `JobPanel.Region(name, partAddress, stream, job, then, retry)` is a `LiveRegion` around the panel; the app's part at `partAddress` answers `new JobPanel(...)`, the registry calls `hub.PublishRegion(topic, name)` when a step moves. The panel is written inside a `<b-job>` element (`JobPanel.js`, no shadow DOM): a new one that says `done` reloads the page (one that was there at load does not), one that says `running` asks its region every 3 seconds, so a lost stream costs seconds only. Without script `NoScriptRefresh(3)` (inside `noscript`, 2 to 60 s) refreshes the page; its `meta` sits in the body on purpose: browsers honour it there, and it is only for no-script. `Region` refuses a null or empty stream (the region would never update), and a job without a step shows the base's `job.step.starting` whatever the `StepPrefix`.
- **The switch of an app that had its own panel** (Finanzen): `JobView` -> `JobProgress(State, Step, Done, Total, Error)`; `JobAddress.Region(id, view, then, retry)` -> `JobPanel.Region(JobRegistry.Region, "/jobs/panel?job=...&then=...&retry=...", "/api/live/jobs", progress, then, retry)`; the app's `JobPart` keeps its address and `Define()` returns the base `JobPanel`; delete the app's `JobPanel` and `NoScriptRefresh` classes, `Pages/JobPanel.js` and `.css`, and the texts `job.title`, `job.done`, `job.go_on`, `job.retry`, `job.gone`, `job.progress`, `job.meter`, `job.leave` and `job.step.starting` (keep the other `job.step.*`). The part's `TitleKey` then needs a text of the app's own.

## Small parts that apps had copied (decisions 582 to 584)

Three helpers the apps wrote themselves because the base kept nothing of the kind.

- **A secret of your own row (decision 582).** Inject `RowSecret` (registered by the base): `Seal("mail_accounts", rowId, plain)` gives the text for the column, `Open("mail_accounts", rowId, stored)` gives the secret back, or null when it was sealed for another table or row, with another key, or has been changed. It is `SecretBox` with the owner id derived from the table and the row, nothing else; name the table (and the column, `"mail_accounts.token"`) exactly the same way at both ends, and never change a row's id.
- **Text that looks the same (decision 583).** `TextFold.Fold(text)` (`Base.Core`) makes two texts equal that differ only in full-width letters, ligatures or a letter + combining mark: `TextFold.Fold("tu\u0308r") == "tür"`. Works with `InvariantGlobalization`, where `string.Normalize` does not; case is kept, so compare with `OrdinalIgnoreCase` when it should not count.
- **One read for a request and a write (decision 584).** Write a read as `static async Task<Row> ReadAsync(ISqlRead sql, Guid id, CancellationToken ct)` using `sql.QueryAsync(...)` and `sql.Batch()`; call it with the `SqlScope` of a page (`c.Sql` of a read service) or the `SqlTx` of a write (`c.Tx`). This is a convention for read functions, not a guard: the interface has no `ExecAsync`, but `QueryAsync` can still run a `delete ... returning`, so keep a read function to reads.
