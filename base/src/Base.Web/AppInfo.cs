using System.Reflection;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web.Settings;

namespace Base.Web;

/// <summary>The groups of the base's own pages an app may leave out (1.0).</summary>
[Flags]
public enum BasePageSet
{
    None = 0,
    /// <summary>The account of the person: password, authenticator, devices and the history (<c>/account</c>).</summary>
    Account = 1,
    /// <summary>The people of the app and the invitation behind a link (<c>/people</c>, <c>/invite</c>).</summary>
    People = 2,
    /// <summary>The settings every app has: the person's appearance and the installation's settings (<c>/settings/appearance</c>, <c>/settings/installation</c>).</summary>
    Settings = 4,
    /// <summary>The AI through the hub or at its own address: the cards of it on <c>/settings/connections</c> and the page <c>/settings/ai</c>. An app that is itself the AI gateway leaves it out (the hub's sign-in card stays; the app's own <c>AiCard</c> and pages are the app's to leave out).</summary>
    Ai = 8,
    All = Account | People | Settings | Ai,
}

/// <summary>The groups of the base's pages the app shows (for the pages that adapt to it).</summary>
internal sealed record ShownPages(BasePageSet Set);

/// <summary>What an app tells the base about itself.</summary>
/// <param name="Id">Short technical name (lower case, digits, dash): names the session cookie, so two apps on one host do not collide.</param>
/// <param name="Name">The name people see; also shown by authenticator apps.</param>
/// <param name="Assembly">The app's own library: its version is the version of the app.</param>
public sealed record BaseAppOptions(string Id, string Name, Assembly Assembly)
{
    /// <summary>
    /// The name a person reads, per language (decision 994), e.g. <c>new Localized("Machines", "Rechner")</c>. Null (the default): <see cref="Name"/> everywhere, nothing changes. <see cref="Name"/> stays the one name of the app where it is an identity or no person's language
    /// is known (authenticator and passkey issuer, logs, history, the tool door, the connect ask, the service worker, file names). Each text is checked at start like <see cref="Name"/>.
    /// </summary>
    public Localized? LocalName { get; init; }

    /// <summary>The name in a language (the page's): the local name of that language, else <see cref="Name"/>.</summary>
    public string NameFor(string lang) => lang switch { "en" => LocalName?.En, "de" => LocalName?.De, _ => null } ?? Name;

    /// <summary>
    /// The languages of the app (decision 561): German and English, which stay complete in every texts file. An app adds one (<c>"id"</c>) here and ships <c>texts/id.txt</c> with the keys it has a translation for: a key that file lacks reads as English, and
    /// the app stops at start when it lists a language without that file. The person's choice, the language cookie and the browser's <c>Accept-Language</c> pick only among these. Each language needs the text <c>lang.&lt;code&gt;</c> (its own name) in de and en.
    /// </summary>
    public IReadOnlyList<string> Languages { get; init; } = ["de", "en"];

    /// <summary>
    /// Further assemblies whose parts the base finds exactly like the app's own (decision 791): their services, pages and parts, texts (<c>texts/de.txt</c>, <c>texts/en.txt</c>), embedded files (<c>assets/...</c>) and tools. The order is the base, then these in list order, then the app.
    /// A page path, a service or a tool name or a file path that two assemblies both have, and a text key that two parts both have, stops the start with a message naming both. A text key of the app that is also a part's needs <c>#! override</c> on the line above it,
    /// as any text that replaces an earlier one. Migrations are not scanned: the app names the migration sets of a part in <see cref="Migrations"/>. Default empty: nothing changes.
    /// </summary>
    public IReadOnlyList<Assembly> PartAssemblies { get; init; } = [];

    /// <summary>The app's own numbered SQL scripts; they run after those of the base.</summary>
    public IReadOnlyList<MigrationSet> Migrations { get; init; } = [];

    /// <summary>
    /// The table that remembers the applied scripts. Only an app that already owns a table named <c>schema_migrations</c> with other columns sets this
    /// (a plain identifier: letters, digits, underscore). Apps made by <c>new-app.sh</c> keep the default.
    /// </summary>
    public string MigrationTable { get; init; } = Migrator.DefaultTable;

    /// <summary>
    /// A step of the app that runs right before the base applies pending migrations, for example a backup. It gets the ids of the scripts that are pending (the base's own and the app's, in the order they run).
    /// Called once per start, under the advisory lock of the migrator (so no second copy of the app migrates meanwhile), and only when at least one script is pending: a start with an up-to-date database does not call it.
    /// An exception (of any kind, wrapped in an <see cref="InvalidOperationException"/>) stops the start at once and nothing is applied; the start's retry for an unreachable database never calls the step twice. On a first install the step runs on an empty database (every script is pending). Not called by a restore (the restore runs in its own transaction).
    /// Null (the default): no step.
    /// </summary>
    public Func<IReadOnlyList<string>, CancellationToken, Task>? BeforeMigrations { get; init; }

