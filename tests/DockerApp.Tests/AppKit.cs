// Made from the base (templates/app/tests/AppKit.cs): the app as a real server in memory on a test database, and a signed-in person.
using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// The app started in memory (its own migrations and the base's run at the start, in a schema of its own in the test database) and a person with a real session.
/// The database comes from BASE_TEST_DB (<c>base/tools/check.sh</c> and the CI workflow set it); without it a test is skipped on a developer's machine and fails in CI (TEST-01).
/// </summary>
internal sealed class AppKit : IAsyncDisposable
{
    /// <summary>The one name of the test database's setting. A test of its own that needs the database calls <see cref="Database"/> instead of reading a variable of its own.</summary>
    public const string DatabaseVariable = "BASE_TEST_DB";

    /// <summary>The connection string of the test database; skips the test without one on a developer's machine and fails it in CI (TEST-01).</summary>
    public static string Database() => TestDbGuard.Require(DatabaseVariable);

    /// <summary>
    /// The app's hosted services that are background work (a scheduler, an importer, a poller: anything that does something by itself while the app runs). The app lists their classes here;
    /// <c>AppKit.StartAsync(background: false)</c> starts the app without them, so a test of a page or a service is not disturbed by work that nobody asked for. The base's own hosted services are not
    /// background work in this sense and always run. A service registered by its class (<c>AddHostedService&lt;T&gt;()</c>) or by a factory (<c>AddHostedService(sp =&gt; new T(...))</c>, found by the type the factory returns) can be named; a factory that returns the interface (<c>Func&lt;IServiceProvider, IHostedService&gt;</c>) hides its class, so it cannot.
    /// Every poller of the app is listed: a watcher that was left out (the machine's, the databases') ran its first look while a test was at work and wrote over what the test had set up.
    /// </summary>
    private static readonly Type[] BackgroundWork = [typeof(StartAdopter), typeof(CatalogWatcher), typeof(DockerApp.Backup.BackupWatcher), typeof(MachineWatcher), typeof(DatabaseWatcher),
        typeof(LoadWatcher), typeof(CellWatcher), typeof(TerminalWatcher), typeof(CopyExpiry), typeof(UpdateWindow), typeof(ScheduleWatcher), typeof(DockerApp.Install.SourceWatcher)];

    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
    private const string Ip = "192.0.2.7";

