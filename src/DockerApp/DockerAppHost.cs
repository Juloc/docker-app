using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;
using DockerApp.Backup;
using DockerApp.Caddy;
using DockerApp.Copies;
using DockerApp.Demo;
using DockerApp.Events;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Terminal;
using DockerApp.Updates;

namespace DockerApp;

/// <summary>
/// The app's definition (id, name, roles with their permissions) and the four calls of the base. Everything else (the data sources,
/// the accounts, the door, the guard, the headers, the texts and files) is the base's.
/// </summary>
public static class DockerAppHost
{
    // the app's id is "docker" (DESIGN section 4.3 reserves it); the repository is called docker-app
    public const string AppIdValue = "docker";

    /// <summary>The app's own SQL scripts (<c>Migrations/NNN_name.sql</c>, embedded), in the set named "app" (DATA-02).</summary>
    public static MigrationSet Migrations => MigrationSet.FromAssembly(typeof(DockerAppHost).Assembly, "app");

    private const string AppGroup = "settings.group.app";

    /// <summary>The app's definition. The roles and their permissions are the one table of SEC-03; the role "admin" holds every permission and names none.</summary>
    public static BaseAppOptions Options => new(AppIdValue, "Docker", typeof(DockerAppHost).Assembly)
    {
        // the app's own tables (stacks, their versions, the history, the copies; decision 66): the set is named "app"
        Migrations = [Migrations],
        Description = new Localized("What runs on this machine: every stack and container, its health and the fingerprint of its image.", "Was auf dieser Maschine läuft: jeder Stack und jeder Container, seine Gesundheit und der Fingerabdruck seines Images."),
        Icon = "grid",
        Tools = new Base.Web.ToolDoorOptions(ListPage: 200),    // every tool on one page of tools/list (decision 170): a client that does not follow the cursor still sees them all
        AccentHue = 215,                       // the blue of the app's sign (the owner, 28 Dec 2026): the colour is --accent-color in Assets/app.css (COLOR-01), the same as AccentColor (CONTRACT-02)
        AccentColor = "#3b75c7",
        AppIcon = "docker",                    // the family's picture of Docker: the tab, the installed app and the menu
        // this app has no use for the AI of the centre: its pages and cards stay out
        BaseApp = BasePageSet.All & ~BasePageSet.Ai,
        // the menu: what runs, and the settings at the foot (and in the person menu). Signing in goes through the centre (JulOS): /settings/connect, as in every app of the family.
        Places =
        [
            // the menu is Docker-native (owner's decision 11 Dec 2026): what runs (stacks, containers, images, volumes, networks), then what is done with it; the first page is the stacks (the old briefing is gone, its numbers are the strip of /stacks)
            new("/stacks", "nav.stacks", "list", "docker.read", Also: ["/adopt"]),
            new("/containers", "nav.containers", "cpu", "docker.read"),
            new("/images", "nav.images", "file", "docker.read"),
            new("/volumes", "nav.volumes", "disk", "docker.read"),
            // the networks (decision 87); on a phone it is reached through "More"
            new("/networks", "nav.networks", "globe", "docker.read"),
            new("/updates", "nav.updates", "refresh", "docker.read"),
            // the live log of any container (owner's decision 10 of 9 Dec 2026)
            new("/logs", "nav.logs", "book", "docker.read"),
            // the schedules (decision 91)
            new("/schedules", "nav.schedules", "calendar", "docker.read"),
            new("/history", "nav.history", "clock", "docker.read"),
            new("/databases", "nav.databases", "database", "docker.read"),
            // the phone's bar is the base's: four places and its "More" menu with the rest (base 2.0.0-dev.70, decision 477); the app's own /more page is gone (owner's C8)
            // Settings (UI-12, base 2.0.0-dev.71): the foot place is the one settings page in the app's own menu (the personal areas first, then Administration); the app's own areas are listed there under its own group and each leads back to /settings
            new("/settings", "settings.title", "sliders", BasePermissions.Settings, Foot: true),
            // what messages the events send (decision 75)
            new("/settings/events", "ev.settings.title", "alert", BasePermissions.Settings, SettingsGroup: AppGroup),
            // updates: whether new versions of own apps need a release (decision 255)
            new("/settings/updates", "upd.settings.card", "upload", BasePermissions.Settings, SettingsGroup: AppGroup),
            // how long the copies are kept (decision 62)
            new("/settings/copies", "copies.settings.title", "disk", BasePermissions.Settings, SettingsGroup: AppGroup),
            // the terminals: limits and the days a recording is kept (decision 77)
            new("/settings/terminal", "term.settings.title", "monitor", BasePermissions.Settings, SettingsGroup: AppGroup),
            // the backup of the whole machine (decision 188): sets, targets, the recovery key, the test restore
            new("/backup", "backup.title", "disk", BasePermissions.Settings, SettingsGroup: AppGroup),
            // the connection to Caddy for the addresses of installed apps (decision 73)
            new("/settings/caddy", "install.caddy_title", "globe", BasePermissions.Settings, SettingsGroup: AppGroup),
        ],
        // the one setting of slice 3a: for how many days a copy of a volume is kept (decision 62, OPS-03)
        Settings = [SettingRule.Int(CopyRules.KeepDaysKey, SettingScope.Instance, CopyRules.MinKeepDays, CopyRules.MaxKeepDays),
            // slice 5 (decision 73): where Caddy's door for installed apps is (the key is sealed apart, not a setting)
            new(CaddyClient.AddressKey, SettingScope.Instance, CaddyClient.NormalizeAddress),
            // slice 6 (decision 74): the update window and how often the registries are asked
            SettingRule.Bool(UpdateRules.WindowOnKey, SettingScope.Instance),
            SettingRule.OneOf(UpdateRules.WindowDaysKey, SettingScope.Instance, UpdateRules.DayWords),
            SettingRule.Int(UpdateRules.WindowStartKey, SettingScope.Instance, 0, 23),
            SettingRule.Int(UpdateRules.WindowHoursKey, SettingScope.Instance, 1, UpdateRules.MaxHours),
            SettingRule.Int(UpdateRules.CheckHoursKey, SettingScope.Instance, 1, UpdateRules.MaxCheckHours),
            // slice 7 (decision 75): which events send a message, when a repeat is one line, what a restart loop is
            SettingRule.Bool(EventRules.PushCrashKey, SettingScope.Instance), SettingRule.Bool(EventRules.PushOomKey, SettingScope.Instance),
            SettingRule.Bool(EventRules.PushUnhealthyKey, SettingScope.Instance), SettingRule.Bool(EventRules.PushLoopKey, SettingScope.Instance),
            SettingRule.Bool(EventRules.PushUpdateKey, SettingScope.Instance), SettingRule.Bool(EventRules.PushDiskKey, SettingScope.Instance),
            SettingRule.Int(EventRules.RepeatMinutesKey, SettingScope.Instance, 1, EventRules.MaxRepeat),
            SettingRule.Int(EventRules.LoopRestartsKey, SettingScope.Instance, EventRules.MinLoopRestarts, EventRules.MaxLoopRestarts),
            SettingRule.Int(EventRules.LoopMinutesKey, SettingScope.Instance, 1, EventRules.MaxLoopMinutes),
            // slice 9 (decision 77): how many terminals, how long idle, how long at most, how long a recording is kept
            SettingRule.Int(TerminalRules.MaxSessionsKey, SettingScope.Instance, TerminalRules.MinMaxSessions, TerminalRules.MaxMaxSessions),
            SettingRule.Int(TerminalRules.IdleMinutesKey, SettingScope.Instance, TerminalRules.MinIdleMinutes, TerminalRules.MaxIdleMinutes),
            SettingRule.Int(TerminalRules.MaxMinutesKey, SettingScope.Instance, TerminalRules.MinMaxMinutes, TerminalRules.MaxMaxMinutes),
            SettingRule.Int(TerminalRules.KeepDaysKey, SettingScope.Instance, TerminalRules.MinKeepDays, TerminalRules.MaxKeepDays)],
        // JulOS's store connects with the scope "install" and calls the door /api/install/v1 (docs/INSTALL-CONTRACT.md, SEC-07, CONTRACT-03)
        // the messages to the administrators (events, an AI's terminal) go through the base's outbox to the hub (decision 78, CONTRACT-04)
        SendsHubMessages = true,
        // the one endpoint that is neither a page nor a service: the download of a log as a text file (docker.read, checked in the door)
        RawDoors = [.. LogDoors.Doors, .. BackupDoors.Doors],
        // the right "install" at the hub (decision 183): offered on the connect page, the hub link client (HubStoreClient) uses the stored hub connection
        HubScopes = ["install"],
        // and the hub's AI app may call the tools (Service/*/*.cs) as one person, once an administrator has connected it with the scope "tools" (decision 193)
        Connect = new ConnectOptions { Scopes = [new(StoreDoor.Scope, "connect.scope.install"), new(DockerApp.Apps.StateDoor.Scope, "connect.scope.apps_read"), ConnectScope.Tools] },
        Doors = [new ApiDoor(StoreDoor.Prefix, ctx => ctx.RequestServices.GetRequiredService<ConnectedApps>().PassAsync(ctx, StoreDoor.Scope), 4096),
            // decision 185: the read door of the hub and Caddy for the one list of apps
            new ApiDoor(DockerApp.Apps.StateDoor.Prefix, ctx => ctx.RequestServices.GetRequiredService<ConnectedApps>().PassAsync(ctx, DockerApp.Apps.StateDoor.Scope), 4096)],
        // the owner of the family and the administrator; the centre sends one of these two keys as the role (AUTH-13)
        Roles =
        [
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("owner", new Localized("Owner", "Eigentümer"), ["docker.read", "docker.write"]),
            new("viewer", new Localized("Viewer", "Betrachter"), ["docker.read"]),
        ],
    };