    /// <summary>
    /// A step of the app that runs at every start right after the migrations, before the base looks whether anybody can sign in: an app brings its people in here, so the first setup code is logged only when there is still nobody.
    /// It runs outside the lock of the migrations and before the emergency access is looked at. An exception stops the start, so a step that always throws closes that way back too. Null (the default): no step.
    /// </summary>
    public Func<Task>? AfterMigrations { get; init; }

    /// <summary>
    /// An own schema for everything the base and the app's migrations create: the history table, the accounts, the settings and the app's own scripts. Null (the default) leaves things as they were: the schema of the connection (<c>public</c>).
    /// Only an app whose database already holds tables of its own sets this, so the base's tables stay out of their way. A plain lower-case identifier (not <c>public</c>, not <c>pg_*</c>), checked at the start.
    /// It becomes the Search Path of every connection the base opens, and the base creates it before the migrations when it is missing; a connection string that names another Search Path stops the start.
    /// The app's own SQL then sees only that schema: a table of the app in <c>public</c> must be named <c>public.name</c> there.
    /// </summary>
    public string? Schema { get; init; }

    /// <summary>
    /// The data folder when the environment variable <c>BASE_DATA</c> is not set: the bytes of the files, the made secret key, <c>install.json</c> and the file <c>emergency</c>. Default <c>data</c>. For a host that had a folder of its own before it served base.
    /// </summary>
    public string DataFolder { get; init; } = "data";

    /// <summary>
    /// The most connections EACH of base's two database pools (one writes, one reads) opens, so base takes at most twice this. Null (the default): the driver's 100 each. A <c>Maximum Pool Size</c> in <c>BASE_DB</c> wins.
    /// For a host that shares its PostgreSQL with pools of its own.
    /// </summary>
    public int? PoolSize { get; init; }

    /// <summary>
    /// How long a person imported with an old password hash (<c>PeopleImport</c>, decision 757) can still move over by signing in with it: from the import, 30 days by default (between a moment and ten years). After that the old hash is refused as any wrong password is,
    /// and the person becomes an invited one: an administrator sends an invitation. Only an app that imports people sets this.
    /// </summary>
    public TimeSpan? ImportValidFor { get; init; }

    /// <summary>
    /// Whether the second factor is the person's choice or the app's rule (AUTH-06, the owner's decision of 17 Dec, decision 789). <see cref="SecondFactorMode.Optional"/> (the default): a right name and password alone sign a person in who has set no authenticator up, every role, administrators too (AUTH-05 limits,
    /// AUTH-08 alike answers and the history stay); a person who has an authenticator is still asked for its code; the invitation offers a passkey first and an authenticator only as a step that can be left for later; a person can add an authenticator in the account and take it away again with the current
    /// password. A passkey is a way in of its own and needs no password. An administrator who has a password alone gets a notice, never a block. <see cref="SecondFactorMode.Required"/>: the second factor is always part of the sign-in (the behaviour before 2.0.1): a password alone opens nothing, the authenticator
    /// step of an invitation cannot be left out and the last factor cannot be taken away. Remembered devices (AUTH-18) are unchanged. An app that keeps the default accepts that a stolen password opens an account that has no second factor.
    /// </summary>
    public SecondFactorMode SecondFactor { get; init; } = SecondFactorMode.Optional;

    /// <summary>The second factor is the person's choice here (<see cref="SecondFactor"/> is Optional), the one question the pages ask.</summary>
    public bool SecondFactorOptional => SecondFactor == SecondFactorMode.Optional;

    /// <summary>
    /// Several accounts signed in on one browser, with a quick switch between them (decision 1156): "Switch account" in the person's menu, the page <c>/account-switch</c> and the cookie <c>&lt;app&gt;_kept</c>. Each account signed in once with its own password or passkey; at most four are kept
    /// besides the active one. A kept session answers no request. An app that gave something to others per session registers an <see cref="Base.Accounts.IAccountSwitch"/>. False (default): neither cookie nor page nor key.
    /// </summary>
    public bool SeveralAccounts { get; init; }

    /// <summary>
    /// Own doors: path prefixes under /api that the app protects itself, for a device or another app with a key instead of a person with a session (SEC-07).
    /// Empty for most apps.
    /// </summary>
    public IReadOnlyList<ApiDoor> Doors { get; init; } = [];

    /// <summary>
    /// The app's own scopes of access tokens (decision 1088): a key with one of them opens the app's doors of that scope (<see cref="KeyDoor"/>, a <see cref="RawDoors"/> entry with <see cref="DoorProof.ScopedKey"/>) and nothing else. Empty for most apps.
    /// </summary>
    public IReadOnlyList<TokenScope> TokenScopes { get; init; } = [];

    /// <summary>
    /// The endpoints the app maps itself that are no page and no service (a sign-in centre's <c>/oidc/token</c>, a hook another server posts to), each with the proof it answers by instead of a session (SEC-03, SEC-07; decision 400). They join the base's list
    /// (<see cref="RawDoors.Of"/>), so there is ONE list that a test of the host compares with the endpoints it really maps; the base maps nothing for them and checks only the declaration at the start (<see cref="RawDoors.Check"/>), and an own door
    /// (<see cref="Doors"/>) may not cover one of them. Empty for most apps.
    /// </summary>
    public IReadOnlyList<RawDoor> RawDoors { get; init; } = [];

