using Base.Core;
using Base.Accounts;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web.Auth;
using Base.Web.Door;
using Base.Web.Files;
using Base.Web.Pages;
using Base.Web.Settings;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using System.Runtime.CompilerServices;

namespace Base.Web;

/// <summary>Reads where a request comes from: the key of the client address and the address itself (the forwarded headers already applied by <see cref="ProxyTrust"/>, only for a trusted proxy) and the user agent.</summary>
internal sealed class WebClientReader : IClientReader
{
    public ClientInfo Read(HttpContext ctx) =>
        new(ClientAddress.Key(ctx.Connection.RemoteIpAddress), ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } agent ? agent : null, ClientInfo.Plain(ctx.Connection.RemoteIpAddress), Host: ClientInfo.HostOf(ctx.Request));
}

/// <summary>
/// The four calls of an app (pages, services, Data/Logic/Service): <see cref="AddBase"/>, <see cref="StartBaseAsync"/>, <see cref="UseBase"/>, <see cref="MapBase"/>.
/// Only these settings come from outside (OPS-02, OPS-03): <c>BASE_DB</c>, <c>BASE_DB_PASSWORD_FILE</c>, <c>BASE_DATA</c> (which may hold an <c>install.json</c>, decision 370, and an empty file <c>emergency</c>, decision 384), <c>BASE_PROXY_TRUSTED</c> (the reverse proxy whose X-Forwarded-* headers are believed, beside the setting <c>proxy.trusted</c>), and for tests <c>BASE_SECRET_KEY</c> and <c>BASE_SETUP_CODE</c>.
/// </summary>
public static class BaseApp
{
    /// <summary>The database when <c>BASE_DB</c> is not set: the service <c>db</c> of the app's own stack, with the defaults of the postgres image and the
    /// password of the minimal Compose file (OPS-02). The database has no port outside the stack (OPS-01), so a fixed password here opens nothing.</summary>
    public const string DefaultConnection = "Host=db;Username=postgres;Password=app;Database=postgres";

    /// <summary>The numbered SQL scripts of this module (the settings tables, the hub, the AI).</summary>
    public static MigrationSet Migrations => MigrationSet.FromAssembly(typeof(BaseApp).Assembly, "web");


