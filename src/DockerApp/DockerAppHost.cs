using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;

namespace DockerApp;

/// <summary>
/// The start app's own part of an app on 1.0: its definition (id, name, roles with their permissions, migrations) and the four calls of the base. Everything else (the data sources,
/// the accounts, the door, the guard, the headers, the texts and files) is the base's.
/// </summary>
public static class DockerAppHost
{
    public const string AppIdValue = "docker-app";

    public static MigrationSet Migrations => MigrationSet.FromAssembly(typeof(DockerAppHost).Assembly, "docker-app");

    /// <summary>The app's definition. The roles and their permissions are the one table of SEC-03; the role "admin" holds every permission and names none.</summary>
    public static BaseAppOptions Options => new(AppIdValue, "Docker", typeof(DockerAppHost).Assembly)
    {
        Migrations = [Migrations],
        Description = new Localized("A small list of things to remember.", "Eine kleine Liste von Dingen, die man nicht vergessen will."),
        Icon = "bookmark",
        // the one setting of the list: the person's own filter, which is also the default of the "open only" choice
        Settings = [SettingRule.Bool("items.hideDone", SettingScope.Person)],
        // the menu: the list, and the settings at the foot (and in the person menu)
        Places =
        [
            new("/", "nav.items", "list", "items.read"),
            new("/ask", "nav.ask", "spark", "items.read"),
            new("/settings", "settings.title", "sliders", Permissions.Session, Foot: true),
        ],
        Roles =
        [
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("member", new Localized("Member", "Mitglied"), ["items.read", "items.write"]),
            new("viewer", new Localized("Viewer", "Leser"), ["items.read"]),
        ],
    };

    /// <summary>The one demo right the start app may grant to a connected app (CONTRACT-03), behind the flag <see cref="ConnectDemoFlag"/>: it shows how an app declares its scopes; nothing in the start app reads what it allows.</summary>
    public static ConnectOptions ConnectDemo => new() { Scopes = [new("demo.read", "connect.scope.demo")] };

    /// <summary>The command-line flag that makes the start app offer connect with <see cref="ConnectDemo"/>. Off by default: without it <c>/connect</c> and <c>/api/connect/…</c> are not there.</summary>
    public const string ConnectDemoFlag = "--connect-demo";

    /// <summary>
    /// Makes the app. The connection string comes from the setting BASE_DB. <paramref name="configure"/> lets a test change the host (for example the test server); <paramref name="options"/> lets it
    /// change the app's definition (a place of the menu that only some roles may open).
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Func<BaseAppOptions, BaseAppOptions>? options = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        var definition = options is null ? Options : options(Options);
        if (args.Contains(ConnectDemoFlag)) definition = definition with { Connect = ConnectDemo };
        builder.AddBase(definition);
        var app = builder.Build();
        app.UseBase();
        app.MapBase();
        // the live channel as an app uses it: a stream of "the list changed" for the person who asks, and a write that publishes it (the notification after a committed write, in this process)
        app.MapLiveStream("/api/live/items", "items.read", caller => "items:" + caller.UserId);
        var live = app.Services.GetRequiredService<LiveHub>();
        app.Services.GetRequiredService<WriteNotifier>().Subscribe(done =>
        {
            if (done.UserId is { } user && done.Service.Namespace == typeof(DockerAppHost).Namespace + ".Items" && done.Service.Name is "CreateItem" or "UpdateItem" or "DeleteItem" or "SetItemDone" or "DeleteItems" or "ApiCreateItem")
            {
                live.Publish("items:" + user, "changed");
                live.PublishRegion("items:" + user, "counts");
            }
        });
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