    /// <summary>
    /// The custom schemes of the native apps a sign-in may be handed back to (decision 587), named ONCE here: <c>["junotes"]</c> lets a page answer <see cref="PageResult.HandBack"/> with <c>junotes://paired?code=...&amp;state=...</c>. Any other scheme is a mistake of the
    /// code (the answer is a 500 and a line in the log); a scheme on the short list of web, browser and dangerous ones (<c>http</c>, <c>javascript</c>, <c>data</c>, <c>ssh</c>, <c>smb</c> ...) or one of the wrong shape stops the start. Empty for most apps.
    /// </summary>
    public IReadOnlyList<string> HandBackSchemes { get; init; } = [];

    /// <summary>
    /// The app takes people in by itself (decision 401, AUTH-11): the setting <c>people.registration</c> (an administrator invites, members may invite too, anybody may ask and an administrator approves, anybody may register; mode 1 until an administrator chooses), <c>/register</c>, <c>/people/invite</c> for a member and the approval on
    /// the people pages exist only when this is set. <see cref="RegistrationOptions.Role"/> is the role of a person who comes in that way. For an app whose accounts are local; an ordinary app with a hub keeps the hub's flow. The app's hook (<see cref="IRegistrationHook"/>, registered in the services) writes its own rows in the same transaction.
    /// </summary>
    public RegistrationOptions? Registration { get; init; }

    /// <summary>
    /// The app tells people things through the hub (CONTRACT-04, decision 404): its code calls <see cref="HubMessages.QueueAsync"/> inside its writes, a background service sends the outbox to the hub's message door, and the connect page offers the tick for
    /// the right <c>notify</c> (which asks for the sign-in through the hub with it: the hub writes only to people who hold a role in this app). Off by default: an app that does not send has no worker, no tick and no card, and a call to
    /// <see cref="HubMessages.QueueAsync"/> is refused. The hub's scope <c>notify</c> is the right this app holds at the hub to SEND; it is not <see cref="ConnectScope.Notify"/>, the right a hub would be given to READ this app's notifications (decision 399, not built).
    /// </summary>
    public bool SendsHubMessages { get; init; }

    /// <summary>
    /// The app uses the durable job queue (decision 739): its code calls <see cref="Jobs.QueueAsync"/> inside its writes, registers an <see cref="IJobHandler"/> per kind of job in the services, and a background service (<see cref="JobWorker"/>) runs the due jobs one at a time,
    /// retries them with a back-off and takes a job again that was cut off by a restart. Off by default: an app that does not use the queue has no worker, never touches the table <c>jobs</c> (the migration creates it empty) and a call to <see cref="Jobs.QueueAsync"/> is refused.
    /// </summary>
    public bool UsesJobs { get; init; }

    /// <summary>
    /// The extra rights this app may ask the hub (JulOS) for, beside the ones every app knows (<c>ai</c>, <c>signin</c>, <c>notify</c>), e.g. <c>["vault", "hosts"]</c> (decision 416). There is ONE connection to the hub and it carries all its rights: the
    /// page <c>/settings/connect</c> shows one tick per name (the text <c>linkto.want.&lt;name&gt;</c> of the app's texts when it has one, else the name), the start accepts for the hub only these and the built-in ones, and the hub's key
    /// (<see cref="Base.Accounts.AppConnections.GetAsync"/> of the hub's origin) holds the granted ones. Each name is a scope name (<see cref="Base.Accounts.ConnectRules.ScopeNameOk"/>), none of the built-in ones, no duplicate; a wrong list stops the start. Empty by default.
    /// </summary>
    public IReadOnlyList<string> HubScopes { get; init; } = [];

    /// <summary>
    /// The app tells the hub about its own crashes and server errors (decision 784), with nothing personal in them: an exception in a request, an answer with a status of 500 or more and an exception in a hosted worker become a report
    /// (<see cref="ErrorReport"/>: type, own frames, route template, no message), grouped by fingerprint in memory and sent every 60 seconds to <c>POST {hub}/api/apps/errors</c> while the app is connected to a hub whose key carries the right
    /// <c>report</c> (asked for with the connect, no tick). On by default; off, or without a link, nothing is caught, kept or sent.
    /// </summary>
    public bool ErrorReports { get; init; } = true;

    /// <summary>
    /// A person of the hub whom this app does not know is asked first whether they have an account here, so that no empty twin of an older account is made (<see cref="IHubJoinProof"/> and docs/SIGN-IN-WITH-HUB.md). For an app whose accounts are not all joined yet. Off by default: then such a person is made at once, unless the
    /// browser already proves an account that can be joined (then the app asks that one question).
    /// </summary>
    public bool HubAsksFirst { get; init; }

    /// <summary>The app's own settings (the base brings language, light or dark and the trusted proxies).</summary>
    public IReadOnlyList<SettingRule> Settings { get; init; } = [];