    /// <summary>
    /// What the app needs to run: the two data sources (one to write with, one for reads that cannot write), the migrations, the accounts (with the secret key and the setup code
    /// as the accounts make them), the services of the base and of the app, the texts and the files of the look, proxy trust and compression. The app's own pages, services and texts are
    /// found in <see cref="BaseAppOptions.Assembly"/>.
    /// </summary>
    public static AppInfo AddBase(this WebApplicationBuilder builder, BaseAppOptions options)
    {
        var cfg = builder.Configuration;
        var services = builder.Services;
        builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
        // not every request in the log (only warnings and errors of the framework); our own lines such as sign-ins stay visible
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        if (options.PoolSize is < 1) throw new ArgumentException("BaseAppOptions.PoolSize must be at least 1.", nameof(options));
        if (string.IsNullOrWhiteSpace(options.DataFolder)) throw new ArgumentException("BaseAppOptions.DataFolder must name a folder.", nameof(options));
        var dataFolder = cfg["BASE_DATA"] ?? options.DataFolder;       // the operator's variable wins over the app's default
        var connection = cfg["BASE_DB"] is { Length: > 0 } given ? given : BaseApp.DefaultConnection;     // the minimal Compose file sets nothing (OPS-02)
        Database.Check(connection, options.Schema);     // an own schema that is no plain identifier, or a connection string with another Search Path, stops the start
        var info = AppInfo.From(options);
        Describe.Check(options);        // the description and the colours the contract and the installed app publish: a wrong one stops the start
        Pwa.Check(options);
        AppIcons.Check(options);        // a designed icon set that is not embedded stops the start
        Base.Web.RawDoors.Check(options);        // the app's own raw doors (decision 400): a wrong declaration stops the start
        ApiDoor.Validate(options.Doors, Base.Web.RawDoors.ReservedFor(options));      // an own door (SEC-07) may not lie on what the base serves or on a raw door of the app
        options.Connect?.Check();           // a scope that cannot be used stops the start (CONTRACT-03)
        AskRules.CheckHubScopes(options);   // the extra rights of the hub (decision 416): a wrong list stops the start
        if (options.Setup is { } setup) SetupPlan.Check(setup);      // the steps of the guided setup (decision 792): a wrong declaration stops the start
        options.Tools.Check();              // the limits of the tool door (TOOL-05)
        options.Outside?.Check(Microsoft.Extensions.Hosting.HostEnvironmentEnvExtensions.IsDevelopment(builder.Environment));      // a provider that cannot be used stops the start (decision 367)
        var standIn = OutsideStandInGuard.From(cfg["BASE_OUTSIDE_STANDIN"], builder.Environment);       // Development only: a made-up provider inside the app, for tests and local runs (decision 367)
        services.AddSingleton(standIn);
        services.AddSingleton(new OutsideRegistry([.. (options.Outside?.Providers ?? []).Select(standIn.Swap)]));
        if (standIn.On && options.Outside is { Enabled: true })
        {
            services.AddSingleton<OutsideStandInState>();
            services.AddHostedService<OutsideStandInCheck>();         // the start stops when a real client is stored
        }
        services.TryAddSingleton(sp => new GoogleApiState(sp.GetService<TimeProvider>()));       // which Google APIs are off (decision 1058)
        services.TryAddSingleton(sp => OutsideHttp.Create(sp.GetRequiredService<GoogleApiState>()));        // the one client that talks to the providers; a test registers its own first
        services.AddSingleton<OutsideClient>();
        services.AddSingleton<OutsideHubClient>();          // the Google client of the linked hub, asked only when no own client is stored (decision 857)
        services.AddSingleton<OutsideClientResolver>();     // the one read of an outside client: own first, else the hub's
        services.AddSingleton<OutsideHubGrant>();           // the hub's door about its Google grant (decision 892), mapped with the outside doors
        services.AddSingleton<OutsideConnect>();
        services.AddSingleton<OutsideTokens>();            // the access token of a person for the app's workers (refreshed one at a time)
        services.AddSingleton<OutsideRevoker>();
        if (options.Outside is { Enabled: true }) services.AddHostedService(sp => sp.GetRequiredService<OutsideRevoker>());      // the queue of tokens to revoke is worked only while the app names a provider
        services.AddSingleton(options);
        services.AddSingleton(new OpenerPaths(options.OpenerPaths));              // the pages of a hub a frame's popup passes keep its opener (decision 759); a wrong path stops the start
        services.AddSingleton(new HandBackSchemes(options.HandBackSchemes));      // the native apps a sign-in may be handed back to (decision 587); a wrong scheme stops the start
        services.AddSingleton(info);
        services.AddSingleton<Catalogue.CatalogueApp>();      // the catalogue's group "This app", read when first opened (decision 1137)
        services.AddSingleton(options.Connect ?? ConnectOptions.Off);     // before the accounts, which only add the "off" value when nobody did
        services.AddSingleton(new ShownPages(options.BaseApp));
        services.AddSingleton(_ => Database.CreatePair(connection, cfg["BASE_DB_PASSWORD_FILE"], options.Schema, options.PoolSize));
        // the stores of the accounts take the plain data source: the write one. A page reads through the request's own read connection.
        services.AddSingleton<NpgsqlDataSource>(sp => sp.GetRequiredService<DataSources>().Write);
        services.AddSingleton(sp => new Migrator(sp.GetRequiredService<DataSources>().Write, [AccountsModule.Migrations, BaseApp.Migrations, .. options.Migrations], options.MigrationTable, options.Schema, options.BeforeMigrations));
        services.TryAddSingleton(TimeProvider.System);   // time from one place (CODE-05); a test registers its own clock before these calls
        services.AddSingleton<ChatRuns>();          // the answers that run (decision 1143): in memory, per person, bounded
        services.AddSingleton<Catalogue.ChatDemo>();          // the made-up chat of the catalogue
        services.AddSingleton(new TokenScopes(options.TokenScopes));
        services.AddBaseAccounts(options.Name, SecretBox.ResolveKey(cfg["BASE_SECRET_KEY"], dataFolder), cfg["BASE_SETUP_CODE"], options.Roles, options.Registration, options.ImportValidFor, options.SecondFactor);
        options.Registration?.Check(options.Roles);
        if (options.Desk is not null && options.Connect is not { Enabled: true }) throw new InvalidOperationException("Desk needs Connect: the desk shows the apps that are connected to this one (decision 389). Set BaseAppOptions.Connect too.");
        services.AddSingleton(new DeskFrames(options.Desk?.AppOrigins, options.Desk?.FramesOwnSignIn ?? false, options.Desk?.OwnPlaces ?? false));
        // the search of the desk (decision 398): the two sources of the base exist only with a desk; the host adds its own with AddSingleton<ISearchSource, ...>
        if (options.Desk is not null)
        {
            services.AddSingleton<Base.Web.Desk.ISearchSource, Base.Web.Desk.AppsSource>();
            services.AddSingleton<Base.Web.Desk.ISearchSource, Base.Web.Desk.SettingsSource>();
        }
        if (options.Desk?.AppIcons is { } appIcons)
        {
            services.TryAddSingleton(_ => Base.Web.Desk.DeskIconHttp.Create());       // a test puts in its own (a fake handler) before AddBase
            services.AddSingleton(sp => new Base.Web.Desk.DeskIcons(appIcons, sp.GetRequiredService<Base.Web.Desk.DeskIconHttp>(), sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<Base.Ui.IAppSymbols>(sp => sp.GetRequiredService<Base.Web.Desk.DeskIcons>());       // the desk fills the symbols of foreign apps itself (decision 468)
        }
        services.AddSingleton(sp => new Base.Web.Desk.SearchSources(sp.GetServices<Base.Web.Desk.ISearchSource>()));
        services.AddSingleton(new SettingRules([.. SettingRules.OfTheBaseFor(options.Languages), .. (options.Files is null ? [] : SettingRules.OfFiles), .. (options.Desk is null ? [] : Base.Web.Desk.DeskRules.All), .. (options.Registration is null ? [] : SettingRules.OfRegistration), .. options.Settings]));
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<Base.Accounts.IFirstStartDefaults, Base.Web.Door.FirstStartDefaults>();       // the language and the time zone of the first start become the installation's defaults (decision 802)
        services.AddServices<SessionAccess>(options.Id, PermissionTable(options.Roles), [typeof(AccountsModule).Assembly, typeof(BaseApp).Assembly, .. AppAssemblies(options)]);
        services.AddSingleton<IClientReader, WebClientReader>();
        services.AddSingleton(sp => new ProxyTrust(cfg[ProxyTrust.EnvName], sp.GetRequiredService<ILoggerFactory>().CreateLogger("Base.ProxyTrust")));       // the trusted proxies: the setting proxy.trusted and BASE_PROXY_TRUSTED (read once, here)
        services.AddSingleton<LiveHub>();                // the live channel (step 7d): topics in this process
        services.AddSingleton<MenuCountsLive>();         // the app says the numbers of its menu changed (decision 1040)
        services.AddSingleton(sp => ActivityLive.Wire(new ActivityList(), sp.GetRequiredService<LiveHub>()));      // what the app runs: the ring at the person button (decision 775), told over the person's own live stream
        services.AddSingleton<LiveStreams>();
        services.AddSingleton<Base.Web.Catalogue.CatalogueJobs>();      // the made-up jobs of the catalogue's job keys (decision 995): in memory, bounded
        services.AddSingleton<Base.Web.Notifications.QuietHoursReader>();      // the quiet hours of a person for code without a request (decision 783)
        services.AddSingleton<Base.Web.Notifications.Notifier>();      // what an app's code calls to tell a person something (decision 399)
        services.AddScoped<Base.Ui.INoticeAnswers, Base.Web.Notifications.NoticeAnswers>();      // a button of a notification was answered (decision 949)
        services.AddSingleton<Base.Web.Notifications.PersonTexts>();   // the words of a notification in the language of the person (no request, no page)
        services.TryAddSingleton(_ => Base.Web.Push.PushHttp.Create());   // the phone push (decision 403): the one client that only connects to public addresses; a test puts in its own before AddBase
        services.AddSingleton<Base.Web.Push.PushSender>();
        services.AddSingleton<Base.Web.Push.PushDispatcher>();
        services.AddHostedService<Base.Web.Push.PushWorker>();
        services.AddSingleton<Base.Web.Notifications.QuietSummary>();        // the one summary at the end of a person's quiet hours (decision 783)
        services.AddHostedService<Base.Web.Notifications.QuietSummaryWorker>();
        services.AddSingleton<Notifications.INotificationSink, Base.Web.Push.PushSink>();     // the push is a sink of the notifications: the call returns at once, the sending is in the background
        services.AddSingleton<HealthState>();
        services.AddSingleton(sp => ToolCatalog.Build(sp.GetServices<IService>(), sp.GetRequiredService<BaseAppOptions>().Tools.MaxFileBytes));      // the tools of the app, made once; a tool without a description stops the start (MapBase asks for it)
        services.AddSingleton<RateLimit>();
        services.AddSingleton<ToolBodySlots>();      // how many large requests of the tool door are read at one time
        services.AddSingleton(new Base.Web.Files.FileDisk(dataFolder));      // where the bytes of the files are (FILE-01): the data folder's own subfolder
        services.AddSingleton<Base.Web.Files.FileUploads>();
        if (options.FilePick is not null)
        {
            services.AddSingleton<FilePickLink>();                                                           // the pick is on: the field shows its button (decision 886); it knows the Files app from the connected apps (decision 887)
            services.AddSingleton<IFilePickView>(sp => sp.GetRequiredService<FilePickLink>());
            services.AddHostedService(sp => sp.GetRequiredService<FilePickLink>());
            services.TryAddSingleton<FilesClient>();
            services.AddSingleton<IPickSource, FilesPickSource>();
        }
        services.AddSingleton(sp => new PickedFiles(sp.GetRequiredService<DataSources>(), sp.GetRequiredService<Base.Web.Files.FileDisk>(), sp.GetRequiredService<Base.Web.Files.FileUploads>(), sp.GetServices<IPickSource>(), sp.GetRequiredService<ILogger<PickedFiles>>()));      // what a person chose in a FilePick.Field, read through the intake of the files (decision 886)
        services.AddSingleton<Base.Web.Files.FileSaver>();      // a save of the server: the app's own bytes become a person's file by the road of an upload (decision 547)
        if (options.Files is not null)
        {
            services.AddSingleton<Base.Web.Files.FileThumbnails>();      // the thumbnails of pictures (FILE-06): an observer with its own background worker
            services.AddSingleton<Base.Web.Files.IFileObserver>(sp => sp.GetRequiredService<Base.Web.Files.FileThumbnails>());
            services.AddHostedService(sp => sp.GetRequiredService<Base.Web.Files.FileThumbnails>());
        }
        if (options.Files is not null) services.AddHostedService<Base.Web.Files.FilePurgeWorker>();      // the purge, the sweep of the disk and the temporary files; only for an app that has the file part
        services.AddSingleton<SessionCookie>();          // the hub's flow writes the session cookie by the same rules as the pages (AUTH-02)
        var platformEnv = PlatformEnv.From(cfg);         // what a hosting platform sets by environment variables (decision 782): none set, nothing changes
        services.AddSingleton(platformEnv);
        services.AddSingleton<PlatformDocs>();
        services.AddSingleton<PlatformConfig>();
        services.AddSingleton<SetupService>();
        if (options.Setup is not null) services.AddSingleton<Base.Ui.IShellSetup>(sp => sp.GetRequiredService<SetupService>());      // the banner and the first visit (decision 792)
        if (platformEnv.NotifyOn) services.AddHostedService<PlatformNotifier>();       // every message of the hub's outbox is also posted to the platform, in the background
        services.AddBaseAi();                            // the AI through the hub (AI-01): the key store and the one client; no code of it is new in 1.0
        services.AddBaseOidc(cfg);                       // sign-in through an outside OpenID Connect provider named in the environment (AUTH-19); nothing happens while it is empty
        services.AddBaseHub();                           // sign-in through the hub: the flow, its tokens, its stores (AUTH-13, AUTH-14); no code of it is new in 1.0
        services.AddSingleton<HubMessages>();            // the outbox for the hub's message door (CONTRACT-04, decision 404): an app's code queues in its own write
        services.AddSingleton<HubMessageFlusher>();
        services.AddSingleton<ErrorBuffer>();            // the crashes and server errors for the hub, grouped in memory (decision 784); takes nothing while the app is off or has no hub with the right "report"
        services.AddSingleton<ErrorSender>();
        if (options.ErrorReports) services.AddHostedService(sp => sp.GetRequiredService<ErrorSender>());
        if (options.SendsHubMessages) services.AddHostedService(sp => sp.GetRequiredService<HubMessageFlusher>());      // the sending runs only for an app that says it sends
        services.AddSingleton(sp => new JobRuns(sp.GetRequiredService<NpgsqlDataSource>(), sp.GetRequiredService<TimeProvider>(), sp.GetService<ActivityList>()));       // jobs with steps (decision 785)
        services.AddHostedService<JobRunsWorker>();       // removes old ended runs at the start and daily, ends runs whose gap nobody came back to (decision 785)
        services.AddSingleton(sp => new Jobs(options.UsesJobs, sp.GetRequiredService<TimeProvider>()));       // the durable job queue (decision 739): an app's code queues in its own write
        if (options.UsesJobs)
        {
            services.AddSingleton<JobWorker>();
            services.AddHostedService(sp => sp.GetRequiredService<JobWorker>());      // the worker runs only for an app that says it uses the queue; the app registers its IJobHandler for each kind
        }
        services.AddSingleton(sp => new InstallLink(dataFolder, sp.GetRequiredService<DataSources>(), sp.GetRequiredService<AppConnectionStore>(), sp.GetRequiredService<HubKeyStore>(), sp.GetRequiredService<HubSettingsStore>(),
            sp.GetRequiredService<HubDirectory>(), sp.GetRequiredService<ConnectClient>(), sp.GetRequiredService<AuditStore>(), sp.GetRequiredService<ILogger<InstallLink>>()));      // the install link of JulOS's Docker app at the first start (decision 370)
        services.AddSingleton(sp => new EmergencyOpener(dataFolder, sp.GetRequiredService<EmergencyAccess>(), sp.GetRequiredService<AuditStore>(), sp.GetRequiredService<ILogger<EmergencyOpener>>()));      // the emergency access, opened at the start by a file of the data folder (decision 384)
        services.AddSingleton(sp => new AppIconFiles(options, sp.GetService<IWebHostEnvironment>()?.WebRootFileProvider ?? new Microsoft.Extensions.FileProviders.NullFileProvider()));      // every icon file of the app, made once (decision 1173)
        services.AddSingleton<DoorBrand>();
        services.TryAddSingleton<IAiChangeNotifier, HistoryAiChangeNotifier>();           // where the batched notice of an AI's changes goes (TOOL-06): a line in the history; a notify part replaces it
        services.AddSingleton<AiChangeJob>();
        services.AddHostedService(sp => sp.GetRequiredService<AiChangeJob>());           // the batched notices and the purge of the archive (decision 375)
        services.AddHostedService<IdleTrim>();   // memory back after work, once the app is quiet: the hash of a sign-in needs 64 MiB (LESSONS, 0.4.7)
        services.AddUi(options.Languages, [typeof(BaseApp).Assembly, .. AppAssemblies(options)]);
        if (options.IconPack is not ("outline" or "filled")) throw new ArgumentException($"The icon pack '{options.IconPack}' is not one of outline and filled.", nameof(options));
        // the shell: the app's name, its mark (the same drawing as at the door), the places of its menu and its icon pack; a place with an icon the base does not have stops the start
        services.AddSingleton(sp => new ShellInfo(options.Name, sp.GetRequiredService<DoorBrand>().Mark, WithBasePlaces(options), options.IconPack == "filled", options.Installable) { LocalName = options.LocalName is null ? null : options.NameFor, Badges = sp.GetService<IMenuBadges>(), PersonMenu = sp.GetService<IPersonMenu>(), Look = options.Look, Frame = options.Frame, ActionsDock = options.ActionsDock, CalmPhoneBar = options.CalmPhoneBar, Activity = sp.GetRequiredService<ActivityList>(), RoleName = (role, language) => Pages.Words.Role(sp.GetRequiredService<AppRoles>(), role, language), KeyboardResizes = options.KeyboardResizes, AppTouch = options.AppTouch, Dock = options.Dock, SeveralAccounts = options.SeveralAccounts, AiPath = options.AiPage, FrameBar = options.FrameBar, HeadIcons = sp.GetRequiredService<AppIconFiles>().Head() });
        return info;
    }

    /// <summary>
    /// The places of the menu: the app's own, and in the person menu "Account" (every signed-in person) and "Installation"
    /// (for whoever holds <see cref="BasePermissions.Settings"/>), "People" (for whoever holds <see cref="BasePermissions.People"/>, the role admin always; an area of the settings, decision 774) and "Connections" beside them, and for everyone "AI" (the tools, what the AI did, the access tokens: its tabs). Only the groups of the base's pages the app shows (<see cref="BaseAppOptions.BaseApp"/>); a place the app already names with the same path is not added again.
    /// </summary>
    internal static IReadOnlyList<Place> WithBasePlaces(BaseAppOptions options)
    {
        var own = options.Places;
        var places = new List<Place>(own.Where(p => !p.Foot));
        places.AddRange(own.Where(p => p.Foot));
        // the SETTINGS AREAS (decision 422): the places of the base's own pages under the settings. They stand in no menu of places; under the settings the side menu shows them instead of the places. The groups, in a fixed order (UI-RULES B6, decision 423): the app's own settings (its foot place), then "System" (the installation's) and last "Me" (the person's own: account, look, AI). People are an area of "System" (decision 774, the owner 15 Dec: "Was soll Personen? ... Das ist doch der Admin-Einstellung"): no place of the app's menu, but always there for whoever may manage people, with or without a hub.
        // the order is fixed (UI-RULES B6, decision 423): the app's own settings first (its foot place), then System, then Me (account, appearance, AI)
        const string Person = "settings.group.person", System = "settings.group.system";
        if (options.BaseApp.HasFlag(BasePageSet.Account) && own.All(p => p.Path != "/account")) places.Add(new Place("/account", "account.title", Ic.Shield, Permissions.Session, MenuOnly: true, SettingsGroup: Person, SubKey: "settings.sub.account"));
        if (options.BaseApp.HasFlag(BasePageSet.Settings) && own.All(p => p.Path != AppearanceCard.Address)) places.Add(new Place(AppearanceCard.Address, "settings.appearance", Ic.Contrast, Permissions.Session, SettingsGroup: Person, SubKey: "settings.sub.appearance"));
        if (options.BaseApp.HasFlag(BasePageSet.Settings) && own.All(p => p.Path != Base.Web.Notifications.QuietHoursCard.Address)) places.Add(new Place(Base.Web.Notifications.QuietHoursCard.Address, "notif.title", Ic.Bell, Permissions.Session, SettingsGroup: Person, SubKey: "settings.sub.notifications"));
        // the tool door is in every app (1.3), so its two pages of the person are too, whatever pages of the base the app shows (TOOL-03)
        // one entry "AI" for the three pages of a person about their AI (tools, what it did, access tokens): they are its tabs, so a member's menu has two entries of the base, not five
        // with an app's own AI tab (decision 439) the area's entry leads to that tab, and the base's pages count as the same area
        if (own.All(p => p.Path != AiToolsPage.Address)) places.Add(options.AiTab is { } aiTab
            ? new Place(aiTab.Path, "aimenu.title", Ic.Bolt, Permissions.Session, Also: [AiToolsPage.Address, AiActivityPage.Address, AccessTokensPage.Address, AiCard.Address], MenuOnly: true, SettingsGroup: Person, SubKey: "settings.sub.ai")
            : new Place(AiToolsPage.Address, "aimenu.title", Ic.Bolt, Permissions.Session, Also: [AiActivityPage.Address, AccessTokensPage.Address, AiCard.Address], MenuOnly: true, SettingsGroup: Person, SubKey: "settings.sub.ai"));
        if (options.BaseApp.HasFlag(BasePageSet.Settings) && own.All(p => p.Path != "/settings/installation")) places.Add(new Place("/settings/installation", "install.title", Ic.Sliders, BasePermissions.Settings, MenuOnly: true, SettingsGroup: System, SubKey: "settings.sub.install"));
        if (options.BaseApp.HasFlag(BasePageSet.People) && own.All(p => p.Path != "/people")) places.Add(new Place("/people", "people.title", Ic.Users, BasePermissions.People, MenuOnly: true, SettingsGroup: System, SubKey: "settings.sub.people"));
        if (options.BaseApp.HasFlag(BasePageSet.Settings) && own.All(p => p.Path != "/settings/connections")) places.Add(new Place("/settings/connections", "conn.title", Ic.Globe, BasePermissions.Settings, MenuOnly: true, SettingsGroup: System, SubKey: "settings.sub.connections"));
        if (options.BaseApp.HasFlag(BasePageSet.Settings) && own.All(p => p.Path != ConnectAskPage.Address)) places.Add(new Place(ConnectAskPage.Address, "linkto.title", Ic.Key, BasePermissions.Settings, MenuOnly: true, SettingsGroup: System, SubKey: "settings.sub.linkto") { Parent = "/settings/connections" });
        if (options.BaseApp.HasFlag(BasePageSet.Settings) && options.Connect is { Enabled: true } && own.All(p => p.Path != "/settings/connected-apps")) places.Add(new Place("/settings/connected-apps", "connect.apps_title", Ic.Key, BasePermissions.Settings, MenuOnly: true, SettingsGroup: System, SubKey: "settings.sub.connected_apps") { Parent = "/settings/connections" });
        if (options.BaseApp.HasFlag(BasePageSet.Settings) && options.Outside is { Enabled: true } && own.All(p => p.Path != OutsideClientsPage.Address)) places.Add(new Place(OutsideClientsPage.Address, "outside.title", Ic.Key, BasePermissions.Settings, MenuOnly: true, SettingsGroup: System, SubKey: "settings.sub.outside") { Parent = "/settings/connections" });
        // the areas stand by group, so a heading is written once: Personal first, then the app's own other groups, Administration last; inside a group the app's own areas come before the base's (the order they were added in), one marked AreaLast after them
        var slots = Enumerable.Range(0, places.Count).Where(i => places[i].IsArea).ToList();
        var groups = slots.Select(i => places[i].SettingsGroup).Distinct().ToList();
        int Rank(Place p) => p.SettingsGroup == Person ? -1 : p.SettingsGroup == System ? int.MaxValue : groups.IndexOf(p.SettingsGroup);
        var ordered = slots.Select(i => places[i]).OrderBy(Rank).ThenBy(p => p.AreaLast).ToList();      // the order is stable
        for (var k = 0; k < slots.Count; k++) places[slots[k]] = ordered[k];
        // decision 441: an app that marks its admin areas has the base's admin areas marked the same way
        if (options.TagAdminAreas)
            for (var k = 0; k < places.Count; k++)
                if (places[k].IsArea && places[k].TagKey is null && !own.Contains(places[k]) && (places[k].Permission == BasePermissions.Settings || places[k].Permission == BasePermissions.People))
                    places[k] = places[k] with { TagKey = "shell.tag_admin" };
        return places;
    }

    /// <summary>The assemblies of the app in the order they are scanned: its part assemblies in list order, then the app's own (decision 791). A part that is the app, a base assembly or listed twice stops the start.</summary>
    internal static System.Reflection.Assembly[] AppAssemblies(BaseAppOptions options)
    {
        var baseAssemblies = new[] { typeof(AccountsModule).Assembly, typeof(BaseApp).Assembly, typeof(Base.Ui.Page).Assembly, typeof(Base.Service.IService).Assembly };
        var seen = new HashSet<System.Reflection.Assembly> { options.Assembly };
        foreach (var part in options.PartAssemblies)
        {
            if (part == options.Assembly) throw new InvalidOperationException($"PartAssemblies lists {part.GetName().Name}, which is the app's own assembly: it is scanned anyway.");
            if (baseAssemblies.Contains(part)) throw new InvalidOperationException($"PartAssemblies lists {part.GetName().Name}, which is an assembly of the base: it is scanned anyway.");
            if (!seen.Add(part)) throw new InvalidOperationException($"PartAssemblies lists {part.GetName().Name} twice.");
        }
        return [.. options.PartAssemblies, options.Assembly];
    }

    /// <summary>Whether a page of the base belongs to a group the app left out: by the start of its route (the door is in no group).</summary>
    internal static bool Shown(Type type, BaseAppOptions options)
    {
        if (type.Assembly != typeof(BaseApp).Assembly) return true;
        var route = (type.GetCustomAttributes(typeof(PageAttribute), false).Cast<PageAttribute>().FirstOrDefault() ?? type.GetCustomAttributes(typeof(PartAttribute), false).Cast<PartAttribute>().Select(p => new PageAttribute(p.Route, p.Permission)).FirstOrDefault())?.Route ?? "";
        return ShownRoute(route, options);
    }

    /// <summary>Whether the app has the page of the base at this route: the page sets it names and the options it set (the search of the desk offers only pages that are there).</summary>
    internal static bool ShownRoute(string route, BaseAppOptions options)
    {
        var shown = options.BaseApp;
        if (route == "/desk/search" || route.StartsWith("/desk/search/", StringComparison.Ordinal)) return options.Desk is not null;       // the search of the desk exists only for an app that has a desk (decision 398)
        if (route.StartsWith(AiToolsPage.Address, StringComparison.Ordinal) || route == AiActivityPage.Address) return true;         // the tool door is in every app, and so are the pages of the person about it (TOOL-03)
        if (route == FilePaths.List || route.StartsWith("/files/", StringComparison.Ordinal)) return options.Files is not null && (options.Files.Share || !route.Contains("/share") && !route.Contains("/links/"));       // the pages of the file part exist only for an app that sets Files; the pages of the links only with Share (decision 407)
        if (route == FilePick.DialogPath || route.StartsWith(FilePick.DialogPath + "/", StringComparison.Ordinal)) return options.FilePick is not null;       // the pages of the file pick exist only for an app that sets FilePick (decision 886)
        if (route == SetupFrame.Address) return options.Setup is not null;           // the guided setup of the app exists only for an app that declares steps (decision 792)
        if (route == AccountSwitchPage.Path) return options.SeveralAccounts;          // several accounts on one browser, only for an app that opted in (decision 1156)
        if (route == "/register") return options.Registration is not null;           // a stranger's registration, only for an app that takes people in by itself (decision 401)
        if (options.Registration is null && (route == "/people/invite" || IsApprovalRoute(route))) return false;      // the member's invitation and the approval are part of it (decision 401)
        if (route == "/connect/back") return shown.HasFlag(BasePageSet.Settings);           // the way back of a connect this app asked for (the asking half) belongs to the settings pages
        if (route == "/connect" || route.StartsWith("/settings/connected-apps", StringComparison.Ordinal)) return options.Connect is { Enabled: true };       // the consent page and the list of connected apps exist only for an app that offers connect (CONTRACT-03)
        var hubAi = shown.HasFlag(BasePageSet.Settings) && shown.HasFlag(BasePageSet.Ai);        // the right for the AI is asked with the same pages (decision 1059)
        if (route == OutsideAllowPage.Route) return shown.HasFlag(BasePageSet.Settings) && options.Outside is { Enabled: true } || hubAi;
        if (route == OutsideClientsPage.Address || route.StartsWith(OutsideClientsPage.Address + "/", StringComparison.Ordinal)) return shown.HasFlag(BasePageSet.Settings) && options.Outside is { Enabled: true };       // the clients of the outside providers exist only for an app that names one (decision 367)
        if (route == OutsideWindow.DonePath) return options.Outside is { Enabled: true } || hubAi;       // the end of a connect in a window of its own (decision 1054)
        if (route == "/administration") return shown.HasFlag(BasePageSet.Settings) || shown.HasFlag(BasePageSet.People);       // the list of the administration areas (decision 859)
        bool Under(string prefix) => route == prefix || route.StartsWith(prefix + "/", StringComparison.Ordinal);
        if (Under("/account")) return shown.HasFlag(BasePageSet.Account);
        if (Under("/people") || Under("/invite")) return shown.HasFlag(BasePageSet.People);
        if (Under("/settings/ai")) return shown.HasFlag(BasePageSet.Ai);
        if (Under("/settings")) return shown.HasFlag(BasePageSet.Settings);
        return true;
    }

    /// <summary>The pages of an administrator who approves or refuses a person who waits: <c>/people/{id}/approve</c> and <c>/refuse</c>.</summary>
    private static bool IsApprovalRoute(string route) => route.StartsWith("/people/", StringComparison.Ordinal) && (route.EndsWith("/approve", StringComparison.Ordinal) || route.EndsWith("/refuse", StringComparison.Ordinal));

    /// <summary>The one table from role to permissions (SEC-03): what each role of the app names; <c>admin</c> holds every permission and names none.</summary>
    internal static IReadOnlyDictionary<string, string[]> PermissionTable(IReadOnlyList<AppRole> roles) =>
        roles.Where(r => r.Permissions is { Count: > 0 }).ToDictionary(r => r.Key, r => r.Permissions!.ToArray(), StringComparer.Ordinal);

    /// <summary>Brings the database up to date and, while there is no account, writes the setup code to the log (AUTH-09): the only place it is ever shown.</summary>
    public static async Task StartBaseAsync(this WebApplication app)
    {
        var log = app.Logger;
        var info = app.Services.GetRequiredService<AppInfo>();
        log.LogInformation("{Name} {Version} (base {Base})", info.Name, info.Version, info.BaseVersion);
        var platform = app.Services.GetRequiredService<PlatformEnv>();
        if (platform.HasApiKey || platform.FrameAncestors.Count > 0 || platform.NotifyOn || platform.AiOn)       // which parts of the platform contract are on, never a value
            log.LogInformation("Platform: key {Key}, frame ancestors {Frames}, messages {Notify}, AI {Ai}.", OnOff(platform.HasApiKey), platform.FrameAncestors.Count, OnOff(platform.NotifyOn), OnOff(platform.AiOn));
        foreach (var problem in platform.Problems) log.LogWarning("{Name} is not usable (an http or https address, or an origin) and is left out.", problem);
        await Database.MigrateWithRetryAsync(app.Services.GetRequiredService<Migrator>(), log);
        // a person without an authenticator (and without a passkey) can sign in only while BaseAppOptions.SecondFactor is Optional: the rows follow the option at every start (AUTH-06, decision 789)
        var optional = app.Services.GetRequiredService<AccountOptions>().SecondFactorOptional;
        var rowsChanged = await app.Services.GetRequiredService<UserStore>().ApplySecondFactorAsync(optional);
        if (rowsChanged > 0) log.LogWarning("SecondFactor is {State}: {Count} person(s) without an authenticator changed (they can sign in with a password alone only while it is Optional).", optional ? "Optional" : "Required", rowsChanged);
        if (app.Services.GetRequiredService<BaseAppOptions>().AfterMigrations is { } ownStep) await ownStep();
        await app.Services.GetRequiredService<InstallLink>().RunAsync();         // install.json of the data folder, once and deleted at once (decision 370); it never throws
        await app.Services.GetRequiredService<EmergencyOpener>().RunAsync();        // a file "emergency" of the data folder opens the emergency access for 30 minutes and is deleted at once (decision 384); it never throws

        // a freed tool is keyed by its name only: the rows of tools this app does not have (any more) go, so a later tool with the same name never starts out free (TOOL-03, decision 352)
        var removedFreed = await FreedToolStore.RemoveUnknownAsync(app.Services.GetRequiredService<DataSources>().Write, app.Services.GetRequiredService<ToolCatalog>().All.Select(t => t.Name).ToArray(), CancellationToken.None);
        if (removedFreed > 0) log.LogInformation("{Count} freed tool(s) of tools this app does not have were taken back.", removedFreed);

        // the trusted proxies of the installation (a setting of the app, changed on /settings/installation) take effect from the first request after a restart
        var proxies = app.Services.GetRequiredService<ProxyTrust>();
        (await app.Services.GetRequiredService<SettingsStore>().GetInstanceAsync()).TryGetValue(ProxyTrust.SettingKey, out var trusted);
        proxies.Apply(trusted);
        try { await proxies.Settled.WaitAsync(TimeSpan.FromSeconds(3)); }       // the names of the list are looked up in the background; the start gives them a moment so the first requests are judged right
        catch (TimeoutException) { /* the lookups go on and are tried again every few seconds */ }
        var instance = await app.Services.GetRequiredService<SettingsStore>().GetInstanceAsync();
        app.Services.GetRequiredService<Zones>().Apply(instance.GetValueOrDefault(Zones.Key));       // the installation's time zone, the one people on "as this device" see until their device has told
        app.Services.GetRequiredService<TextCatalog>().ApplyDefault(instance.GetValueOrDefault(SettingRules.DefaultLanguageKey));       // the installation's default language (decision 802)
        app.Services.GetRequiredService<PasskeySite>().Apply(instance.GetValueOrDefault(PasskeySite.SettingKey));      // the address passkeys are bound to; none, no passkeys (AUTH-17)
        app.Services.GetRequiredService<RegistrationPolicy>().Apply(instance.GetValueOrDefault(RegistrationPolicy.SettingKey));      // how people come in; mode 1 until an administrator chose (decision 401)
        await app.Services.GetRequiredService<Base.Accounts.PushStore>().SealOldAsync();      // the push secrets stored before decision 449 are sealed once
        await app.Services.GetRequiredService<HubSettingsStore>().RefreshAsync();      // the origin the security headers name while the hub is connected
        if (proxies.Unset)
            log.LogInformation("Trusted proxies are not set: X-Forwarded-* is believed from this machine only. Behind a reverse proxy, name it (BASE_PROXY_TRUSTED or Installation).");

        if (await app.Services.GetRequiredService<AccountService>().SetupNeededAsync())
            log.LogWarning("FIRST SETUP: there is no account yet. Open the page in a browser and enter this setup code: {Code}", app.Services.GetRequiredService<SetupCode>().Value);
    }

    private static string OnOff(bool on) => on ? "on" : "off";

    /// <summary>The middleware, in the order that matters: proxy headers, the error boundary, the security headers on every answer, compression. The pages guard themselves (SEC-03).</summary>
    public static void UseBase(this WebApplication app) => ((IApplicationBuilder)app).UseBase();

    /// <summary>
    /// The same middleware on any pipeline, for a host that serves base beside pages of its own and gives base's requests a branch: <c>app.UseWhen(BaseApp.IsBaseRequest, branch =&gt; branch.UseBase())</c>.
    /// <para>Before the branch: routing, so that the endpoint is chosen when the branch is asked for (a <see cref="WebApplication"/> routes first by itself; a host that calls <c>UseRouting</c> puts it before the branch),
    /// and nothing that reads or rewrites the forwarded headers (base believes them itself, from a trusted proxy only). <see cref="StartBaseAsync"/> and <see cref="MapBase"/> are called as always.</para>
    /// <para>What a branch cannot do: it does not see a request for which <see cref="IsBaseRequest"/> says no, so for the host's own requests there is no security header, no error boundary and no forwarded header of base,
    /// an unknown address gets no page of base's, and the files in <c>wwwroot</c> (the app's own icon or <c>sw.js</c> among them) are the host's to serve. Session, form token and rate limits are the endpoints' own and need nothing here.</para>
    /// <para>Fail closed: an endpoint of <see cref="MapBase"/> that is reached without this middleware answers 500 and runs nothing. An own door of the app (<c>BaseAppOptions.Doors</c>) is guarded by this middleware, so a branch must hold its requests: <see cref="IsBaseRequest"/> does.</para>
    /// </summary>
    public static IApplicationBuilder UseBase(this IApplicationBuilder app)
    {
        var services = app.ApplicationServices;
        var proxies = services.GetRequiredService<ProxyTrust>();
        app.Use((ctx, next) => { proxies.Watch(ctx); return next(ctx); });       // while nothing is set: says once that a proxy's forwarded headers are ignored
        // The forwarding middleware itself believes any address, but only requests from a trusted proxy reach it at all. The options are base's own, never the host's: a host's own UseForwardedHeaders must not believe everybody.
        var forwarded = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
            ForwardLimit = 1,
        };
        forwarded.KnownProxies.Clear();
        forwarded.KnownIPNetworks.Clear();
        forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("0.0.0.0/0"));
        forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("::/0"));
        app.UseWhen(ctx => proxies.IsTrusted(ctx.Connection.RemoteIpAddress), branch => branch.UseForwardedHeaders(forwarded));       // the only place X-Forwarded-For, -Proto and -Host are believed
        app.UseMiddleware<ErrorReportMiddleware>();       // before the boundary: it sees the statuses of 500 and more, and what the boundary cannot take (an answer that began)
        app.UseMiddleware<PagesErrorBoundary>();
        app.UseMiddleware<UnknownAddress>();
        // the hub may frame the app only while the app allows it and the hub is connected and switched on (SEC-01); the pages that apply the headers again keep that origin (SecurityHeaders.FrameKey)
        var appOptions = services.GetRequiredService<BaseAppOptions>();
        var embeddable = appOptions.Embeddable;
        var hub = services.GetRequiredService<HubSettingsStore>();
        // the origins the hosting platform lets frame the pages (MAT_FRAME_ANCESTORS, decision 782): the same switch as the hub's, so an app that must never be framed (Embeddable false) is not, whatever the platform says
        var platformFrames = services.GetRequiredService<PlatformEnv>() is { FrameAncestors.Count: > 0 } env && embeddable ? string.Join(' ', env.FrameAncestors) : null;
        // the app's own opt-ins to the content policy (SEC-02, decision 450) travel in ctx.Items like the frame ancestor, so every later Apply of the same request keeps them; they come from the app's options only, never from a request
        var connectLog = services.GetRequiredService<ILoggerFactory>().CreateLogger("Base.ContentPolicy");
        var connectFailed = 0;
        var wasmUnder = appOptions.WasmUnder.Select(path => new PathString(path)).ToArray();
        var joinCookies = services.GetRequiredService<HubJoinCookies>();
        // which build answers (decision 1146): a page that stays open compares it with its own (kit.js, SoftNav.js) and loads the next link plainly after an update
        var build = BuildMark.Of(services.GetRequiredService<AppInfo>(), services.GetRequiredService<Assets>().BuildId);
        app.Use((ctx, next) =>
        {
            BuildMark.Write(ctx, build);
            if (platformFrames is not null) ctx.Items[Base.Service.SecurityHeaders.PlatformFrameKey] = platformFrames;
            if (appOptions.AllowWasm || wasmUnder.Any(path => ctx.Request.Path.StartsWithSegments(path))) ctx.Items[Base.Service.SecurityHeaders.WasmKey] = true;
            if (appOptions.Microphone) ctx.Items[Base.Service.SecurityHeaders.MicrophoneKey] = true;
            if (appOptions.ConnectSources is { } sources)
            {
                try { ctx.Items[Base.Service.SecurityHeaders.ConnectKey] = Base.Service.SecurityHeaders.CleanConnect(sources(ctx.RequestServices)); }
                catch (Exception e)       // fail closed: no extra origin; said once, not on every request
                {
                    if (Interlocked.Exchange(ref connectFailed, 1) == 0) connectLog.LogError(e, "ConnectSources threw: the content policy has no extra connect origin.");
                }
            }
            // a sign-in through the hub that is finished in the window a frame opened (HubJoins): the pages of the sign-in there keep the window's opener, or the frame never gets its session (decision 759)
            if (joinCookies.InWindow(ctx.Request) && joinCookies.Read(ctx.Request) is not null && (ctx.Request.Path.StartsWithSegments("/sign-in") || ctx.Request.Path == HubPaths.Continue)) ctx.Items[Base.Service.SecurityHeaders.OpenerKey] = "unsafe-none";
            Base.Service.SecurityHeaders.Apply(ctx, embeddable ? hub.ActiveOrigin : null);
            return next(ctx);
        });
        app.UseMiddleware<DoorGuard>();        // an own door under /api (SEC-07) answers by its own check, before anything else looks at the request
        app.UseMiddleware<DeskAsDoor>();       // a desk with several accounts names the person it opens the app for (decision 1156)
        app.UseResponseCompression();
        // the app's own files in its wwwroot (its icon, its worker): the base maps no endpoint for a name the app brings itself (Pwa.MapPwa), so these serve it; the browser asks every time (ETag)
        if (services.GetRequiredService<IWebHostEnvironment>().WebRootPath is { } webRoot && Directory.Exists(webRoot))
            app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
        app.Use((ctx, next) => { ctx.Items[BaseRan] = true; return next(ctx); });       // the endpoints of MapBase ask for this (fail closed)
        return app;
    }

    /// <summary>Set on a request that came through <see cref="UseBase(IApplicationBuilder)"/>; the key is private to base, so nothing else can set it.</summary>
    private static readonly object BaseRan = new();

    /// <summary>
    /// Whether a request needs base's middleware: its endpoint is one of base's (<see cref="BaseEndpoint"/>) or it lies under one of the app's own doors (<c>BaseAppOptions.Doors</c>), which the middleware guards.
    /// Made for <c>app.UseWhen(BaseApp.IsBaseRequest, branch =&gt; branch.UseBase())</c>; asked after routing.
    /// </summary>
    public static bool IsBaseRequest(HttpContext ctx) =>
        BaseEndpoint.Is(ctx.GetEndpoint()) || ctx.RequestServices.GetRequiredService<BaseAppOptions>().Doors.Any(d => d.Covers(ctx.Request.Path));

    /// <summary>The endpoints of <see cref="MapBase"/> run only behind base's middleware: without it a page would answer with no security header and no error boundary.</summary>
    private static void RunOnlyBehindBase(EndpointBuilder endpoint, ILogger log, StrongBox<int> said)
    {
        if (endpoint.RequestDelegate is not { } run) return;
        endpoint.RequestDelegate = ctx =>
        {
            if (ctx.Items.ContainsKey(BaseRan)) return run(ctx);
            if (Interlocked.Exchange(ref said.Value, 1) == 0) log.LogError("An endpoint of base was asked without UseBase: nothing of base answers. Call app.UseBase(), or put base's requests in its branch (BaseApp.IsBaseRequest).");
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            ctx.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        };
    }

    /// <summary>Every language the app offers has its own name (<c>lang.&lt;code&gt;</c>) for the language choice: one that is missing stops the start, not the first person who opens the menu (decision 561).</summary>
    private static void CheckLanguageNames(WebApplication app)
    {
        var texts = app.Services.GetRequiredService<TextCatalog>();
        foreach (var language in texts.Languages)
            if (!texts.For("en").Has("lang." + language)) throw new InvalidOperationException($"The app offers the language '{language}' but has no text 'lang.{language}' (the language's own name, in de and en) for the language choice.");
    }

    /// <summary>The consent page shows each scope with a text of the app: one that is missing in German or English stops the start, not the first person who connects an app.</summary>
    private static void CheckConnectTexts(WebApplication app, ConnectOptions connect)
    {
        var texts = app.Services.GetRequiredService<TextCatalog>();
        foreach (var language in new[] { "de", "en" })
            foreach (var scope in connect.Scopes)
                if (!texts.For(language).Has(scope.TextKey)) throw new InvalidOperationException($"Connect: the text '{scope.TextKey}' of the scope '{scope.Key}' is missing in '{language}'.");
        foreach (var language in new[] { "de", "en" })
            foreach (var extra in connect.Extras)
                if (!texts.For(language).Has(extra.TextKey)) throw new InvalidOperationException($"Connect: the text '{extra.TextKey}' of the extra '{extra.Name}' is missing in '{language}'.");
    }

    /// <summary>The lists of the access tokens show each scope of the app with a text: one that is missing in German or English stops the start.</summary>
    private static void CheckScopeTexts(WebApplication app)
    {
        var texts = app.Services.GetRequiredService<TextCatalog>();
        foreach (var scope in app.Services.GetRequiredService<TokenScopes>().All)
            foreach (var language in new[] { "de", "en" })
                if (!texts.For(language).Has(scope.TextKey)) throw new InvalidOperationException($"The text '{scope.TextKey}' of the token scope '{scope.Name}' is missing in '{language}'.");
    }

    /// <summary>
    /// The page "AI tools" shows every write tool the person can decide about with a title and a short text of the app (<c>aitool.&lt;tool&gt;.title</c> and <c>.text</c>), in German and English: one that is missing stops the start, not the first person who opens
    /// the page (TOOL-03). The tools are the ones <see cref="ToolCatalog.Listed"/> lists: not a read, not a critical one, not the undo of another.
    /// </summary>
    private static void CheckToolTexts(WebApplication app)
    {
        var texts = app.Services.GetRequiredService<TextCatalog>();
        var missing = MissingToolTexts(app.Services.GetRequiredService<ToolCatalog>(), (language, key) => texts.For(language).Has(key));
        if (missing.Count > 0)
            throw new InvalidOperationException($"Tools that change data need a title and a short text for the page \"AI tools\" (TOOL-03), in Texts/de.txt and Texts/en.txt; missing: {string.Join(", ", missing)}. Example: aitool.save_item.title = Save an item");
    }

    /// <summary>Every missing text of the page "AI tools", as "key (language)", so the start names all of them in one line (the JulOS chief's wish for 1.3).</summary>
    internal static List<string> MissingToolTexts(ToolCatalog catalog, Func<string, string, bool> has)
    {
        var missing = new List<string>();
        foreach (var tool in catalog.Listed(new Permissions(new Dictionary<string, string[]>()), Permissions.AdminRole))
            foreach (var language in new[] { "de", "en" })
                foreach (var key in new[] { $"aitool.{tool.Name}.title", $"aitool.{tool.Name}.text" })
                    if (!has(language, key)) missing.Add($"{key} ({language})");
        return missing;
    }

    /// <summary>One warning at start with the tools, reads too, that may go out and say nothing about it (<see cref="ToolMarks.UnsaidOut"/>, decision 904). It never stops the start.</summary>
    internal static void WarnUnsaidOut(IEnumerable<IService> services, ILogger log)
    {
        var unsaid = ToolMarks.UnsaidOut(services);
        if (unsaid.Count > 0) log.LogWarning("Tools that may give something to the outside but do not say so (set GoesOut = true, which makes a read a write, or, after looking, false): {Tools}.", string.Join(", ", unsaid));
    }

    /// <summary>
    /// Maps the pages of the base (the door, the account, the people, the settings) and of the app, the files under the build id, the contract of the family (<c>/api/health</c> and <c>/api/about</c>, CONTRACT-01, CONTRACT-02) and the installable frame (the manifest, the icons, <c>/sw.js</c>, OPS-04).
    /// </summary>
    public static void MapBase(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<BaseAppOptions>();
        var info = app.Services.GetRequiredService<AppInfo>();
        // every endpoint of base carries its mark and runs only behind UseBase
        var endpoints = app.MapGroup("").WithMetadata(BaseEndpoint.Mark);
        var said = new StrongBox<int>();
        ((IEndpointConventionBuilder)endpoints).Finally(e => RunOnlyBehindBase(e, app.Logger, said));
        endpoints.MapPages(t => Shown(t, options), [typeof(BaseApp).Assembly, .. AppAssemblies(options)]);
        CheckToolTexts(app);
        CheckLanguageNames(app);
        CheckScopeTexts(app);
        _ = app.Services.GetRequiredService<ToolCatalog>();      // the descriptions, the schemas: a tool with no description (Texts/tools.en.txt) stops the start here, not at the first call
        WarnUnsaidOut(app.Services.GetServices<IService>(), app.Logger);
        endpoints.MapJobDoor();                // GET /api/jobs/v1 in every app: a hub with the scope jobs follows the jobs with steps (decision 785, RawDoors.All)
        endpoints.MapToolDoor();               // POST /api/mcp/v1 in every app: the tools as one person, by an access token (RawDoors.All)
        endpoints.MapHealth(info);
        endpoints.MapAbout(info, options);
        PlatformChecks.Check(options, app.Services, app.Services.GetRequiredService<SettingRules>(), app.Services.GetRequiredService<IConfiguration>());      // a wrong declaration for the platform stops the start
        endpoints.MapPlatform(options.Platform);      // GET /api and, with the platform's key, /api/state, /api/connections, /api/actions/{id} and /api/configure (decision 782)
        endpoints.MapHubDoors();
        endpoints.MapOidcDoors();              // the four doors of the outside sign-in (AUTH-19, RawDoors.All)
        endpoints.MapPasskeyDoors();           // the six doors of the passkey ceremony (AUTH-17, RawDoors.All)
        endpoints.MapPushDoors();              // the three doors of the phone push the script of the account page reaches (decision 403, RawDoors.All)
        if (options.Connect is { Enabled: true } connect)
        {
            CheckConnectTexts(app, connect);
            endpoints.MapConnectDoors();         // POST /api/connect/token and DELETE /api/connect/me, only for an app that offers connect (RawDoors.Connect)
        }
        if (options.Outside is { Enabled: true })      // POST /outside/{provider}/connect and GET /outside/{provider}/callback, only for an app that names a provider (RawDoors.Outside)
        {
            endpoints.MapOutsideDoors();
            if (app.Services.GetRequiredService<OutsideStandInGuard>().On) endpoints.MapOutsideStandIn();       // /standin/outside/..., 404 under any host but this machine
        }
        if (options.FilePick is not null) endpoints.MapFileSaveDoor();       // POST /base/files/save, only for an app that sets FilePick (RawDoors.FilePick)
        if (options.Files is { } files) endpoints.MapFileDoors(files);       // POST /files/upload, GET /files/{id} and, with Share, GET /f/{token}; only for an app that sets Files (RawDoors.Files)
        if (options.Desk?.AppIcons is not null) Base.Web.Desk.DeskIconDoor.MapDeskIconDoor(endpoints);       // GET /desk/icons/{id}.png, only for a host that sets DeskOptions.AppIcons (RawDoors.Desk)
        endpoints.MapLiveStream(Base.Ui.NotifyHost.Stream, Permissions.Session, caller => Base.Web.Notifications.Notifier.Topic(caller.UserId));      // the bell and the toast (decision 399): the person's own topic
        endpoints.MapLiveStream(Base.Web.Catalogue.CatalogueJobs.Stream, Permissions.Session, caller => Base.Web.Catalogue.CatalogueJobs.Topic(caller.UserId));      // the catalogue's job keys (decision 995)
        endpoints.MapServiceEndpoints();      // the JSON door of a service that something other than a page calls ([ServiceEndpoint]); every address is on the list a test compares (RawDoors, ServiceEndpoints.Declared)
        var assets = app.Services.GetRequiredService<Assets>();
        AppIcons.MapFamily(endpoints);       // GET /base/app-icons/{name}.svg: the family's 3D pictures, once, same origin (decision 843)
        endpoints.MapPwa(info, options, new Pwa.PagesParts(() => Pwa.PagesWorker(info)), app.Services.GetRequiredService<AppIconFiles>());
    }
}