    /// <summary>
    /// Makes the app. The connection string comes from the setting BASE_DB. <paramref name="configure"/> lets a test change the host (for example the test server); <paramref name="options"/> lets it
    /// change the app's definition (a place of the menu that only some roles may open).
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Func<BaseAppOptions, BaseAppOptions>? options = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        DemoMachine.Apply(builder.Configuration, File.Exists);          // the invented machine of a demonstration, off in every normal install
        builder.Services.AddDockerApp();
        builder.Services.AddSingleton<IAccessEnding, AccessEnds>();     // a person whose access ends loses what is open here (C-32)
        if (DemoMachine.On(builder.Configuration)) builder.Services.AddHostedService<DemoSeed>();
        // the place of the databases is in the menu only where there is a shared database server (the string may be put there without a restart); its page stays at its address
        var shared = new SharedDb(builder.Configuration);
        var defined = Options with { Places = [.. Options.Places.Select(place => place.Path == "/databases" ? place with { Check = _ => shared.Configured } : place)] };
        builder.AddBase(options is null ? defined : options(defined));
        var app = builder.Build();
        app.UseBase();
        app.MapBase();
        app.MapBackupDoors();   // GET /api/backup/job/{id}: the poll of the job panel of the backup page (decision 188)
        app.MapLogDoors();      // GET /api/logs/{name}/download: the recent log as a file (a raw door, LogDoors.Doors)
        app.MapStoreImageDoors(); // GET /api/install/v1/apps/{id}/icon and /screenshots/{n}: the stored images of a foreign entry, behind the store's key (decision 197)
        // the live pages (DECISIONS 36): the machine, the log of one container, one action; each stream is guarded like a page
        app.MapLiveStream(LiveNames.StreamMachine, "docker.read", _ => LiveNames.Machine);
        // the values of the lists' cells, in the person's language (CellWatcher)
        app.MapLiveStream(LiveNames.StreamContainerCells, "docker.read", c => LiveNames.CellsTopic("containers", c.Language), []);
        app.MapLiveStream(LiveNames.StreamStackCells, "docker.read", c => LiveNames.CellsTopic("stacks", c.Language), []);
        app.MapLiveStream(LiveNames.StreamLogs, "docker.read", c => LiveNames.LogsTopic(c["name"]), [LiveValue.Check("name", EngineNames.IsPlain, optional: false)]);
        // the same lines for a person who may read the logs of protected containers: a topic of its own (docker.write), see LogFeed
        app.MapLiveStream(LiveNames.StreamLogsAll, "docker.write", c => LiveNames.LogsTopic(c["name"], trusted: true), [LiveValue.Check("name", EngineNames.IsPlain, optional: false)]);
        app.MapLiveStream(LiveNames.StreamAction, "docker.read", c => LiveNames.ActionTopic(c["id"]), [LiveValue.Check("id", id => id.Length == 32 && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f'), optional: false)]);
        app.MapLiveStream(LiveNames.StreamBatch, "docker.read", c => LiveNames.BatchTopic(c["id"]), [LiveValue.Check("id", id => id.Length == 32 && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f'), optional: false)]);
        app.MapLiveStream(LiveNames.StreamUpdate, "docker.read", c => LiveNames.UpdateTopic(c["id"]), [LiveValue.Check("id", id => id.Length == 32 && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f'), optional: false)]);
        app.MapLiveStream(LiveNames.StreamInstall, "docker.read", c => LiveNames.InstallTopic(c["id"]), [LiveValue.Check("id", id => id.Length == 32 && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f'), optional: false)]);
        // the terminal of a container (decision 77): its output follows this stream; keys and sizes go through the services of /api/terminal
        app.MapLiveStream(LiveNames.StreamTerminal, "docker.write", c => LiveNames.TerminalTopic(c["id"]), [LiveValue.Check("id", DockerApp.Terminal.TerminalRules.IsId, optional: false)]);
        return app;
    }

    /// <summary>Brings the schema up to date, writes the setup code to the log while there is no account, then starts.</summary>
    public static async Task StartAsync(WebApplication app)
    {
        await app.StartBaseAsync();
        await app.StartAsync();
    }
}

public static class DockerAppProgram
{
    public static async Task Main(string[] args)
    {
        // two helpers for scripts/measure.sh, throwaway data only: a person with a real password hash and known one-time codes, and the code of the moment for a made-up secret
        if (args is ["seed-person", var name, var password, var secret, var recoveryPrefix, var count]) { await DockerAppTools.SeedPersonAsync(name, password, secret, recoveryPrefix, int.Parse(count)); return; }
        if (args is ["code", var key]) { Console.WriteLine(DockerAppTools.CodeNow(key)); return; }

        // decision 188: opens a set of the machine backup with the recovery key (docs/BACKUP.md); the key is read from standard input
        if (args is ["backup-open", var set, var outFolder]) { Environment.ExitCode = await DockerApp.Backup.BackupOpen.RunAsync(set, outFolder, Console.In, Console.Out, Console.Error, CancellationToken.None); return; }

        if (args is ["store-export", ..]) { Environment.ExitCode = DockerApp.Install.StoreExport.RunCommand(args[1..]); return; }   // decision 181

        var app = DockerAppHost.Build(args);
        await DockerAppHost.StartAsync(app);
        await app.WaitForShutdownAsync();
    }
}

/// <summary>
/// What scripts/measure.sh needs to sign in for real: a person whose password is hashed by the base's own hasher, a made-up authenticator secret, and many one-time recovery
/// codes (a code of the app works once per 30 seconds, so a measurement of twenty sign-ins could not use it). Never a real person: the values come from the script.
/// </summary>
internal static class DockerAppTools
{
    public static async Task SeedPersonAsync(string name, string password, string secret, string recoveryPrefix, int count)
    {
        var app = DockerAppHost.Build([]);
        await app.StartBaseAsync();
        var users = app.Services.GetRequiredService<UserStore>();
        var hasher = app.Services.GetRequiredService<PasswordHasher>();
        var codes = Enumerable.Range(1, count).Select(i => RecoveryCodes.Hash($"{recoveryPrefix}-{i:0000}"));
        await users.CreateAsync(name, await hasher.HashAsync(password), secret, confirmed: true, codes, [Roles.Admin], replacePending: false);
    }

    public static string CodeNow(string secret) => Totp.Hotp(Base32.Decode(secret), TimeProvider.System.GetUtcNow().ToUnixTimeSeconds() / Totp.StepSeconds);
}