    /// <summary>
    /// A line under the sign-in card for one visit ("Afterwards you go on to {host}"): the app answers with a HOST NAME its own server made for this visit (from a cookie it set, a memory of its own; NEVER from the address as it stands: the
    /// sign-in page does not trust the address for what it says). The text is the fixed key <c>auth.go_on</c>; the host is written encoded, and only a plain host name (letters, digits, dots, dashes, an optional port) is shown at all, anything else is
    /// dropped. Null: no line. The call must be quick and in memory (the page waits for it).
    /// </summary>
    public Func<Microsoft.AspNetCore.Http.HttpRequest, string?>? SignInHost { get; init; }

    /// <summary>
    /// For an app that is itself a hub (decision 759): the local paths whose pages a popup passes that an app in a cross-site frame of this hub's desktop opened, for example its authorize path (<c>"/oidc/authorize"</c>). The sign-in page whose <c>next</c> and the page that goes on to a target
    /// (<c>GoOn</c>) begin with one of them send <c>Cross-Origin-Opener-Policy: unsafe-none</c>, so the popup keeps its opener; every other page keeps <c>same-origin</c>. Plain local paths without query; a wrong one stops the start. Default empty.
    /// </summary>
    public IReadOnlyList<string> OpenerPaths { get; init; } = [];

    /// <summary>What the app is, in a sentence people read (English required, German expected). The app's name when not given.</summary>
    public Localized? Description { get; init; }

    /// <summary>The icon of the app: a name from the icon file of the base (<c>Base.Ui/Kit/icons.svg</c>).</summary>
    public string Icon { get; init; } = "grid";

    /// <summary>
    /// Opt-in to the designed JulOS icons: the id of the app's set (for example <c>"finance"</c>; ids: julos, ai, to-do, school, mail, calendar, caddy, docker, pages, jularr, remote, nas, hosts, receipts,
    /// salary, purchases, products, photos, cookbook, health, life, meter, home, renovate, piano, kata, finance, files, paper, icon-studio). Default null: the icon is drawn from <see cref="Icon"/> as before.
    /// With an id the base serves that set at <c>/icon.svg</c>, <c>/icon-maskable.svg</c>, <c>/icon-192.png</c>, <c>/icon-512.png</c>, <c>/icon-maskable-512.png</c> and <c>/apple-touch-icon.png</c>, plus the small favicons
    /// <c>/favicon.svg</c>, <c>/favicon-32.png</c> and <c>/favicon.ico</c>, and the pages link them. Only the app's own set is embedded: the app's <c>Directory.Build.props</c> must name the same id,
    /// <c>&lt;BaseAppIcon&gt;finance&lt;/BaseAppIcon&gt;</c>; an id that is not embedded stops the start. A file of the same name in the app's <c>wwwroot</c> still wins.
    /// </summary>
    public string? AppIcon { get; init; }

    /// <summary>
    /// Opt-in: serve the pictures of the family's apps at <c>/base/app-pictures/{id}.svg</c> for a page that lists other apps (<see cref="Base.Web.AppPictures.Href"/>). Only the sets embedded by the MSBuild property
    /// <c>BaseAppIcon</c> answer (name several: <c>&lt;BaseAppIcon&gt;hosts;finance;mail&lt;/BaseAppIcon&gt;</c>). Anonymous like the app's own icons. Default false.
    /// </summary>
    public bool AppPictures { get; init; }

    /// <summary>
    /// The places of the app's menu (SHELL-01): path, text key, icon, permission. A place the signed-in person may not open is not shown; the place with <c>Foot</c> is the
    /// settings (in the person menu and at the bottom of the side list). Empty means a shell without places.
    /// </summary>
    public IReadOnlyList<Base.Ui.Place> Places { get; init; } = [];

    /// <summary>The icon pack of the whole app, named once (KIT-01): <c>outline</c> (the default) or <c>filled</c>. The two are never mixed on a page.</summary>
    public string IconPack { get; init; } = "outline";

    /// <summary>
    /// The look of the app apart from its colour (COLOR-01): the radius, the density, the elevation and the font, each a named value; the server writes them as attributes on <c>&lt;html&gt;</c> of every page and <c>Kit/tokens.css</c> turns them into tokens.
    /// The default is the "Airy" look of base 1.x. A person may choose their own density on the settings page; it wins over the app's.
    /// </summary>
    public Base.Ui.Look Look { get; init; } = Base.Ui.Look.Default;

    /// <summary>The colour of the app as an angle on the colour wheel (0 to 359): the same number as <c>--accent-hue</c> in its stylesheet (COLOR-01).</summary>
    public int AccentHue { get; init; } = 250;

    /// <summary>
    /// The colour of the app as a colour <c>#rrggbb</c>: the same as <c>--accent-color</c> in its stylesheet, when the app names a colour and not only a hue. The icon and the
    /// theme colour of the installed app come from it (else from <see cref="AccentHue"/>).
    /// </summary>
    public string? AccentColor { get; init; }

    /// <summary>
    /// The app can be installed on a phone or a computer (1.0): its pages link the manifest and the icons and register the worker with one small module, and the base serves <c>/manifest.webmanifest</c>, the icons and
    /// <c>/sw.js</c>. On by default. An app that must not be installed says so with false and its pages carry no script at all unless a part needs one.
    /// </summary>
    public bool Installable { get; init; } = true;