    private readonly string _schema = "t_" + Guid.NewGuid().ToString("N");
    private NpgsqlDataSource _data = null!;
    public WebApplication App { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;

    public static async Task<AppKit> StartAsync(bool background = true, Action<WebApplicationBuilder>? more = null, Func<Base.Web.BaseAppOptions, Base.Web.BaseAppOptions>? options = null)
    {
        var admin = Database();
        var kit = new AppKit();
        await using (var source = NpgsqlDataSource.Create(admin)) await using (var cmd = source.CreateCommand($"create schema {kit._schema}")) await cmd.ExecuteNonQueryAsync();
        var connection = new NpgsqlConnectionStringBuilder(admin) { SearchPath = kit._schema, MaxPoolSize = 20, ConnectionIdleLifetime = 15 }.ConnectionString;
        kit._data = NpgsqlDataSource.Create(connection);
        kit.App = DockerAppHost.Build([], b =>
        {
            b.Configuration["BASE_DB"] = connection;
            b.Configuration["BASE_SECRET_KEY"] = Key;
            b.Configuration["BASE_SETUP_CODE"] = "TEST-CODE-0000";
            // never the machine's real engine: a CI runner has /var/run/docker.sock, so "no Docker" is a path that cannot exist; a test with an engine sets its fake's socket in `more`
            b.Configuration["DOCKER_SOCKET"] = "/nonexistent/docker.sock";
            // the drift check before a roll-out (decision 185) is off unless a test of it asks for it: the other tests seed stored versions that do not describe the stand-in engine's containers
            b.Configuration["DOCKER_DRIFT"] = "off";
            b.Configuration["DOCKER_CATALOG_AUTO"] = "off";
            // the backup point before a roll-out (decision 187) is off unless a test of it asks for it: the other tests have no backup folder
            b.Configuration["DOCKER_POINTS"] = "off";
            b.WebHost.UseTestServer();
            b.Configuration["DOCKER_DISK_PATH"] = "/nonexistent";      // never the machine's own disk: a full one would queue a message in the middle of a test
            more?.Invoke(b);
            // the test server knows no client address: every request comes from the same made-up one, as it would from one browser
            b.Services.AddTransient<IStartupFilter, ClientFilter>();
            if (!background && BackgroundWork.Length > 0) b.Host.UseServiceProviderFactory(new WithoutBackgroundWork(BackgroundWork));
        }, options);
        await DockerAppHost.StartAsync(kit.App);
        kit.Client = kit.App.GetTestClient();
        return kit;
    }

    /// <summary>Takes the listed hosted services out of the registrations at the moment the container is made, after the app has registered everything (so the app's own Build need not know).</summary>
    private sealed class WithoutBackgroundWork(Type[] types) : IServiceProviderFactory<IServiceCollection>
    {
        public IServiceCollection CreateBuilder(IServiceCollection services) => services;

        public IServiceProvider CreateServiceProvider(IServiceCollection services)
        {
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) && MadeType(d) is { } t && types.Any(x => x.IsAssignableFrom(t))).ToList()) services.Remove(d);
            return new DefaultServiceProviderFactory().CreateServiceProvider(services);
        }

        /// <summary>The class a registration makes: its implementation type, or, for a factory, the type the factory returns (<c>AddHostedService(sp => new T())</c> stores a <c>Func&lt;IServiceProvider, T&gt;</c>).</summary>
        internal static Type? MadeType(ServiceDescriptor d) =>
            d.ImplementationType ?? (d.ImplementationFactory?.GetType() is { IsGenericType: true } f && f.GetGenericTypeDefinition() == typeof(Func<,>) ? f.GetGenericArguments()[1] : null);
    }

    private sealed class ClientFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, n) => { ctx.Connection.RemoteIpAddress ??= IPAddress.Parse(Ip); return n(ctx); });
            next(app);
        };
    }

    /// <summary>A person with a made-up password hash that no password matches (nobody can sign in with it) and a session; returns the id and the cookie value.</summary>
    public async Task<(Guid Id, string Token)> AddPersonAsync(string name, string role)
    {
        var users = App.Services.GetRequiredService<UserStore>();
        var sessions = App.Services.GetRequiredService<SessionStore>();
        var user = await users.CreateAsync(name, "!no-password-matches-this", "made-up-secret", confirmed: true, [], [role], replacePending: false);
        return (user.Id, await sessions.CreateAsync(user.Id, Ip, "test agent"));
    }

    /// <summary>Runs one statement of a script of this test project (a file next to the test binary) with the person's id as $1.</summary>
    public async Task SeedAsync(string file, Guid person)
    {
        await using var cmd = _data.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, file)));
        cmd.Parameters.Add(new NpgsqlParameter { Value = person });
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Runs one statement of a test against the test schema (set up or look at a row that no service of the app gives).</summary>
    public async Task<object?> ScalarAsync(string sql)
    {
        await using var cmd = _data.CreateCommand(sql);
        return await cmd.ExecuteScalarAsync();
    }

    /// <summary>The person's session counts as confirmed just now (what a sign-in or the confirm page does: the proof of AUTH-15).</summary>
    public async Task ConfirmAsync(Guid person)
    {
        await using var cmd = _data.CreateCommand("update sessions set confirmed_at = now() where user_id = $1");
        cmd.Parameters.Add(new NpgsqlParameter { Value = person });
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>The lines of the security history whose event starts with a prefix: (event, detail), oldest first.</summary>
    public async Task<List<(string Event, string Detail)>> AuditAsync(string prefix)
    {
        await using var cmd = _data.CreateCommand("select event, coalesce(detail, '') from account_audit where event like $1 order by at");
        cmd.Parameters.Add(new NpgsqlParameter { Value = prefix + "%" });
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<(string, string)>();
        while (await reader.ReadAsync()) rows.Add((reader.GetString(0), reader.GetString(1)));
        return rows;
    }

    public HttpRequestMessage Get(string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(DockerAppHost.AppIdValue), https: false) + "=" + token);
        return request;
    }

    /// <summary>A form the browser would send: the same origin and the "X-Base" header that the page's own script adds (SEC-04), the person's cookie, and the fields.</summary>
    public HttpRequestMessage Post(string url, string token, params (string Name, string Value)[] fields)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))) };
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(DockerAppHost.AppIdValue), https: false) + "=" + token);
        request.Headers.Add("Origin", Client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        request.Headers.Add("X-Base", "1");
        return request;
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (App is not null) await App.DisposeAsync();
        await _data.DisposeAsync();
        await using var admin = NpgsqlDataSource.Create(Database());
        await using var cmd = admin.CreateCommand($"drop schema {_schema} cascade");
        await cmd.ExecuteNonQueryAsync();
    }
}