/// <summary>
/// An address that no page and no file answers (404) shows the page of the base for a browser, in the look of the others, instead of an empty answer. A request that is not for HTML, and an answer that
/// a page or a file made itself (a 404 of its own with an endpoint), stay as they are.
/// </summary>
internal sealed class UnknownAddress(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        await next(ctx);
        if (ctx.Response.StatusCode != StatusCodes.Status404NotFound || ctx.Response.HasStarted || ctx.GetEndpoint() is not null || ctx.Response.ContentLength is > 0 || !ErrorPages.Wants(ctx.Request)) return;
        await ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, Error.NotFound());
    }
}

/// <summary>
/// The catch points of the error reports (decision 784) that the boundary does not have: an exception that comes past it (the answer had begun, so it could not be replaced) and an answer with a status of 500 or more that no exception
/// explains. An exception the boundary took was reported there and marked, so it is not reported twice. It reads the route template of the endpoint, never the path, and does nothing when nobody listens (<see cref="ErrorBuffer.On"/>).
/// </summary>
internal sealed class ErrorReportMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (Exception e) when (e is not OperationCanceledException and not BadHttpRequestException)
        {
            ErrorBuffer.OfRequest(ctx, e);
            throw;
        }
        if (ctx.Response.StatusCode >= StatusCodes.Status500InternalServerError && !ctx.Items.ContainsKey(ErrorBuffer.ReportedKey)
            && ctx.RequestServices.GetService<ErrorBuffer>() is { On: true } buffer)
        {
            ctx.Items[ErrorBuffer.ReportedKey] = true;
            buffer.Status(ctx.Response.StatusCode, ErrorBuffer.RouteOf(ctx));
        }
    }
}

/// <summary>Catches what nobody expected on a page: logs it (one line with the error) and answers with a page that says only that something went wrong, never with a stack trace or the message of the exception.</summary>
internal sealed class PagesErrorBoundary(RequestDelegate next, ILogger<PagesErrorBoundary> log)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (BadHttpRequestException e) when (!ctx.Response.HasStarted)
        {
            var status = e.StatusCode == StatusCodes.Status413PayloadTooLarge ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest;
            await ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, status, 0, "The request is not valid.");
        }
        catch (Exception e) when (e is not OperationCanceledException && !ctx.Response.HasStarted)
        {
            // the ROUTE of the page ("/invite/{token}"), never the path: the path of an invitation holds its token, which the base's own log must never hold (AUTH-11, 1.0 step 6a)
            var route = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no page)";
            log.LogError(e, "Unexpected error in {Method} {Route}", ctx.Request.Method, route);
            ErrorBuffer.OfRequest(ctx, e);        // for the hub, if the app is linked to one (decision 784): the type, the own frames and the route, never the message
            await ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, StatusCodes.Status500InternalServerError, 0, "Something went wrong on the server.");
        }
    }
}