    /// <summary>The frame of the app's pages (decision 438): <see cref="AppFrame.Menu"/> (the side menu on a wide screen and the pill of places on a phone, SHELL-01) or <see cref="AppFrame.TopBar"/> (no menu: one bar at the top with the app, a slot of the page, the bell, a gear to the settings and the person; for an app that is one workspace, the Files app). Under the settings the menu frame swaps its side menu to the areas (decision 859).</summary>
    public Base.Ui.AppFrame Frame { get; init; } = Base.Ui.AppFrame.Menu;

    /// <summary>
    /// No effect since decision 859: the settings and the administration always swap the side menu to their areas. Kept only so an app that still sets it builds (apps are lifted to a new base without a person; finance builds with warnings as errors,
    /// so there is no [Obsolete] either). Delete the line; it will be removed in a later version.
    /// </summary>
    public bool SettingsBeside { get; init; }

    /// <summary>
    /// The page's actions stand in a floating dock at the bottom of a wide screen (from 900 px, the menu frame): the main action and the "⋮" of every page's <c>ActionBar</c>, always visible, and the same dock turns into the selection bar (count and bulk actions)
    /// while rows are chosen. A phone is unchanged (the top bar holds them). A page does nothing: it keeps writing its <c>ActionBar</c>. On by default (owner, 20 Dec, decision 837); off: the actions stand at the top of the page, in the head row.
    /// </summary>
    public bool ActionsDock { get; init; } = true;

    /// <summary>With <see cref="AppFrame.TopBar"/>: on a phone the bar holds only the app's name, the page's own slot and the person; the bell, the settings and the administration are lines of the person's menu there (decision 982). Off by default.</summary>
    public bool CalmPhoneBar { get; init; }

    /// <summary>
    /// The app's own bar at the bottom of the frame, made for each page: on a phone one plate with the places, on a wide screen a floating plate over the content. The frame writes it <c>hidden</c> inside
    /// <c>&lt;div class="frame-bar" data-keep="frame"&gt;</c>; the app's script shows it (takes <c>hidden</c> away) and, while the bar must live on over a page change (sound), sets <c>data-keep-on</c> on that element:
    /// then links, back and forward change the page softly (GUIDE "A bar that stays"). Null (default): nothing is written and no file is linked.
    /// </summary>
    public Func<Base.Ui.IComponent>? FrameBar { get; init; }

    /// <summary>
    /// The app's own tab of the person's AI area (decision 439, from the To-Do app): it stands first in the tab bar over the base's AI pages, and the area's entry ("AI") leads to it, so the app's AI
    /// switches and the base's pages are ONE area. The app's page writes the same bar with <see cref="AiTabs.Bar"/> and is no place of its own. Null (default): the base's pages alone.
    /// </summary>
    public AiAppTab? AiTab { get; init; }

    /// <summary>The page of the app's AI (a path of the app, e.g. its "Ask" page): when set, the wide top bar shows the spark in the accent colour that leads there (look 3D, Part 12). Null (default): the app has no AI on and no spark is drawn.</summary>
    public string? AiPage { get; init; }

    /// <summary>The base's own settings areas that need an administrator's permission carry the tag "Admin" (decision 441), as the app marks its own with <c>Place.TagKey = "shell.tag_admin"</c>. Default false: no tags.</summary>
    public bool TagAdminAreas { get; init; }

    /// <summary>
    /// Which of the base's own pages the app shows (1.0): by default all of them. A page the app does not show is not there (404) and not in its menu. The pages of the door are always there.
    /// </summary>
    public BasePageSet BaseApp { get; init; } = BasePageSet.All;

    /// <summary>Where the app starts, a path on its own address.</summary>
    public string Start { get; init; } = "/";

    /// <summary>The roles of the app: a small fixed list, one per person, always with "admin" (SEC-03). Default: admin and member.</summary>
    public IReadOnlyList<AppRole> Roles { get; init; } = AppRoles.Default;

    /// <summary>
    /// The app may show its own sub-items (for Remote: the windows of the remote machine) as pills in the dock of the hub's desk, next to its icon (decision 475). Opt-in: the manifest then carries <c>"base_dock": true</c>, the desk listens
    /// to messages only from the windows of apps that say so, and every page of the app, framed by the hub, loads <c>dock.js</c> (<c>baseDock.set(items)</c>, <c>baseDock.onPick(fn)</c>). It needs <see cref="Embeddable"/>. Default false: the app never sends.
    /// </summary>
    public bool Dock { get; init; }

    /// <summary>
    /// The app may be shown inside a window of the connected hub (contract: <c>about.embed.hub</c>). On by default: every app opens in the hub's window without a code change. Only while a hub is connected and switched on does the base
    /// allow that one origin as frame ancestor (SEC-01, SEC-02); with no hub linked, or with the hub switched off, nobody may frame the app, and the pages that are never framed (sign-in, connect) stay <c>DENY</c> either way. An app that must never be shown in a frame sets
    /// <c>false</c>. Declared in code, so the answer belongs to a version.
    /// </summary>
    public bool Embeddable { get; init; } = true;

    /// <summary>
    /// The app runs vendored WebAssembly in the browser (an Argon2 library, say, also inside a Web Worker its own server serves): every answer of the app then has <c>script-src 'self' 'wasm-unsafe-eval'</c> (SEC-02, decision 450). Nothing else changes: never
    /// <c>'unsafe-eval'</c>, never <c>'unsafe-inline'</c>. A worker's script gets the policy of ITS answer, so this is the app's, not a page's. Off by default.
    /// </summary>
    public bool AllowWasm { get; init; }

    /// <summary>
    /// Where the app runs WebAssembly, if only some of its pages do: the first segments of their paths (<c>/reader</c>), and those of the folder their workers' scripts come from, because a worker gets the policy of its own answer. Only these answers have
    /// <c>'wasm-unsafe-eval'</c>, every other one keeps the policy of the base (SEC-02, decision 1117). Take it before <see cref="AllowWasm"/>, which opens the whole app. Written in code, never from a setting or a request.
    /// </summary>
    public IReadOnlyList<string> WasmUnder { get; init; } = [];

    /// <summary>
    /// The app records with the microphone (a remote session, dictation): every answer then has <c>microphone=(self)</c> in its <c>Permissions-Policy</c>, so its own pages may ask; the browser still asks the person each time it has no answer. Camera, place,
    /// payment and USB stay forbidden. Inside a window of the hub the window must pass it on too. Off by default.
    /// </summary>
    public bool Microphone { get; init; }

    /// <summary>
    /// The page gets smaller when the keyboard of a phone opens, instead of being covered by it (<c>interactive-widget=resizes-content</c> in the viewport): for an app whose lower edge is worked with while the person types (a remote session, a desk that
    /// frames one). An iPhone does not know it. Off by default: every other app stays as it is.
    /// </summary>
    public bool KeyboardResizes { get; init; }

    /// <summary>
    /// On a phone the app behaves like an installed app (decision 996): the page cannot be zoomed (viewport, <c>touch-action</c> and, for an iPhone, the gesture events), a field has at least 16 px where the pointer is coarse (so an iPhone does not zoom into it),
    /// and the surface (bars, titles, tiles, keys, menus) cannot be selected while content and fields can. A part that zooms by itself is marked <c>data-zoom</c>; text of the app that must stay selectable gets the class <c>selectable</c>.
    /// It takes a person's zoom away on purpose, so it is off by default and only an app that chooses it has it.
    /// </summary>
    public bool AppTouch { get; init; }

    /// <summary>
    /// Extra origins the browser may connect to (<c>fetch</c>, WebSocket) beside the app itself, e.g. the owner's own password server that a vault in the browser talks to directly (SEC-02, decision 450). Asked for EVERY request, so the app returns a value it
    /// holds in memory (cached from its settings), never one that does I/O. Each entry goes through <see cref="Base.Service.SecurityHeaders.ConnectOrigin"/>: an absolute <c>https</c> origin (a single <c>/</c> after it is fine), no user, no path, query or fragment,
    /// no wildcard; written lower case, the default port left out, an international host in punycode. What is not such an origin is dropped, none twice, at most <see cref="Base.Service.SecurityHeaders.MaxConnectOrigins"/> (10). The function is the app's own code
    /// and never a request value; if it throws, the answer has no extra origin (fail closed; logged once). Null (the default): <c>connect-src 'self'</c>.
    /// </summary>
    public Func<IServiceProvider, IReadOnlyList<string>>? ConnectSources { get; init; }

    /// <summary>
    /// The app offers to connect other apps to itself (CONTRACT-03, the granting half of the connect protocol): an app of the family asks at <c>GET /connect</c>, an administrator allows it there (with a fresh proof), and the asking app's server fetches its
    /// key with a one-time code. The scopes are the app's own, declared once here, each with the text the consent page shows. Null (the default): <c>/connect</c> and <c>/api/connect/…</c> are not mapped at all, and a request to them is a 404.
    /// The key an app gets is checked by the app's own doors with <see cref="ConnectedApps"/> (SEC-07).
    /// </summary>
    public ConnectOptions? Connect { get; init; }

    /// <summary>
    /// The app has a desk (decision 389): a person's layout of the desktop (dock side, pinned apps, favourites, folders, widgets, windows, search sources) is kept at their account as settings of the person, read by <c>ReadDesk</c> and changed by <c>ChangeDesk</c>
    /// (<c>POST /api/desk</c>). Allowed only together with <see cref="Connect"/>: the desk shows the apps that are connected, so the start fails without it. Null (the default): no desk setting, no service, no door.
    /// </summary>
    public Base.Web.Desk.DeskOptions? Desk { get; init; }

    /// <summary>
    /// The widgets the app gives to a desk (SHELL-04, decision 402): each a <see cref="Base.Ui.Widget"/> part at <c>/widgets/&lt;name&gt;</c> that draws its tile for the size it is asked. They are told in <c>/api/about</c> (id, name, sizes, path) so a hub
    /// can list them, and a hub shows them in a frame of the exact tile size, so the app must be <see cref="Embeddable"/> for that. At most 12; a wrong declaration stops the start.
    /// </summary>
    public IReadOnlyList<Base.Web.Desk.WidgetInfo> Widgets { get; init; } = [];

    /// <summary>
    /// The limits of the tool door <c>POST /api/mcp/v1</c> that every app has (TOOL-02, TOOL-05): the requests of a token a minute, the size of an answer and of a request, the tools of a page of the list. The defaults suit an app; a value out of range stops the start.
    /// </summary>
    public ToolDoorOptions Tools { get; init; } = new();

    /// <summary>
    /// The person's switch "The AI may use my tools" (setting <c>ai.tools</c>, decision 557) is OFF until the person turns it on: a call through the tool door (a token or the hub) is refused <c>tools_off</c> until then. False (the default) leaves every existing app as it is:
    /// the switch is on until the person turns it off. Browser pages are never refused.
    /// </summary>
    public bool AiToolsOffByDefault { get; init; }

    /// <summary>
    /// The outside providers the app connects people to (OAuth 2 with PKCE S256, decision 367): Google first (<see cref="OutsideProviders.Google"/>). Null or no provider (the default): the doors <c>/outside/&lt;provider&gt;/connect</c> and <c>/callback</c> and the
    /// worker that revokes tokens are not there at all. The services and the tables are in every app.
    /// </summary>
    public OutsideOptions? Outside { get; init; }

    /// <summary>
    /// The file part (decision 407, FILE-01 to FILE-05): files a person keeps in the app, the quota, a download for the owner and a link that shares one file outward (<c>/f/&lt;token&gt;</c>). Null (the default): the doors <c>/files/upload</c>, <c>/files/&lt;id&gt;</c> and
    /// <c>/f/&lt;token&gt;</c>, the pages <c>/files...</c>, the two settings and the worker that purges are not there at all; the services and the tables are in every app. <see cref="FilesOptions.Share"/> switches the link and its public door off for an app that wants files only inside.
    /// </summary>
    public FilesOptions? Files { get; init; }

    /// <summary>
    /// The one "choose a file" of the family (decision 886): the field <c>FilePick.Field</c>, its dialog page <c>/base/pick</c> and <see cref="PickedFiles"/> that reads what was chosen. Null (the default): the page and the doors are not there; <c>FilePick.Field</c> then
    /// is a plain file input that still works (PAGE-01). The source Files is shown only when the app is connected to the Files app.
    /// </summary>
    public FilePickOptions? FilePick { get; init; }

    /// <summary>
    /// What the app tells a hosting platform (decision 782, CONTRACT-05): its numbers (<see cref="PlatformOptions.State"/>), its buttons (<see cref="PlatformOptions.Actions"/>) and the settings the platform may change (<see cref="PlatformOptions.Configure"/>). Every app answers <c>GET /api</c> and, with the platform's key in
    /// <c>MAT_API_KEY</c>, <c>/api/state</c>, <c>/api/connections</c> and <c>/api/actions/{id}</c> from what it already declares; this adds the rest. Null (the default): empty lists. <c>/api/configure</c> is there only while <see cref="PlatformOptions.Configure"/> has entries.
    /// </summary>
    public PlatformOptions? Platform { get; init; }

    /// <summary>
    /// The guided setup (decision 796): the steps the first administrator is led through at <c>/setup/steps</c>, with a step bar, skip and resume, a banner "N of M done" over the pages of an administrator and an end page that lists the steps put off. Null (the default): no setup, nothing
    /// changes. A wrong declaration (no step, a key twice, a link that is no path of the app) stops the start. The state is one installation setting (<c>base.setup</c>), no table.
    /// </summary>
    public IReadOnlyList<SetupStep>? Setup { get; init; }
}

/// <summary>What an app that uses the file pick says about it (<see cref="BaseAppOptions.FilePick"/>).</summary>
public sealed record FilePickOptions;

/// <summary>What an app that uses the file part says about it (<see cref="BaseAppOptions.Files"/>).</summary>
/// <param name="Share">Whether a person may share a file by link (the public door <c>/f/&lt;token&gt;</c>). Default true; false leaves that door and its pages out, the app's files are only for signed-in owners.</param>
public sealed record FilesOptions(bool Share = true);

/// <summary>
/// A path prefix under /api with its own protection (SEC-07). For a request under it the guard asks for no <c>X-Base</c> header and no Origin, never reads the
/// session cookie and sets no identity; it applies the body limit, calls <paramref name="Check"/> and answers 401 when that says no. The check is required:
/// a door without one cannot be declared.
/// </summary>
/// <param name="Prefix">Starts with <c>/api/</c> and names at least one more segment, e.g. <c>/api/v1</c>. Matches whole segments: <c>/api/v1</c> covers <c>/api/v1/x</c>, not <c>/api/v10</c>. Upper and lower case are the same, as they are for the routes: <c>/api/V1/x</c> is the door too.</param>
/// <param name="Check">Looks at the request (for example a bearer key) and says whether it may pass. It runs before the body is read by the app.</param>
/// <param name="MaxBodyBytes">The largest body a request under the door may have.</param>
public sealed record ApiDoor(string Prefix, Func<HttpContext, ValueTask<bool>> Check, long MaxBodyBytes)
{
    /// <summary>
    /// Writes the body of a refusal in the app's own shape (for a gateway: its contract's <c>{"error":{"code","message"}}</c>); null (the default) keeps base's shape (<c>{"error","message","fields"}</c>). The guard calls it for its own refusals (401 when the
    /// check says no, 413 for a body over the limit) and a <c>[ServiceEndpoint]</c> of the area Door for its own (an invalid input, an error result, no such address): the whole door speaks one shape. The STATUS is never the writer's: it is the guard's
    /// (<c>error.Status</c>, with <c>Retry-After</c>), set before the writer runs and restored after it; the writer sets the content type and writes the body. A writer that throws is no way in and no 500: the refusal is answered in base's shape.
    /// </summary>
    public Func<HttpContext, Error, Task>? Refuse { get; init; }

    /// <summary>
    /// Who counts as ONE caller of this door when the streams of a door are counted (<c>ServiceEndpointAttribute.MaxOpen</c>): the id of the key the check accepted (a stable text that is not the key itself). REQUIRED for a door that has a service with
    /// <c>Stream = true</c> (the start stops without it: a guess from a header can be dodged by varying the header). It runs after the check passed; null, empty, longer than 200 characters or a throw means "no identity" and the stream is refused (401).
    /// </summary>
    public Func<HttpContext, string?>? Key { get; init; }

    /// <summary>The first segment under /api that the base itself serves; a door cannot sit on any of them.</summary>
    public static readonly IReadOnlySet<string> ReservedFirstSegments = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "auth", "setup", "invite", "account", "health", "about", "people", "settings", "instance-settings", "hub-settings", "hub-connection", "connect", "state", "connections", "configure", "actions",
    };

    /// <summary>
    /// True when <paramref name="path"/> is the prefix or lies below it, by whole segments. Case is ignored on purpose: the routes ignore it, so a path that
    /// reaches an endpoint of the door in another spelling must be the door as well. Otherwise it would fall to the session guard and a cookie would open it.
    /// </summary>
    public bool Covers(PathString path) => path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Stops the start when a door is not allowed.</summary>
    public static void Validate(IReadOnlyList<ApiDoor> doors, IEnumerable<string> otherPaths)
    {
        var seen = new List<string>();
        foreach (var d in doors)
        {
            if (d.Check is null) throw new InvalidOperationException($"The door '{d.Prefix}' has no check; a door without a check cannot be declared.");
            if (d.MaxBodyBytes < 0) throw new InvalidOperationException($"The door '{d.Prefix}' has a negative body limit.");
            var prefix = d.Prefix ?? "";
            if (!prefix.StartsWith("/api/", StringComparison.Ordinal)) throw new InvalidOperationException($"The door '{prefix}' must start with /api/ and name at least one more segment.");
            var segments = prefix[5..].Split('/');
            if (segments.Any(s => s.Length == 0 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
                throw new InvalidOperationException($"The door '{prefix}' is not a plain path: segments of letters, digits, dash and underscore, no empty segment, no trailing slash.");
            if (ReservedFirstSegments.Contains(segments[0])) throw new InvalidOperationException($"The door '{prefix}' lies on a path the base itself serves (/api/{segments[0]}).");
            foreach (var other in otherPaths)
                if (new PathString(other).StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The door '{prefix}' would cover the path '{other}' that the app or the base declares otherwise.");
            foreach (var earlier in seen)
                if (new PathString(prefix).StartsWithSegments(earlier, StringComparison.OrdinalIgnoreCase) || new PathString(earlier).StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The doors '{earlier}' and '{prefix}' overlap.");
            seen.Add(prefix);
        }
    }
}

/// <summary>Name and versions of the running app: its own version, the commit it was built from, and the version of the base it was made with.</summary>
public sealed record AppInfo(string Id, string Name, string Version, string? Commit, string BaseVersion)
{
    /// <summary>The version of the contract between an app and the hub that this base speaks (docs/CONTRACT.md). A change that breaks a reader raises it.</summary>
    public const int ContractVersion = 1;

    public static AppInfo From(BaseAppOptions options)
    {
        var (version, commit) = Parse(options.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        return new AppInfo(options.Id, options.Name, version, commit, ReadBaseVersion());
    }

    /// <summary>Splits "1.2.3+commit" (the build appends the commit) into version and short commit.</summary>
    public static (string Version, string? Commit) Parse(string? informationalVersion)
    {
        var text = (informationalVersion ?? "").Trim();
        var plus = text.IndexOf('+');
        var version = plus < 0 ? text : text[..plus];
        var commit = plus < 0 ? "" : text[(plus + 1)..];
        return (version.Length == 0 ? "0.0.0" : version, commit.Length == 0 ? null : commit[..Math.Min(7, commit.Length)]);
    }

    private static string ReadBaseVersion()
    {
        using var stream = typeof(AppInfo).Assembly.GetManifestResourceStream("base/VERSION");
        if (stream is null) return "0.0.0";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }
}

/// <summary>The app's own tab in the AI area (<see cref="BaseAppOptions.AiTab"/>): its page's address, the key of its words and its icon.</summary>
public sealed record AiAppTab(string Path, string TextKey, string Icon);
