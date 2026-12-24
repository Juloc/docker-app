using System.Net;
using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Actions;
using DockerApp.Caddy;
using DockerApp.Databases;
using DockerApp.Deploy;
using DockerApp.Install;
using DockerApp.Stacks;
using DockerApp.Machine;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>A stand-in for Caddy's door of the apps (decision 73): a proposal, a route that is asked for and becomes active, and a removal; it records what it was asked and with which key.</summary>
internal sealed class FakeCaddy : IAsyncDisposable
{
    private readonly WebApplication _app;
    public readonly List<string> Calls = [];
    public readonly List<string> Bodies = [];
    public string? Key;
    public string RouteAnswer = "active";
    public string Reason = "";
    /// <summary>Caddy's <c>why</c> of a refusal (<c>held_by_hand</c>, <c>held_by_app</c>); empty for none.</summary>
    public string Why = "";
    /// <summary>The proposal says <c>adopt: true</c> (Caddy would take the hand route), and a PUT that carries <c>adopt</c> is answered <c>adopted: true</c> (decision 172).</summary>
    public bool Adopt;
    /// <summary>The query of each proposal asked, in order.</summary>
    public readonly List<string> Queries = [];
    public int Status = 200;
    /// <summary>What a DELETE of a route answers: the real Caddy says 202 (the route is removing).</summary>
    public int DeleteStatus = 202;
    public string Address { get; }

    public FakeCaddy()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        _app = b.Build();
        _app.Run(async c =>
        {
            lock (Calls) { Calls.Add(c.Request.Method + " " + c.Request.Path.Value!["/api/apps/v1".Length..]); Key = c.Request.Headers.Authorization.ToString(); }
            var body = await new StreamReader(c.Request.Body).ReadToEndAsync();
            if (body.Length > 0) lock (Calls) Bodies.Add(body);
            if (c.Request.Path.Value!.Contains("/proposal/", StringComparison.Ordinal)) lock (Calls) Queries.Add(c.Request.QueryString.Value ?? "");
            if (Status != 200) { c.Response.StatusCode = Status; return; }
            var path = c.Request.Path.Value!["/api/apps/v1".Length..];
            c.Response.ContentType = "application/json";
            if (path.StartsWith("/proposal/")) await c.Response.WriteAsync("{\"host\":\"" + path["/proposal/".Length..] + ".home.example.com\",\"label\":\"" + path["/proposal/".Length..] + "\",\"domain\":\"home.example.com\"" + (Adopt ? ",\"adopt\":true" : "") + "}");
            else if (c.Request.Method == "DELETE") c.Response.StatusCode = DeleteStatus;
            else await c.Response.WriteAsync("{\"state\":\"" + RouteAnswer + "\"" + (Reason.Length > 0 ? ",\"reason\":\"" + Reason + "\"" : "") + (Why.Length > 0 ? ",\"why\":\"" + Why + "\"" : "") + (Adopt && body.Contains("\"adopt\":true", StringComparison.Ordinal) ? ",\"adopted\":true" : "") + "}");
        });
        _app.Start();
        Address = _app.Urls.First() + "/api/apps/v1";
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

/// <summary>
/// Slice 5, the install job against the stand-ins (decision 73): the stand-in engine and Compose, a throwaway shared database server, a stand-in Caddy. A family app and a foreign program are installed, a failure takes back what the job made, a database with a table is
/// kept, there is no address without Caddy, the AI review says so without an AI, and an exception of the catalog counts only after a person said yes. Needs the test database (BASE_TEST_DB).
/// </summary>
[Collection(SharedServerCollection.Name)]
public partial class InstallTests(SharedServer server)
{
    private const string Digest = "sha256:1111111111111111111111111111111111111111111111111111111111111111";
    private const string ImageName = "registry.example.com/todo/web";
    private const string CaddyKey = "cdy_abc123_0123456789abcdefghij0123456789";

    private readonly string _n = Guid.NewGuid().ToString("N")[..8];     // 8, not 4: with about a hundred tests in the class, 4 hex letters met twice now and then (a later test found the earlier one's database: db_exists)
    private string App => "t" + _n + server.Suffix[..5];
    private string ImageRef => ImageName + "@" + Digest;

    private const string NoMount = "services:\n  web:\n    image: {{image}}\n    environment:\n      - DB=${DB_CONNECTION}\n";

    // the shapes of the family: the data volume is mounted at /data (finance, todo, calendar, remote and school-notes) or by its subfolder app (files, pages)
    private const string Short = NoMount + "    volumes:\n      - data:/data\n";
    private const string Subpath = NoMount + "    volumes:\n      - type: volume\n        source: data\n        target: /data\n        volume:\n          subpath: app\n";

    private string Catalog(string extra = "", string compose = NoMount) =>
        "{\"apps\":[{\"id\":\"" + App + "\",\"versions\":[{\"version\":\"1.0.0\",\"fingerprint\":\"" + Digest + "\"}],\"install\":{\"label\":\"Todo\",\"image\":\"" + ImageName +
        "\",\"compose\":\"" + compose.Replace("\n", "\\n", StringComparison.Ordinal) + "\",\"service\":\"web\",\"port\":8080,\"database\":true,\"reach\":\"home\"" + extra + "}}]}";

    private string Rendered(string name, string image) => "{\"name\":\"" + name + "\",\"services\":{\"web\":{\"image\":\"" + image + "\"}}}";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit; public required FakeEngine Engine; public required FakeCompose Compose; public required string Data, Owner; public FakeCaddy? Caddy;
        public InstallDesk Desk => Kit.App.Services.GetRequiredService<InstallDesk>();
        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        public Actor Person = new("person", "Test Owner", null);

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            if (Caddy is not null) await Caddy.DisposeAsync();
            try { Directory.Delete(Data, true); } catch (IOException) { }
        }

        public async Task<Result<TOut>> CallAsync<TService, TIn, TOut>(TIn input, Via via = Via.Browser) where TService : Service<TIn, TOut>
        {
            Caller? person;
            await using (var first = Kit.App.Services.CreateAsyncScope())
            {
                var reader = first.ServiceProvider.GetRequiredService<RequestScope>();
                reader.Enter();
                person = await reader.ResolveCallerAsync(Owner, TestContext.Current.CancellationToken);
            }
            await using var scope = Kit.App.Services.CreateAsyncScope();
            var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
            request.Enter();
            request.UseCaller(person! with { Via = via });
            return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
        }

        /// <summary>A call of a Door service as the store makes it: the door's own check has passed (no person, no session); the check itself is the base's.</summary>
        public async Task<Result<TOut>> DoorAsync<TService, TIn, TOut>(TIn input) where TService : Service<TIn, TOut>
        {
            await using var scope = Kit.App.Services.CreateAsyncScope();
            var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
            request.Enter();
            request.MarkDoorPassed();
            return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
        }

        public async Task<string> ScalarAsync(string sql) => (await Db.ScalarAsync<object>(sql, default))?.ToString() ?? "";

        public async Task<InstallView> DoneAsync(string id)
        {
            for (var i = 0; i < 600; i++)
            {
                if (Desk.Find(id) is { Done: true } v) return v;
                await Task.Delay(25, TestContext.Current.CancellationToken);
            }
            throw new TimeoutException("the install did not end");
        }

        public async Task<InstallView> QuestionAsync(string id)
        {
            for (var i = 0; i < 600; i++)
            {
                if (Desk.Find(id) is { Question: not null } v) return v;
                await Task.Delay(25, TestContext.Current.CancellationToken);
            }
            throw new TimeoutException("no question came");
        }
    }

    private async Task<Rig> StartAsync(string catalog, bool caddy = false, string? dbNetwork = null)
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var data = Directory.CreateTempSubdirectory("installdata").FullName;
        var file = Path.Combine(data, "catalog.json");
        File.WriteAllText(file, catalog);
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_HEALTH"] = Path.Combine(data, "health.json");
            b.Configuration["DOCKER_CATALOG"] = file;
            b.Configuration["DOCKER_SHARED_DB"] = server.InstallerConnection;
            b.Configuration["BASE_DATA"] = data;
            if (dbNetwork is not null) b.Configuration["DOCKER_DB_NETWORK"] = dbNetwork;
            Directory.CreateDirectory(Path.Combine(data, "backups"));
            b.Configuration["DOCKER_BACKUP_DIR"] = Path.Combine(data, "backups");
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = Path.Combine(data, "backups");
            b.Configuration["DOCKER_PROTECTED"] = "julos,caddy";
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(20), 2, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20), 0));
            b.Services.AddSingleton(new InstallTiming(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(1)));
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var rig = new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data, Owner = owner.Token };
        if (caddy)
        {
            rig.Caddy = new FakeCaddy();
            await kit.App.Services.GetRequiredService<SettingsStore>().SetInstanceAsync(CaddyClient.AddressKey, JsonSerializer.Serialize(rig.Caddy.Address));
            await using var tx = await SqlTx.BeginAsync(rig.Db, default);
            await kit.App.Services.GetRequiredService<CaddyKeyStore>().SetAsync(tx, CaddyKey, default);
            await tx.CommitAsync(default);
        }
        return rig;
    }

    /// <summary>What the stand-in engine and Compose need for the app to come up: its rendered file, and a container that the first `up` makes (none runs before the install: a project of that name on the machine would stop it).</summary>
    private void Runs(Rig rig, string name, string image)
    {
        rig.Compose.Config(Rendered(name, image), name);
        rig.Compose.Creates("up", 1, name, "web", image);
    }

    [Fact]
    public async Task The_compose_of_an_install_tells_the_app_which_proxy_to_believe()
    {
        const string behind = "services:\n  web:\n    image: {{image}}\n    environment:\n      - DB=${DB_CONNECTION}\n    networks:\n      - proxy\nnetworks:\n  proxy:\n    external: true\n";
        await using var rig = await StartAsync(Catalog(compose: behind));
        Runs(rig, App, ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(error);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id!)).Outcome);
        var text = await rig.ScalarAsync($"select v.compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}' and v.version = 1");
        Assert.Contains("      - BASE_PROXY_TRUSTED=caddy\n", text);
        Assert.Equal("1", await rig.ScalarAsync("select count(*)::text from history where action = 'stack.proxy_trusted'"));

        // a reinstall keeps a value the running file has of its own, and says nothing was added
        await rig.Db.ExecAsync("update stack_versions set compose = replace(compose, 'BASE_PROXY_TRUSTED=caddy', 'BASE_PROXY_TRUSTED=own')", default);
        var (again, refused) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default);
        Assert.Null(refused);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(again!)).Outcome);
        var next = await rig.ScalarAsync($"select v.compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}' and v.version = s.current_version");
        Assert.Contains("      - BASE_PROXY_TRUSTED=own\n", next);
        Assert.Equal("1", await rig.ScalarAsync("select count(*)::text from history where action = 'stack.proxy_trusted'"));
    }

    [Fact]
    public async Task A_reinstall_keeps_an_added_setting_and_refuses_an_own_port_before_anything_is_written()
    {
        await using var rig = await StartAsync(Catalog(compose: Short));
        Runs(rig, App, ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(error);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id!)).Outcome);
        var request = new InstallRequest(App, null, null, null, false, null, null, true);
        // what a person changes is a new version of their own
        async Task EditAsync(Func<string, string> change)
        {
            var stacks = rig.Kit.App.Services.GetRequiredService<StackStore>();
            await using var tx = await SqlTx.BeginAsync(rig.Db, default);
            var row = (await stacks.FindAsync(tx, App, default))!;
            var now = (await stacks.VersionAsync(tx, row.Id, row.CurrentVersion!.Value, default))!;
            var next = await stacks.AddVersionAsync(tx, row.Id, new NewVersion(change(now.Compose), now.Env, "mine", "person", "test"), default);
            await stacks.SetCurrentAsync(tx, row.Id, next, default);
            await tx.CommitAsync(default);
        }
        await EditAsync(c => c.Replace("environment:\n", "environment:\n      - TZ=Europe/Berlin\n"));
        var (again, refused) = await rig.Desk.StartAsync(rig.Person, null, request, true, default);
        Assert.Null(refused);
        var view = await rig.DoneAsync(again!);
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Contains("web TZ", view.Steps.Single(s => s.Key == "stack").Detail);
        Assert.Contains("TZ=Europe/Berlin", await rig.ScalarAsync("select v.compose from stack_versions v join stacks s on s.id = v.stack_id where v.version = s.current_version"));
        // and an own port: nothing is written
        await EditAsync(c => c.Replace("    environment:\n", "    ports:\n      - \"9000:9000\"\n    environment:\n"));
        var versions = await rig.ScalarAsync("select count(*)::text from stack_versions");
        var (third, none) = await rig.Desk.StartAsync(rig.Person, null, request, true, default);
        Assert.Null(none);
        var stopped = await rig.DoneAsync(third!);
        Assert.Equal("own_changes", stopped.Outcome);
        Assert.Contains("own:web: ports", stopped.Warnings);
        Assert.Equal(versions, await rig.ScalarAsync("select count(*)::text from stack_versions"));
    }

    [Fact]
    public async Task A_family_app_is_installed_with_its_database_its_version_one_its_history_and_its_address()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        Runs(rig, App, ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(error);
        var cut = await rig.QuestionAsync(id!);                                                                 // the address is asked, with Caddy's proposal
        Assert.Equal("address", cut.Question!.Key);
        Assert.Null(rig.Desk.Answer(id!, new InstallAnswer(id!, null, "home", false, false)));
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.All(view.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Equal(App + ".home.example.com", view.Address);

        Assert.Equal("1", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
        Assert.Equal("family", await rig.ScalarAsync($"select kind from stacks where name = '{App}'"));
        Assert.Equal(App + ".home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Equal("1", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
        // the image runs only by its fingerprint, and the password is in the sealed settings and nowhere else
        Assert.Equal(["config", "config", "pull", "up"], rig.Compose.Commands().Take(4));
        Assert.Contains(ImageRef, rig.Compose.SeenCompose(1) ?? "");
        var env = rig.Compose.SeenEnv(rig.Compose.Calls().Count) ?? "";
        var password = env.Split('\n').First(l => l.StartsWith("DB_PASSWORD=")).Split('=', 2)[1];
        Assert.True(password.Length >= 32);
        var everything = await rig.ScalarAsync("select coalesce(string_agg(coalesce(target, '') || result, ' '), '') from history") + string.Join(" ", (await rig.Kit.AuditAsync("")).Select(a => a.Detail)) + JsonSerializer.Serialize(view);
        Assert.DoesNotContain(password, everything);
        // every step is a line of the history, and the whole is one more
        var actions = (await rig.ScalarAsync("select string_agg(action, ',' order by id) from history")).Split(',');
        Assert.Contains("app.install", actions);
        foreach (var step in InstallRules.CatalogSteps) Assert.Contains("install.step." + step, actions);
        Assert.Equal(["docker.install.start", "docker.install.done"], (await rig.Kit.AuditAsync("docker.install.")).Select(a => a.Event));
        // Caddy was asked with the key, for the right upstream, for the home network and unprotected
        Assert.Contains("PUT /routes/" + App + ".home.example.com", rig.Caddy!.Calls);
        Assert.Equal("Bearer " + CaddyKey, rig.Caddy.Key);
        Assert.Contains("\"upstream\":\"" + App + "-web-1:8080\"", rig.Caddy.Bodies.Single());
        Assert.Contains("\"reach\":\"home\"", rig.Caddy.Bodies.Single());
        Assert.Contains("\"protected\":false", rig.Caddy.Bodies.Single());
    }

    [Fact]
    public async Task Without_a_key_for_caddy_the_install_works_and_says_there_is_no_address()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Null(view.Address);
        Assert.Equal("1", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
        Assert.Equal("", await rig.ScalarAsync($"select coalesce(address, '') from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task An_install_shows_its_outcome_only_when_its_history_row_is_ended_and_the_machine_already_shows_the_new_stack()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.NotNull(view.Finished);
        Assert.Equal("ok", await rig.ScalarAsync("select result from history where action = 'app.install'"));
        Assert.Contains(rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().Current.Stacks, st => st.Name == App);
        Assert.Equal(["docker.install.start", "docker.install.done"], (await rig.Kit.AuditAsync("docker.install.")).Select(a => a.Event));
        Assert.Null(rig.Desk.Running);
    }

    [Fact]
    public async Task A_failure_takes_back_the_stack_the_containers_and_an_empty_database()
    {
        await using var rig = await StartAsync(Catalog());
        rig.Compose.Config(Rendered(App, ImageRef), App);                                                      // up changes nothing: the app never runs
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("not_running", view.Outcome);
        Assert.Contains(view.Steps, s => s.State == StepState.Failed);
        Assert.Empty(view.Kept);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.False(Directory.Exists(Path.Combine(rig.Data, "stacks", App)));
        Assert.Equal("0", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
        Assert.Equal("0", (await server.SuperScalarAsync<long>($"select count(*) from pg_roles where rolname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
        Assert.Contains("down", rig.Compose.Commands());
        Assert.Equal(["docker.install.start", "docker.install.failed"], (await rig.Kit.AuditAsync("docker.install.")).Select(a => a.Event));
    }

    [Fact]
    public async Task A_failure_before_the_start_drops_the_database_and_role_even_when_the_app_role_cannot_log_in()
    {
        await using var rig = await StartAsync(Catalog());
        rig.Compose.Config("{\"name\":\"" + App + "\",\"services\":{\"web\":{\"image\":\"" + ImageRef + "\",\"privileged\":true}}}", App);   // the check refuses it, before any start
        rig.Compose.Sleep("config", 1);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        for (var i = 0; i < 400 && rig.Desk.Find(id!)!.Steps.First(s => s.Key == "check").State != StepState.Run; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        await server.SuperInAsync(DockerApp.Databases.DbNames.Database(App), $"alter role \"{DockerApp.Databases.DbNames.Role(App)}\" nologin");      // a count as the app's role would now fail
        var view = await rig.DoneAsync(id!);
        Assert.Equal("unsafe_compose", view.Outcome);
        Assert.DoesNotContain("start", view.Steps.Where(s => s.State != StepState.Wait).Select(s => s.Key));
        Assert.Empty(view.Kept);
        Assert.Equal("0", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
        Assert.Equal("0", (await server.SuperScalarAsync<long>($"select count(*) from pg_roles where rolname = '{DockerApp.Databases.DbNames.Role(App)}'")).ToString());
    }

    [Fact]
    public async Task A_database_that_holds_a_table_is_never_dropped_by_a_rollback()
    {
        await using var rig = await StartAsync(Catalog());
        rig.Compose.Config(Rendered(App, ImageRef), App);
        rig.Compose.Sleep("up", 1);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        for (var i = 0; i < 400 && rig.Desk.Find(id!)!.Steps.First(s => s.Key == "start").State != StepState.Run; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        await server.SuperInAsync(DockerApp.Databases.DbNames.Database(App), "create table made_by_the_app (id int)");
        var view = await rig.DoneAsync(id!);
        Assert.Equal("not_running", view.Outcome);
        Assert.Equal(["database"], view.Kept);
        Assert.Equal("1", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task An_exception_of_the_catalog_counts_only_after_a_person_said_yes_and_never_through_the_door()
    {
        const string extra = ",\"exceptions\":[{\"kind\":\"port\",\"value\":\"8080\"}]";
        await using var rig = await StartAsync(Catalog(extra));
        Runs(rig, App, ImageRef);
        // the store's door never reads the allowance: it asks the person's page, which nobody answers, so the install ends not confirmed
        var (door, _) = await rig.Desk.StartAsync(new Actor("person", "julos-store", null), null, new InstallRequest(App, null, null, null, true), false, default);
        var asked = await rig.QuestionAsync(door!);
        Assert.Equal("exceptions", asked.Question!.Key);
        Assert.Null(rig.Desk.Answer(door!, new InstallAnswer(door!, null, null, null, false)));
        Assert.Equal("not_confirmed", (await rig.DoneAsync(door!)).Outcome);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stack_exceptions"));
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        // a person's yes in the browser grants what the entry lists
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        await rig.QuestionAsync(id!);
        Assert.Null(rig.Desk.Answer(id!, new InstallAnswer(id!, null, null, null, true)));
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id!)).Outcome);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_exceptions"));
    }

    private string RenderedOnDbNet(string name, string image) =>
        "{\"name\":\"" + name + "\",\"services\":{\"web\":{\"image\":\"" + image + "\",\"networks\":{\"default\":null,\"db-apps\":null}}},\"networks\":{\"default\":{\"name\":\"" + name + "_default\"},\"db-apps\":{\"name\":\"db-apps\",\"external\":true}}}";

    private async Task<string> InstallOnDbNetAsync(Rig rig)
    {
        rig.Compose.Config(RenderedOnDbNet(App, ImageRef), App);
        rig.Compose.Creates("up", 1, App, "web", ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        // the outcome with its steps, so a surprise says which step ended it and why
        return view.Outcome == "unsafe_compose" || view.Outcome == "ok_no_address" ? view.Outcome : view.Outcome + " [" + string.Join("; ", view.Steps.Select(s => s.Key + "=" + s.State + ":" + s.Detail)) + "]";
    }

    [Fact]
    public async Task An_app_with_a_shared_database_may_join_the_database_network_in_its_install_and_in_every_later_update_and_no_other_app_may()
    {
        await using var rig = await StartAsync(Catalog());
        Assert.Equal("ok_no_address", await InstallOnDbNetAsync(rig));          // no Caddy here: no address, the install itself is ok
        Assert.Equal("True", await rig.ScalarAsync($"select shared_db from stacks where name = '{App}'"));
        // a later save of the installed stack passes the same check
        var deploy = rig.Kit.App.Services.GetRequiredService<DeployDesk>();
        var saved = await deploy.SaveAsync(rig.Person, null, App, "services:\n  web:\n    image: registry.example.com/x:2\n", null, "later", 1, true, "app.edit", default);
        Assert.True(saved.Ok, saved.Error?.Code);
    }

    [Fact]
    public async Task An_app_without_a_shared_database_is_refused_the_database_network_and_so_is_every_app_when_the_setting_is_empty()
    {
        await using var plain = await StartAsync(Catalog().Replace("\"database\":true", "\"database\":false", StringComparison.Ordinal));
        Assert.Equal("unsafe_compose", await InstallOnDbNetAsync(plain));
        Assert.Equal("0", await plain.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        await using var off = await StartAsync(Catalog(), dbNetwork: "");
        Assert.Equal("unsafe_compose", await InstallOnDbNetAsync(off));
    }

    [Fact]
    public async Task A_foreign_program_is_checked_saved_as_version_one_and_rolled_out_and_a_refused_file_makes_nothing()
    {
        await using var rig = await StartAsync(Catalog());
        const string name = "other-tool";
        rig.Compose.Config(Rendered(name, "registry.example.com/other:1"), name);
        rig.Compose.Creates("up", 1, name, "web", "registry.example.com/other:1");
        var input = new ForeignInput(name, "services:\n  web:\n    image: registry.example.com/other:1\n", "A=1\n", false);
        var started = await rig.CallAsync<StartForeignByPerson, ForeignInput, InstallStarted>(input);
        Assert.True(started.Ok, started.Error?.Code);
        var view = await rig.DoneAsync(started.Value!.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal("foreign", await rig.ScalarAsync($"select kind from stacks where name = '{name}'"));
        Assert.Equal("1", await rig.ScalarAsync($"select current_version from stacks where name = '{name}'"));
        Assert.Equal(["stack", "check", "start"], view.Steps.Select(s => s.Key));
        Assert.Equal("0", (await server.SuperScalarAsync<long>("select count(*) from pg_database where datname like 'app\\_other%'")).ToString());

        rig.Compose.Config("{\"name\":\"bad-one\",\"services\":{\"web\":{\"image\":\"x:1\",\"privileged\":true}}}", "bad-one");
        var bad = await rig.CallAsync<StartForeignByPerson, ForeignInput, InstallStarted>(new("bad-one", "services:\n  web:\n    image: x:1\n    privileged: true\n", "", false));
        var ended = await rig.DoneAsync(bad.Value!.Id);
        Assert.Equal("unsafe_compose", ended.Outcome);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks where name = 'bad-one'"));
    }

    [Fact]
    public async Task The_review_of_a_foreign_file_says_so_without_an_ai_and_the_person_may_go_on()
    {
        await using var rig = await StartAsync(Catalog());
        rig.Compose.Config(Rendered("other-tool", "registry.example.com/other:1"), "other-tool");
        var review = await rig.CallAsync<ReviewForeign, ForeignInput, ForeignReview>(new("other-tool", "services:\n  web:\n    image: registry.example.com/other:1\n", "SECRET=hunter2\n", true));
        Assert.True(review.Ok, review.Error?.Code);
        Assert.Null(review.Value!.Ai);
        Assert.NotNull(review.Value.AiCode);                                                                    // ai_off: no hub, no AI; the check stands on its own
        Assert.Empty(review.Value.Refusals);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks"));
    }

    [Fact]
    public async Task An_uninstall_asks_caddy_to_drop_the_address_stops_the_stack_and_keeps_the_data()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        Runs(rig, App, ImageRef);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, "todo.home.example.com", "home", false, false), true, default);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        var (gone, error) = await rig.Desk.UninstallAsync(rig.Person, null, App, default);
        Assert.Null(error);
        var view = await rig.DoneAsync(gone!);
        Assert.Equal("ok", view.Outcome);
        Assert.Contains("DELETE /routes/todo.home.example.com", rig.Caddy!.Calls);
        Assert.Empty(view.Warnings);                                                                            // Caddy's 202 (removing) is an answer of success, not address_kept
        Assert.Contains("down", rig.Compose.Commands());
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Contains("database", view.Kept);
        Assert.Equal("1", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
    }

    [Fact]
    public async Task One_install_at_a_time_a_stack_that_exists_and_a_protected_name_are_refused_before_anything_is_made()
    {
        await using var rig = await StartAsync(Catalog());
        Assert.Equal("protected", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest("julos", null, null, null, false), true, default)).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest("nothing-here", null, null, null, false), true, default)).Error!.Kind);
        Assert.Equal("invalid", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, "not a host", null, null, false), true, default)).Error!.Code);
        Assert.Empty(rig.Compose.Commands());
        rig.Compose.Config(Rendered(App, ImageRef), App);
        var (first, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Equal("install_busy", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default)).Error!.Code);
        await rig.DoneAsync(first!);
    }

    private const string HubCode = "jos_inst_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789";
    private static HubLink Link(string hub = "https://hub.example.com", string code = HubCode) => new(hub, code);

    [Fact]
    public async Task The_proposal_of_an_address_comes_from_caddy_with_the_defaults_of_the_entry_and_without_a_key_it_is_not_guessed()
    {
        await using (var none = await StartAsync(Catalog()))
        {
            var refused = await none.Desk.ProposalAsync(App, default);
            Assert.Equal("caddy_not_connected", refused.Error!.Code);
            Assert.Equal(ErrorKind.NotFound, (await none.Desk.ProposalAsync("nothing-here", default)).Error!.Kind);
        }
        await using var rig = await StartAsync(Catalog(), caddy: true);
        var choice = await rig.Desk.ProposalAsync(App, default);
        Assert.True(choice.Ok, choice.Error?.Code);
        Assert.Equal(new AddressChoice(App + ".home.example.com", App, "home.example.com", "home", false), choice.Value);
        Assert.Equal("GET /proposal/" + App, rig.Caddy!.Calls.Single());
        rig.Caddy.Status = 500;
        Assert.Equal("caddy_failed", (await rig.Desk.ProposalAsync(App, default)).Error!.Code);
    }

    [Theory]
    [InlineData("https://hub-inner.example.com", true)]
    [InlineData("http://hub:8080", true)]
    [InlineData("http://192.168.1.5:8080", true)]
    [InlineData("http://127.0.0.1:8080", true)]
    [InlineData("http://hub.example.com", false)]            // plain http to a public name
    [InlineData("http://8.8.8.8", false)]
    [InlineData("http://169.254.169.254", false)]
    [InlineData("https://hub.example.com", false)]           // equal to the hub
    [InlineData("https://todo.home.example.com", false)]     // equal to the app's origin
    [InlineData("https://hub-inner.example.com/", false)]
    [InlineData("https://hub-inner.example.com/path", false)]
    [InlineData("https://user@hub-inner.example.com", false)]
    [InlineData("https://Hub-Inner.example.com", false)]
    [InlineData("ftp://hub", false)]
    [InlineData("hub:8080", false)]
    public void The_inner_address_of_the_hub_is_checked_like_the_base_does(string inner, bool ok)
    {
        var problem = InstallRules.LinkProblem(new HubLink("https://hub.example.com", HubCode, inner), "todo.home.example.com");
        Assert.Equal(ok ? null : "hub_inner", problem);
    }

    [Fact]
    public void Install_json_carries_hubInner_only_when_it_was_given()
    {
        Assert.DoesNotContain("hubInner", InstallRules.LinkText(new HubLink("https://hub.example.com", HubCode), "todo.home.example.com"));
        Assert.Equal("{\"hub\":\"https://hub.example.com\",\"origin\":\"https://todo.home.example.com\",\"code\":\"" + HubCode + "\",\"hubInner\":\"http://hub:8080\"}",
            InstallRules.LinkText(new HubLink("https://hub.example.com", HubCode, "http://hub:8080"), "todo.home.example.com"));
    }

    [Fact]
    public async Task The_inner_address_the_store_sends_as_the_contract_writes_it_reaches_the_app()
    {
        await using var rig = await StartAsync(Catalog(compose: Short));
        Runs(rig, App, ImageRef);
        rig.Engine.SetImageConfig(ImageRef, ["PATH=/usr/bin", "BASE_DATA=/data"], "/app");
        var key = Base.Accounts.ConnectRules.NewKey();
        await rig.Db.ExecAsync("insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at) values ($1, 'https://hub.example.com', 'Store', 'https://hub.example.com/back', array['install'], $2, now())", default, Guid.NewGuid(), Base.Accounts.ConnectRules.Hash(key));
        var host = App + ".home.example.com";
        // the literal body of docs/INSTALL-CONTRACT.md
        var body = "{\"app\":\"" + App + "\",\"host\":\"" + host + "\",\"hubLink\":{\"hub\":\"https://hub.example.com\",\"code\":\"" + HubCode + "\",\"hubInner\":\"http://hub:8080\"}}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/install/v1/installs") { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        var response = await rig.Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
        var answer = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " " + answer);
        using var doc = JsonDocument.Parse(answer);
        await rig.DoneAsync(doc.RootElement.GetProperty("id").GetString()!);
        Assert.Contains("\"hubInner\":\"http://hub:8080\"", rig.Engine.Files[App + "_data/install.json"].Text);
    }

    [Fact]
    public async Task The_store_door_promises_that_a_reinstall_keeps_what_is_the_persons_own()
    {
        await using var rig = await StartAsync(Catalog());
        var key = Base.Accounts.ConnectRules.NewKey();
        await rig.Db.ExecAsync("insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at) values ($1, 'https://hub.example.com', 'Store', 'https://hub.example.com/back', array['install'], $2, now())", default, Guid.NewGuid(), Base.Accounts.ConnectRules.Hash(key));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/install/v1/apps");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        var response = await rig.Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(doc.RootElement.GetProperty("renewKeeps").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("apps")[0].TryGetProperty("renewKeeps", out _));      // of the answer, not of an app
    }

    [Fact]
    public async Task A_bad_inner_address_is_invalid_link_and_nothing_is_made()
    {
        await using var rig = await StartAsync(Catalog());
        var host = App + ".home.example.com";
        var (_, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, host, null, null, false, null, new HubLink("https://hub.example.com", HubCode, "https://hub.example.com")), true, default);
        Assert.Equal("invalid_link", error?.Code);
        Assert.Empty(rig.Compose.Commands());
    }

    [Fact]
    public void The_install_text_never_pulls_an_image_that_is_present_and_the_helper_gives_a_new_volume_to_the_app()
    {
        CatalogInstall Entry(string compose) => new("a", "A", "ghcr.io/example/a", compose, "web", 80, false, "home", false, []);
        const string fp = "sha256:0123";
        Assert.Equal("services:\n  web:\n    image: ghcr.io/example/a@sha256:0123\n    pull_policy: missing\n    restart: always\n", InstallRules.Render(Entry("services:\n  web:\n    image: {{image}}\n    restart: always\n"), fp));
        Assert.Equal("services:\n  web:\n    image: \"ghcr.io/example/a@sha256:0123\"\n    pull_policy: missing\n", InstallRules.Render(Entry("services:\n  web:\n    image: \"{{image}}\"\n"), fp));       // quoted
        Assert.Equal("services:\n  web:\n    image: ghcr.io/example/a@sha256:0123\n    pull_policy: always\n", InstallRules.Render(Entry("services:\n  web:\n    image: {{image}}\n    pull_policy: always\n"), fp));   // the entry's own choice stays
        Assert.Contains("pull_policy: missing", InstallRules.Render(Entry("services:\n  web:\n    image: {{image}}"), fp));
        Assert.Contains("chown \"$2\" /vol; chmod 755 /vol", VolumeCopies.PutCommand(true));
        Assert.DoesNotContain(" /vol;", VolumeCopies.PutCommand(false).Replace("\"/vol/$1\"", ""));      // an existing volume keeps its owner
    }

    [Fact]
    public async Task A_link_to_the_hub_is_written_as_install_json_before_the_first_start_and_its_code_is_nowhere_else()
    {
        await using var rig = await StartAsync(Catalog(compose: Short));
        Runs(rig, App, ImageRef);
        rig.Engine.SetImageConfig(ImageRef, ["PATH=/usr/bin", "BASE_DATA=/data"], "/app");                         // finance, todo, calendar, remote: the volume's root
        var host = App + ".home.example.com";
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, host, "home", false, false, null, Link()), true, default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Equal(["catalog", "database", "stack", "check", "link", "start", "address"], view.Steps.Select(s => s.Key));
        Assert.All(view.Steps, s => Assert.Equal(StepState.Done, s.State));
        // exactly what the base reads, in the data volume of the stack, for the user the app runs as
        var (text, owner) = rig.Engine.Files[App + "_data/install.json"];
        Assert.Equal("{\"hub\":\"https://hub.example.com\",\"origin\":\"https://" + host + "\",\"code\":\"" + HubCode + "\"}", text);
        Assert.Equal("10020", owner);
        Assert.Contains(rig.Engine.Made, h => h.Cmd.Length > 2 && h.Cmd[2].Contains("chown \"$2\" /vol;", StringComparison.Ordinal));          // the volume was made here: its root goes to the app too
        Assert.Equal(App, rig.Engine.VolumeLabels(App + "_data")["com.docker.compose.project"]);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(rig.Data, "backups")));                        // the temporary file is gone
        // the code is in no helper's command, no line of history, no audit line, no answer, no compose file or setting
        Assert.DoesNotContain(rig.Engine.Made, h => h.Cmd.Any(a => a.Contains(HubCode)));
        var everything = await rig.ScalarAsync("select coalesce(string_agg(coalesce(target, '') || result || coalesce(action, ''), ' '), '') from history") + string.Join(" ", (await rig.Kit.AuditAsync("")).Select(a => a.Detail)) + JsonSerializer.Serialize(view)
            + (rig.Compose.SeenCompose(1) ?? "") + (rig.Compose.SeenEnv(rig.Compose.Calls().Count) ?? "") + new HubLink("https://hub.example.com", HubCode);
        Assert.DoesNotContain(HubCode, everything);
        Assert.Contains("install.step.link", everything);
    }

    private async Task<(Rig Rig, InstallView View, string Host)> LinkedAsync(string compose, string[]? env, string workingDir = "/app")
    {
        var rig = await StartAsync(Catalog(compose: compose));
        Runs(rig, App, ImageRef);
        if (env is not null) rig.Engine.SetImageConfig(ImageRef, env, workingDir);
        var host = App + ".home.example.com";
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, host, "home", false, false, null, Link()), true, default);
        Assert.Null(error);
        return (rig, await rig.DoneAsync(id!), host);
    }

    [Fact]
    public async Task A_link_for_school_notes_goes_to_base_install_json_in_a_folder_made_for_the_apps_user_and_closed_to_others()
    {
        // BASE_DATA=/data/base in the image, the volume at /data
        var (rig, view, host) = await LinkedAsync(Short, ["BASE_DATA=/data/base"]);
        await using var _ = rig;
        Assert.Equal("ok_no_address", view.Outcome);
        var (text, owner) = rig.Engine.Files[App + "_data/base/install.json"];
        Assert.Contains("\"origin\":\"https://" + host + "\"", text);
        Assert.Equal("10020", owner);
        Assert.Single(rig.Engine.Files);
        var put = rig.Engine.Made.Single(h => h.Cmd.Length > 6 && h.Cmd[2].Contains("cp \"/put/", StringComparison.Ordinal));
        Assert.Equal("base", put.Cmd[6]);                                                              // the folder is an argument, not part of the shell text
        Assert.DoesNotContain("base", put.Cmd[2]);
        Assert.Contains("mkdir \"$d\"; chown \"$2\" \"$d\"; chmod 700 \"$d\"", put.Cmd[2]);
        Assert.Contains("chmod 600 \"$d/$1\"", put.Cmd[2]);
        Assert.DoesNotContain(rig.Engine.Pulled, p => p.StartsWith(ImageName, StringComparison.Ordinal));   // the image was there: nothing was pulled
    }

    [Fact]
    public async Task A_link_for_files_and_pages_goes_to_app_install_json_when_the_volume_is_mounted_by_its_folder_app()
    {
        var (rig, view, _) = await LinkedAsync(Subpath, ["BASE_DATA=/data"]);
        await using var _ = rig;
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Equal("10020", rig.Engine.Files[App + "_data/app/install.json"].Owner);
        Assert.Single(rig.Engine.Files);
    }

    [Fact]
    public async Task A_link_for_finance_todo_calendar_and_remote_still_goes_to_the_root_of_the_volume()
    {
        var (rig, view, _) = await LinkedAsync(Short, ["BASE_DATA=/data"]);
        await using var _ = rig;
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Equal("10020", rig.Engine.Files[App + "_data/install.json"].Owner);
        Assert.Single(rig.Engine.Files);
    }

    [Fact]
    public async Task A_BASE_DATA_in_the_compose_text_is_taken_without_reading_the_image()
    {
        var (rig, view, _) = await LinkedAsync(Short.Replace("      - DB=${DB_CONNECTION}\n", "      - DB=${DB_CONNECTION}\n      - BASE_DATA=/data/own\n"), null);
        await using var _ = rig;
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Contains(App + "_data/own/install.json", rig.Engine.Files.Keys);
        Assert.DoesNotContain(rig.Engine.Pulled, p => p.StartsWith(ImageName, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_image_that_is_not_here_is_pulled_by_its_fingerprint_and_no_BASE_DATA_means_data_under_the_working_folder()
    {
        var (rig, view, _) = await LinkedAsync(Short, null);
        await using var _ = rig;
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Contains(ImageName + "@" + Digest, rig.Engine.Pulled);
        Assert.Contains(App + "_data/install.json", rig.Engine.Files.Keys);
    }

    [Fact]
    public async Task A_relative_BASE_DATA_starts_at_the_working_folder()
    {
        var (rig, view, _) = await LinkedAsync(Short, ["BASE_DATA=base"], "/data");
        await using var _ = rig;
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Contains(App + "_data/base/install.json", rig.Engine.Files.Keys);
    }

    [Theory]
    [InlineData("none", "BASE_DATA=/data", "/app")]                // no mount of the data volume
    [InlineData("short", "BASE_DATA=/other", "/app")]              // outside the mount
    [InlineData("short", "BASE_DATA=../x", "/data")]               // relative, and it leaves the folder
    [InlineData("subpath", "BASE_DATA=/data/../etc", "/app")]
    public async Task A_link_with_no_mount_of_the_data_volume_or_a_BASE_DATA_outside_it_stops_the_install_before_anything_is_written(string shape, string env, string workingDir)
    {
        var (rig, view, _) = await LinkedAsync(shape == "none" ? NoMount : shape == "short" ? Short : Subpath, [env], workingDir);
        await using var _ = rig;
        Assert.Equal("link_no_place", view.Outcome);
        Assert.DoesNotContain("up", rig.Compose.Commands());
        Assert.Empty(rig.Engine.Files);
        Assert.Empty(rig.Engine.Made);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.DoesNotContain(HubCode, JsonSerializer.Serialize(view));
    }

    [Fact]
    public async Task A_link_whose_image_cannot_be_read_nor_pulled_stops_the_install_as_link_failed()
    {
        await using var rig = await StartAsync(Catalog(compose: Short));
        Runs(rig, App, ImageRef);
        rig.Engine.PullFails = true;
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, App + ".home.example.com", "home", false, false, null, Link()), true, default);
        Assert.Equal("link_failed", (await rig.DoneAsync(id!)).Outcome);
        Assert.Empty(rig.Engine.Files);
    }

    [Fact]
    public async Task A_link_that_is_not_what_the_base_reads_is_refused_before_anything_is_made()
    {
        await using var rig = await StartAsync(Catalog());
        var host = App + ".home.example.com";
        (string? Host, HubLink Link)[] bad =
        [
            (host, Link("http://hub.example.com")), (host, Link("https://hub.example.com/path")), (host, Link("https://user@hub.example.com")), (host, Link("https://Hub.example.com")), (host, Link("https://hub.example.com/")),
            (host, Link("hub.example.com")), (host, Link("https://" + host)), (host, Link(code: "jos_inst_short")), (host, Link(code: "other_" + new string('a', 40))), (host, Link(code: "jos_inst_" + new string('a', 30) + " x")),
            (null, Link()),
        ];
        foreach (var (h, link) in bad)
            Assert.Equal("invalid_link", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, h, null, null, false, null, link), true, default)).Error?.Code ?? "none");
        Assert.Empty(rig.Compose.Commands());
        Assert.Empty(rig.Engine.Files);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        // no link goes with a foreign program or a reinstall
        Assert.Equal("invalid_link", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, host, null, null, false, null, Link(), Replace: true), true, default)).Error!.Code);
    }

    [Fact]
    public async Task A_link_that_cannot_be_handed_over_stops_the_install_and_one_that_was_handed_over_is_taken_out_again_when_the_start_fails()
    {
        await using var rig = await StartAsync(Catalog(compose: Short));
        rig.Engine.SetImageConfig(ImageRef, ["BASE_DATA=/data"], "/app");
        var host = App + ".home.example.com";
        rig.Engine.HelperFails = true;
        rig.Compose.Config(Rendered(App, ImageRef), App);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, host, null, null, false, null, Link()), true, default);
        var failed = await rig.DoneAsync(id!);
        Assert.Equal("link_failed", failed.Outcome);
        Assert.DoesNotContain("up", rig.Compose.Commands());
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Empty(rig.Engine.Files);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(rig.Data, "backups")));
        // handed over, but the app never runs: the file with the code is taken out of the volume
        rig.Engine.HelperFails = false;
        var (second, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, host, null, null, false, null, Link()), true, default);
        var view = await rig.DoneAsync(second!);
        Assert.True(view.Outcome == "not_running", "outcome " + view.Outcome + ", the job: " + JsonSerializer.Serialize(view));      // the whole job when it ends otherwise (its code is checked to be gone below)
        Assert.Empty(rig.Engine.Files);
        Assert.True(view.Kept.Count == 0, "kept " + string.Join(",", view.Kept) + ", the job: " + JsonSerializer.Serialize(view));
        Assert.DoesNotContain(HubCode, JsonSerializer.Serialize(view));
    }

    [Fact]
    public async Task The_open_question_and_the_exceptions_it_waits_for_are_in_the_job_with_the_link_to_the_page_where_a_person_answers()
    {
        const string extra = ",\"exceptions\":[{\"kind\":\"port\",\"value\":\"8080\"}]";
        await using var rig = await StartAsync(Catalog(extra));
        Runs(rig, App, ImageRef);
        var (id, _) = await rig.Desk.StartAsync(new Actor("person", "julos-store", null), null, new InstallRequest(App, null, null, null, false), false, default);
        var asked = await rig.QuestionAsync(id!);
        Assert.Equal("/installs/" + id + "/answer", asked.AnswerHref);
        Assert.Equal("exceptions", asked.Question!.Key);
        Assert.Equal("port 8080", asked.Question.Exceptions.Single().Short);
        // only a person's answer in the browser goes on
        Assert.Equal("person_only", (await rig.CallAsync<AnswerInstallByPerson, InstallAnswer, None>(new(id!, null, null, null, true), Via.Token)).Error!.Code);
        Assert.Null(rig.Desk.Answer(id!, new InstallAnswer(id!, null, null, null, true)));
        var done = await rig.DoneAsync(id!);
        Assert.Null(done.AnswerHref);
    }

    [Fact]
    public async Task A_reinstall_keeps_the_database_and_the_volumes_adds_a_version_from_the_current_entry_and_needs_a_stack_that_exists()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        Assert.Equal("not_installed", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default)).Error!.Code);
        Assert.Empty(rig.Compose.Commands());
        var (first, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(first!)).Outcome);
        Assert.Equal("exists", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default)).Error!.Code);
        // the app has made data: a table in its database and a volume
        await server.SuperInAsync(DockerApp.Databases.DbNames.Database(App), "create table made_by_the_app (id int)");
        rig.Engine.AddVolume(App + "_data");
        var env1 = rig.Compose.SeenEnv(rig.Compose.Calls().Count);
        var calls = rig.Compose.Calls().Count;
        // the catalog's entry has changed since (a new line in its file)
        File.WriteAllText(Path.Combine(rig.Data, "catalog.json"), Catalog().Replace("DB=${DB_CONNECTION}", "DB=${DB_CONNECTION}\\n      - NEW=1"));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Equal(["catalog", "stack", "start", "address"], view.Steps.Select(s => s.Key));
        Assert.All(view.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Equal("2", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
        Assert.Equal("2", await rig.ScalarAsync($"select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'"));
        Assert.Contains("NEW=1", await rig.ScalarAsync($"select compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}' and v.version = 2"));
        Assert.DoesNotContain("NEW=1", await rig.ScalarAsync($"select compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}' and v.version = 1"));
        // the database (with its table) and the volume are untouched, the settings of the new version are the old ones
        Assert.Equal("1", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
        Assert.Equal("1", (await server.SuperScalarAsync<long>(DockerApp.Databases.DbNames.Database(App), "select count(*) from pg_class where relname = 'made_by_the_app'")).ToString());
        Assert.True(rig.Engine.HasVolume(App + "_data"));
        Assert.Equal(env1, rig.Compose.SeenEnv(rig.Compose.Calls().Count));
        Assert.DoesNotContain("down", rig.Compose.Commands().Skip(calls));
        Assert.Equal("0", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}_2'")).ToString());
        Assert.Contains("app.install", (await rig.ScalarAsync("select string_agg(action, ',') from history")).Split(','));
    }

    [Fact]
    public async Task An_install_tells_the_app_how_many_connections_each_pool_may_hold()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id!)).Outcome);
        var env = rig.Compose.SeenEnv(rig.Compose.Calls().Count) ?? "";
        Assert.Contains(";Maximum Pool Size=2\n", env);
        Assert.Contains("DB_CONNECTION=Host=", env);
    }

    /// <summary>Installs the app, then saves a version 2 whose settings are <paramref name="envOf"/> of the first ones; returns the settings the reinstall's roll-out ran with.</summary>
    private async Task<(string Before, string After)> ReinstallWithEnvAsync(Func<string, string> envOf)
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        var (first, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(first!)).Outcome);
        var deploy = rig.Kit.App.Services.GetRequiredService<DeployDesk>();
        var saved = await deploy.SaveAsync(rig.Person, null, App, rig.Compose.SeenCompose(1)!, envOf(rig.Compose.SeenEnv(rig.Compose.Calls().Count)!), "older settings", 1, true, "app.edit", default);
        Assert.True(saved.Ok, saved.Error?.Code);
        for (var i = 0; i < 400 && deploy.Status(null) is { Ok: true, Value.State: "running" }; i++) await Task.Delay(25, TestContext.Current.CancellationToken);     // the save's roll-out is a job (decision 159)
        var before = rig.Compose.SeenEnv(rig.Compose.Calls().Count)!;
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default);
        Assert.Null(error);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id!)).Outcome);
        return (before, rig.Compose.SeenEnv(rig.Compose.Calls().Count)!);
    }

    [Fact]
    public async Task A_reinstall_adds_the_pool_size_to_settings_that_lack_it_and_changes_nothing_else()
    {
        var (before, after) = await ReinstallWithEnvAsync(e => e.Replace(";Maximum Pool Size=2", "", StringComparison.Ordinal));
        Assert.DoesNotContain("Pool Size", before);
        Assert.Equal(DockerApp.Install.InstallRules.WithPoolSize(before, 2), after);
        Assert.Contains(";Maximum Pool Size=2\n", after);
    }

    [Fact]
    public async Task A_reinstall_keeps_settings_that_have_a_pool_size_as_they_were()
    {
        var (before, after) = await ReinstallWithEnvAsync(e => e.Replace("Maximum Pool Size=2", "MaxPoolSize=7", StringComparison.Ordinal));
        Assert.Contains("MaxPoolSize=7", before);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task A_person_changes_the_limit_of_an_installed_app_and_its_pool_size_follows_in_a_new_version_with_a_history_line()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        var (first, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(first!)).Outcome);
        Assert.Contains(";Maximum Pool Size=2\n", rig.Compose.SeenEnv(rig.Compose.Calls().Count));
        var versions = await rig.ScalarAsync($"select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'");

        var set = await rig.CallAsync<SetDatabaseLimit, SetLimitInput, LimitSet>(new(App, 12));
        Assert.True(set.Ok, set.Error?.Code);
        Assert.Equal(("restarting", 6, 12), (set.Value.Follow, set.Value.Old, set.Value.New));
        var deploys = rig.Kit.App.Services.GetRequiredService<DockerApp.Deploy.DeployDesk>();                 // the roll-out is a job that answers at once (decision 159): wait for it
        for (var i = 0; i < 400 && deploys.Status(null) is { Ok: true, Value.State: "running" }; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.Equal(12, await DatabaseAdmin.ConnectionLimitAsync(server.InstallerSource, App, default));
        Assert.Equal((int.Parse(versions) + 1).ToString(), await rig.ScalarAsync($"select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'"));
        var env = rig.Compose.SeenEnv(rig.Compose.Calls().Count)!;               // the roll-out ran with the new pool size
        Assert.Contains(";Maximum Pool Size=5\n", env);
        Assert.DoesNotContain("Pool Size=2", env);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from account_audit where event = 'docker.db.limit' and detail = '" + App + " 6 -> 12'"));
        var view = await rig.CallAsync<ReadDatabaseLimit, ReadLimitInput, LimitView>(new(App));
        Assert.True(view.Ok, view.Error?.Code);
        Assert.True(view.Value.Restarts);

        // the same limit again: the pool size is right already, so nothing is saved or restarted
        var calls = rig.Compose.Calls().Count;
        var again = await rig.CallAsync<SetDatabaseLimit, SetLimitInput, LimitSet>(new(App, 12));
        Assert.Equal("unchanged", again.Value.Follow);
        Assert.Equal(calls, rig.Compose.Calls().Count);
    }

    [Fact]
    public async Task A_limit_out_of_range_is_refused_and_changes_nothing_and_a_tool_may_set_a_valid_one()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        var (first, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(first!)).Outcome);
        var calls = rig.Compose.Calls().Count;

        foreach (var bad in new[] { 1, 101 })
            Assert.False((await rig.CallAsync<SetDatabaseLimit, SetLimitInput, LimitSet>(new(App, bad), Via.Token)).Ok);
        Assert.Equal(6, await DatabaseAdmin.ConnectionLimitAsync(server.InstallerSource, App, default));
        Assert.Equal(calls, rig.Compose.Calls().Count);
        var set = await rig.CallAsync<SetDatabaseLimit, SetLimitInput, LimitSet>(new(App, 12), Via.Token);                      // decision 167: a tool sets it too
        Assert.True(set.Ok, set.Error?.Code);
        Assert.Equal((6, 12), (set.Value!.Old, set.Value.New));
        Assert.Equal(12, await DatabaseAdmin.ConnectionLimitAsync(server.InstallerSource, App, default));
    }

    [Fact]
    public async Task A_role_without_a_stack_only_changes_its_limit_and_a_missing_role_is_not_found()
    {
        await using var rig = await StartAsync(Catalog());
        var other = "t" + _n + server.Suffix[..4] + "z";
        Assert.True((await DatabaseAdmin.MakeAsync(server.InstallerSource, other, DbLimits.Default, DatabaseAdmin.NewPassword(), default)).Ok);
        var set = await rig.CallAsync<SetDatabaseLimit, SetLimitInput, LimitSet>(new(other, 20));
        Assert.True(set.Ok, set.Error?.Code);
        Assert.Equal("none", set.Value.Follow);
        Assert.Equal(20, await DatabaseAdmin.ConnectionLimitAsync(server.InstallerSource, other, default));
        Assert.Equal("db_missing", (await rig.CallAsync<SetDatabaseLimit, SetLimitInput, LimitSet>(new("t" + _n + server.Suffix[..4] + "y", 20))).Error!.Code);
    }

    /// <summary>An installed app whose first install got no address (the person said no), then a reinstall with Caddy connected; returns the reinstall's id.</summary>
    private async Task<string> ReinstallWithoutAddressAsync(Rig rig, bool proposalFails = false)
    {
        Runs(rig, App, ImageRef);
        var (first, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        await rig.QuestionAsync(first!);
        Assert.Null(rig.Desk.Answer(first!, new InstallAnswer(first!, null, "none", null, false)));
        Assert.Equal("ok_no_address", (await rig.DoneAsync(first!)).Outcome);
        Assert.Equal("", await rig.ScalarAsync($"select coalesce(address, '') from stacks where name = '{App}'"));
        if (proposalFails) rig.Caddy!.Status = 500;
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default);
        Assert.Null(error);
        return id!;
    }

    [Fact]
    public async Task A_reinstall_of_an_app_without_an_address_asks_for_one_and_a_persons_yes_puts_the_route()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        var id = await ReinstallWithoutAddressAsync(rig);
        var asked = await rig.QuestionAsync(id);
        Assert.Equal("address", asked.Question!.Key);
        Assert.Equal(App + ".home.example.com", asked.Question.Host);
        Assert.Equal("person_only", (await rig.CallAsync<AnswerInstallByPerson, InstallAnswer, None>(new(id, null, "home", false, false), Via.Token)).Error!.Code);
        Assert.Null(rig.Desk.Answer(id, new InstallAnswer(id, null, "home", false, false)));
        var view = await rig.DoneAsync(id);
        Assert.Equal("ok", view.Outcome);
        Assert.Contains("PUT /routes/" + App + ".home.example.com", rig.Caddy!.Calls);
        Assert.Equal(App + ".home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task A_reinstall_of_an_app_without_an_address_keeps_it_without_one_when_the_person_says_no()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        var id = await ReinstallWithoutAddressAsync(rig);
        await rig.QuestionAsync(id);
        Assert.Null(rig.Desk.Answer(id, new InstallAnswer(id, null, "none", null, false)));
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id)).Outcome);
        Assert.DoesNotContain(rig.Caddy!.Calls, c => c.StartsWith("PUT "));
        Assert.Equal("", await rig.ScalarAsync($"select coalesce(address, '') from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task A_reinstall_whose_proposal_fails_warns_and_ends_without_an_address_never_caddy_unreachable()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        var id = await ReinstallWithoutAddressAsync(rig, proposalFails: true);
        var view = await rig.DoneAsync(id);
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.NotEmpty(view.Warnings);
        Assert.DoesNotContain(rig.Caddy!.Calls, c => c.StartsWith("PUT "));
    }

    [Fact]
    public async Task A_reinstall_of_an_app_with_an_address_keeps_it_without_asking()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        Runs(rig, App, ImageRef);
        var (first, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        await rig.QuestionAsync(first!);
        Assert.Null(rig.Desk.Answer(first!, new InstallAnswer(first!, null, "home", false, false)));
        Assert.Equal("ok", (await rig.DoneAsync(first!)).Outcome);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.Null(view.Question);
        Assert.Equal(App + ".home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task A_project_of_the_apps_name_that_runs_here_but_is_not_kept_is_never_installed_over_and_the_list_shows_it_as_installed()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        rig.Engine.AddProject(App, "db", "running");                                                         // installed by hand, not in the app's stacks
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        var refused = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Equal("exists", refused.Error!.Code);
        Assert.Empty(rig.Compose.Commands());                                                                // Compose was never asked: its "up" would have taken the containers over
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        // the person's list and the store's door list (the same List call) say installed, with the reason that blocks it
        foreach (var list in new[] { (await rig.CallAsync<ReadCatalogApps, None, CatalogList>(new None())).Value!, rig.Desk.List(new HashSet<string>(), false) })
        {
            var app = list.Apps.Single(a => a.Id == App);
            Assert.True(app.Installed);
            Assert.Equal("installed", app.Blocked);
        }
        // a reinstall asks for a kept stack, not for the machine: it still says so (the reinstall of a kept app runs in the reinstall test)
        Assert.Equal("not_installed", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default)).Error!.Code);
    }

    [Fact]
    public async Task An_app_that_is_not_installed_and_has_no_project_here_is_listed_as_free()
    {
        await using var rig = await StartAsync(Catalog());
        var list = (await rig.CallAsync<ReadCatalogApps, None, CatalogList>(new None())).Value!;
        Assert.False(list.Apps.Single(a => a.Id == App).Installed);
        Assert.Null(list.Apps.Single(a => a.Id == App).Blocked);
    }

    [Fact]
    public void The_catalog_reader_takes_a_summary_and_a_symbol_of_the_store_tile_each_alone_or_not_at_all_and_refuses_a_bad_one()
    {
        CatalogData Read(string extra) => CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes(Catalog(extra)));
        Assert.Null(Read("").InstallOf(App)!.Summary);
        Assert.Null(Read("").InstallOf(App)!.Symbol);
        var both = Read(",\"summary\":{\"de\":\"Ein Satz\",\"en\":\"One sentence\"},\"symbol\":\"bookmark\"").InstallOf(App)!;
        Assert.Equal("Ein Satz", both.Summary!["de"]); Assert.Equal("One sentence", both.Summary["en"]); Assert.Equal("bookmark", both.Symbol);
        Assert.Equal("Only", Read(",\"summary\":{\"en\":\"Only\"}").InstallOf(App)!.Summary!["en"]);
        Assert.Equal("grid", Read(",\"symbol\":\"grid\"").InstallOf(App)!.Symbol);
        Assert.Equal(CatalogState.Ok, Read(",\"summary\":{\"de\":\"" + new string('x', 120) + "\"},\"symbol\":\"a" + new string('b', 31) + "\"").State);
        foreach (var bad in new[]
        {
            ",\"summary\":{\"en\":\"x\",\"fr\":\"y\"}", ",\"summary\":{\"fr\":\"y\"}", ",\"summary\":{}", ",\"summary\":{\"en\":\"\"}", ",\"summary\":{\"en\":\"" + new string('x', 121) + "\"}",
            ",\"summary\":{\"en\":\" x\"}", ",\"summary\":{\"en\":\"a\\nb\"}", ",\"summary\":\"text\"", ",\"summary\":[\"x\"]", ",\"summary\":{\"en\":5}",
            ",\"symbol\":\"Grid\"", ",\"symbol\":\"1x\"", ",\"symbol\":\"a" + new string('b', 32) + "\"", ",\"symbol\":\"\"", ",\"symbol\":5", ",\"symbol\":\"a_b\"", ",\"symbol\":\"grid\\n\"",
        })
            Assert.Equal(CatalogState.Refused, Read(bad).State);
    }

    [Fact]
    public async Task The_store_door_says_dockerAccess_for_a_catalog_app_with_a_socket_exception_and_leaves_it_out_otherwise()
    {
        await using var rig = await StartAsync(Catalog(",\"exceptions\":[{\"kind\":\"socket\",\"value\":\"/var/run/docker.sock\"}]"));
        var app = (await rig.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);
        Assert.True(app.DockerAccess);
        var json = System.Text.Json.JsonSerializer.Serialize(app, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        Assert.Contains("\"dockerAccess\":true", json);
        await using var plain = await StartAsync(Catalog());
        Assert.Null((await plain.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App).DockerAccess);
    }

    [Fact]
    public async Task The_store_door_carries_the_summary_and_the_symbol_of_an_app_and_leaves_them_out_when_it_has_none()
    {
        await using var rig = await StartAsync(Catalog(",\"summary\":{\"de\":\"Ein Satz\",\"en\":\"One sentence\"},\"symbol\":\"bookmark\""));
        var app = (await rig.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);
        Assert.Equal("One sentence", app.Summary!["en"]); Assert.Equal("Ein Satz", app.Summary["de"]); Assert.Equal("bookmark", app.Symbol);
        var json = System.Text.Json.JsonSerializer.Serialize(app, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        Assert.Contains("\"summary\":{\"de\":\"Ein Satz\",\"en\":\"One sentence\"}", json); Assert.Contains("\"symbol\":\"bookmark\"", json);
        await using var plain = await StartAsync(Catalog());
        var none = (await plain.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);
        Assert.Null(none.Summary); Assert.Null(none.Symbol);
    }

    [Fact]
    public void The_catalog_reader_takes_hub_scopes_as_a_list_of_words_and_counts_an_empty_one_as_absent_and_refuses_a_bad_one()
    {
        CatalogData Read(string extra) => CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes(Catalog(extra)));
        Assert.Null(Read("").InstallOf(App)!.HubScopes);
        Assert.Null(Read(",\"hub_scopes\":[]").InstallOf(App)!.HubScopes);
        Assert.Equal(["agent", "ai"], Read(",\"hub_scopes\":[\"agent\",\"ai\"]").InstallOf(App)!.HubScopes!);
        Assert.Equal(CatalogState.Ok, Read(",\"hub_scopes\":[\"ab\",\"cd\",\"ef\",\"gh\",\"ij\",\"kl\",\"mn\",\"" + new string('o', 20) + "\"]").State);
        foreach (var bad in new[]
        {
            ",\"hub_scopes\":[\"Agent\"]", ",\"hub_scopes\":[\"a\"]", ",\"hub_scopes\":[\"" + new string('a', 21) + "\"]", ",\"hub_scopes\":[\"ai\",\"ai\"]",
            ",\"hub_scopes\":[\"ab\",\"cd\",\"ef\",\"gh\",\"ij\",\"kl\",\"mn\",\"op\",\"qr\"]", ",\"hub_scopes\":[5]", ",\"hub_scopes\":[null]", ",\"hub_scopes\":\"ai\"", ",\"hub_scopes\":{\"ai\":1}", ",\"hub_scopes\":[\"ai\\n\"]",
        })
            Assert.Equal(CatalogState.Refused, Read(bad).State);
    }

    [Fact]
    public async Task The_store_door_carries_the_hub_scopes_of_an_app_as_hubScopes_and_leaves_them_out_when_it_has_none()
    {
        await using var rig = await StartAsync(Catalog(",\"hub_scopes\":[\"agent\",\"ai\"]"));
        var app = (await rig.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);
        Assert.Equal(["agent", "ai"], app.HubScopes!);
        var opts = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
        Assert.Contains("\"hubScopes\":[\"agent\",\"ai\"]", System.Text.Json.JsonSerializer.Serialize(app, opts));
        await using var plain = await StartAsync(Catalog(",\"hub_scopes\":[]"));
        var none = (await plain.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);
        Assert.Null(none.HubScopes);
        Assert.DoesNotContain("hubScopes", System.Text.Json.JsonSerializer.Serialize(none, opts));
    }

    private string SystemCatalog() => Catalog().Replace("\"versions\"", "\"system\":true,\"versions\"");

    [Fact]
    public void The_catalog_reader_takes_the_system_mark_of_an_entry_with_or_without_an_install_block_and_nothing_but_true_or_false()
    {
        CatalogData Read(string entry) => CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes("{\"apps\":[{\"id\":\"julos\",\"versions\":[]" + entry + "}]}"));
        const string block = ",\"install\":{\"image\":\"a/b\",\"compose\":\"services:\\n  w:\\n    image: {{image}}\\n\",\"service\":\"w\",\"port\":80}";
        Assert.True(Read(",\"system\":true").IsSystem("julos"));                                                // no install block: a system app all the same
        Assert.True(Read(",\"system\":true" + block).IsSystem("julos"));
        Assert.Equal(CatalogState.Ok, Read(",\"system\":false").State);
        Assert.False(Read(",\"system\":false").IsMarked("julos"));
        Assert.False(Read("").IsMarked("julos"));                                                                // absent means false
        Assert.True(Read("").IsSystem("julos"));                                                                 // ... but the fixed names are system apps for the refusals all the same
        Assert.False(Read("").IsSystem("todo"));
        Assert.Single(Read(",\"system\":true" + block).Installs);
        foreach (var bad in new[] { ",\"system\":\"yes\"", ",\"system\":1", ",\"system\":null", ",\"system\":true,\"system\":true" })
            Assert.Equal(CatalogState.Refused, Read(bad).State);
        Assert.Equal(CatalogState.Refused, Read(block.Replace("\"port\":80", "\"port\":80,\"typo\":1")).State);     // an unknown key of the install block still refuses the catalog
        Assert.Equal(CatalogState.Refused, Read(",\"system\":true" + block.Replace("\"port\":80", "\"port\":80,\"system\":true")).State);   // the mark is not part of the install block
    }

    [Fact]
    public async Task A_catalog_that_cannot_be_read_does_not_open_the_way_to_remove_a_system_app()
    {
        await using var rig = await StartAsync("this is not json");
        Assert.Equal(CatalogState.Refused, rig.Kit.App.Services.GetRequiredService<CatalogFile>().Read().State);
        Assert.Equal("system_app", (await rig.Desk.UninstallAsync(rig.Person, null, "ai", default)).Error!.Code);        // not "caddy" or "docker-app": the rig protects them (DOCKER_PROTECTED, the app itself), which answers first with "protected"
        Assert.Equal("system_app", (await rig.DoorAsync<DoorUninstall, DoorUninstallInput, InstallStarted>(new DoorUninstallInput("ai"))).Error!.Code);
        Assert.Equal("system_app", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest("ai", null, null, null, false, null, null, true), true, default)).Error!.Code);
        Assert.Empty(rig.Compose.Commands());
        Assert.Null(rig.Desk.Running);
    }

    [Fact]
    public async Task The_list_and_the_door_list_carry_the_system_mark()
    {
        await using var rig = await StartAsync(SystemCatalog());
        Assert.True((await rig.CallAsync<ReadCatalogApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App).System);
        Assert.True((await rig.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App).System);
        await using var plain = await StartAsync(Catalog());
        Assert.False((await plain.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App).System);
    }

    [Fact]
    public async Task A_system_app_installs_as_any_app_but_is_never_removed_or_reinstalled_and_nothing_starts()
    {
        await using var rig = await StartAsync(SystemCatalog());
        Runs(rig, App, ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);        // not installed yet: a normal install
        Assert.Null(error);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id!)).Outcome);
        var calls = rig.Compose.Calls().Count;
        var audits = await rig.ScalarAsync("select count(*) from history");
        Assert.Equal("system_app", (await rig.CallAsync<UninstallAppByPerson, AppName, InstallStarted>(new AppName(App))).Error!.Code);
        Assert.Equal("system_app", (await rig.DoorAsync<DoorUninstall, DoorUninstallInput, InstallStarted>(new DoorUninstallInput(App))).Error!.Code);
        Assert.Equal("system_app", (await rig.Desk.UninstallAsync(rig.Person, null, App, default)).Error!.Code);
        Assert.Equal("system_app", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default)).Error!.Code);
        Assert.Equal("system_app", (await rig.DoorAsync<DoorStartInstall, DoorStartInput, InstallStarted>(new DoorStartInput(App, null, null, null, null, true))).Error!.Code);
        Assert.Equal(calls, rig.Compose.Calls().Count);                                                                                         // no compose command
        Assert.Null(rig.Desk.Running);                                                                                                          // and no job
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Equal(audits, await rig.ScalarAsync("select count(*) from history"));
        Assert.Equal("system_app", InstallRules.KnownCodes.Single(c => c == "system_app"));
    }

    [Fact]
    public void The_catalog_install_block_is_read_strictly_and_a_foreign_file_is_shown_to_an_ai_without_its_values()
    {
        string Json(string block) => "{\"apps\":[{\"id\":\"todo\",\"versions\":[],\"install\":" + block + "}]}";
        const string good = "{\"image\":\"a/b\",\"compose\":\"services:\\n  w:\\n    image: {{image}}\\n\",\"service\":\"w\",\"port\":80}";
        Assert.Equal(CatalogState.Ok, CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes(Json(good))).State);
        foreach (var bad in new[] { good.Replace("\"port\":80", "\"port\":80,\"typo\":1"), good.Replace("{{image}}", "a/b:1"), good.Replace("a/b\"", "a/b@sha256:1\""), good.Replace("\"port\":80", "\"port\":80,\"protected\":true"), good.Replace("\"port\":80", "\"port\":0"), good.Replace("\"port\":80", "\"port\":80,\"data_user\":0"), good.Replace("\"port\":80", "\"port\":80,\"data_volume\":\"A b\"") })
            Assert.Equal(CatalogState.Refused, CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes(Json(bad))).State);
        Assert.Equal(CatalogState.Ok, CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes(Json(good.Replace("\"port\":80", "\"port\":80,\"data_volume\":\"state\",\"data_user\":1000")))).State);
        Assert.Equal(CatalogState.Refused, CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes(Json(good.Replace("a/b\"", "a/b\\n\"")))).State);        // a trailing newline is not part of an image name ($ would take it, \z does not)
        Assert.Equal(CatalogState.Refused, CatalogFile.Parse(System.Text.Encoding.UTF8.GetBytes(Json(good.Replace("\"service\":\"w\"", "\"service\":\"w\\n\"")))).State);
        var stripped = ForeignRules.StripValues("services:\n  web:\n    image: x:1\n    environment:\n      - TOKEN=abc123\n      PASS: hunter2\n    ports:\n      - 80:80\n");
        Assert.DoesNotContain("abc123", stripped);
        Assert.DoesNotContain("hunter2", stripped);
        Assert.Contains("TOKEN=" + ForeignRules.Hidden, stripped);
        Assert.Contains("80:80", stripped);
    }

    // ---- a leftover: a kept row without any container (decision 162)

    private async Task KeepAsync(Rig rig, string name, string kind = "foreign")
    {
        var stacks = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        var id = await stacks.CreateAsync(tx, new NewStack(name, kind, null, null), default);
        await stacks.AddVersionAsync(tx, id, new NewVersion("services:\n  web:\n    image: x\n", "", "adopted", "person", "x"), default);
        await tx.CommitAsync(default);
    }

    private static async Task ExecAsync(Rig rig, string sql, params object?[] args)
    {
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        await tx.ExecAsync(sql, default, args);
        await tx.CommitAsync(default);
    }

    private async Task SetComposeAsync(Rig rig, string compose)
    {
        await ExecAsync(rig, "update stack_versions set compose = $2 where stack_id = (select id from stacks where name = $1)", App, compose);
        await ExecAsync(rig, "update stacks set current_version = (select max(version) from stack_versions v where v.stack_id = stacks.id) where name = $1", App);
    }

    [Fact]
    public async Task The_list_says_which_version_runs_from_the_container_and_offers_none_that_is_older()
    {
        await using var rig = await StartAsync(Catalog());
        await KeepAsync(rig, App, "family");
        var box = rig.Engine.AddProject(App, "web", "running", image: ImageName + ":1.0.1");
        // the stored file is older than what runs
        await SetComposeAsync(rig, "services:\n  web:\n    image: " + ImageRef + "\n");
        async Task<(string? Running, string? Offered)> ListedAsync()
        {
            await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
            var app = (await rig.CallAsync<ReadCatalogApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);
            return (app.RunningVersion, app.Version);
        }
        Assert.Equal(("1.0.1", null), await ListedAsync());                       // newer than the catalog: nothing is offered
        var html = await PageAsync(rig, "/install");
        Assert.Contains("1.0.1", html);
        Assert.DoesNotContain("Store: ", html);
        rig.Engine.SetImage(box, ImageRef);                                       // pinned by its fingerprint: the catalog's version of it, offered again as the repair
        Assert.Equal(("1.0.0", "1.0.0"), await ListedAsync());
        rig.Engine.SetImage(box, ImageName + ":0.9.0");
        Assert.Equal(("0.9.0", "1.0.0"), await ListedAsync());
        Assert.Contains("Store: 1.0.0", await PageAsync(rig, "/install"));
        rig.Engine.SetImage(box, ImageName + ":latest");                          // neither a known fingerprint nor a version: nothing is guessed, no step is offered
        Assert.Equal((null, null), await ListedAsync());
        rig.Engine.SetState(box, "exited");                                       // nothing runs: the stored file
        Assert.Equal(("1.0.0", "1.0.0"), await ListedAsync());
        await ExecAsync(rig, "delete from stacks where name = $1", App);
        Assert.Null((await ListedAsync()).Running);
    }

    [Fact]
    public async Task A_reinstall_repairs_the_same_version_and_never_takes_an_older_one_than_runs()
    {
        await using var rig = await StartAsync(Catalog(compose: Short));
        Runs(rig, App, ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(error);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(id!)).Outcome);
        var request = new InstallRequest(App, null, null, null, false, null, null, true);
        var (same, none) = await rig.Desk.StartAsync(rig.Person, null, request, true, default);
        Assert.Null(none);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(same!)).Outcome);
        rig.Engine.SetImage(App + "-web-1", ImageName + ":1.0.2");                // brought up beside the app
        var versions = await rig.ScalarAsync("select count(*)::text from stack_versions");
        var (older, refused) = await rig.Desk.StartAsync(rig.Person, null, request, true, default);
        Assert.Null(refused);
        Assert.Equal("not_newer", (await rig.DoneAsync(older!)).Outcome);
        Assert.Equal(versions, await rig.ScalarAsync("select count(*)::text from stack_versions"));
    }

    [Fact]
    public async Task The_store_door_carries_the_route_of_an_installed_stack_as_an_https_origin_and_leaves_it_out_otherwise()
    {
        await using var rig = await StartAsync(Catalog());
        await KeepAsync(rig, App);
        var machine = rig.Kit.App.Services.GetRequiredService<MachineSnapshot>();
        var stacks = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default))
        {
            await stacks.SetAddressAsync(tx, (await stacks.FindAsync(tx, App, default))!.Id, "app.example.com", default);
            await tx.CommitAsync(default);
        }
        await machine.RefreshAsync(default);
        Assert.Null((await DoorAppAsync(rig)).Address);                                  // a leftover is not installed, so it has no address to bind a code to
        rig.Engine.AddProject(App, "web", "running");
        await machine.RefreshAsync(default);
        var app = await DoorAppAsync(rig);
        Assert.Equal("https://app.example.com", app.Address);
        Assert.Contains("\"address\":\"https://app.example.com\"", System.Text.Json.JsonSerializer.Serialize(app, Omit));
        Assert.DoesNotContain("\"address\"", System.Text.Json.JsonSerializer.Serialize(app with { Address = null }, Omit));
    }

    // ---- the page of a stack has every act (decision 175)

    private async Task<string> PageAsync(Rig rig, string url)
    {
        var response = await rig.Kit.Client.SendAsync(rig.Kit.Get(url, rig.Owner), TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private async Task SetAddressRowAsync(Rig rig, string host)
    {
        var stacks = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        await stacks.SetAddressAsync(tx, (await stacks.FindAsync(tx, App, default))!.Id, host, default);
        await tx.CommitAsync(default);
    }

    [Fact]
    public async Task A_kept_foreign_stack_that_runs_the_catalog_image_shows_as_from_the_store_with_its_address_as_a_link_and_no_take_in()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        await KeepAsync(rig, App);                                                           // the stored kind stays foreign
        await SetAddressRowAsync(rig, "ai.home.example.com");
        rig.Engine.AddProject(App, "web", "running", image: ImageName + ":2.5");             // the catalog's repository, another tag
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        var html = await PageAsync(rig, "/stacks/" + App);
        Assert.Contains("href=\"https://ai.home.example.com\"", html);
        Assert.DoesNotContain("/take-over", html);
        Assert.DoesNotContain(">Fremd<", html);
        Assert.Contains(">App<", html);
        Assert.Contains("/uninstall", html);                                                 // Uninstall (keeps the data) is a button for a store stack
        Assert.Contains("Adresse verschieben", html);
        Assert.Equal("foreign", await rig.ScalarAsync($"select kind from stacks where name = '{App}'"));
        Assert.DoesNotContain("/take-over", await PageAsync(rig, "/stacks?open=" + App), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_kept_foreign_stack_that_runs_another_image_stays_foreign_and_offers_take_in_and_uninstall()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        await KeepAsync(rig, App);
        rig.Engine.AddProject(App, "web", "running", image: "registry.example.com/other/thing:1");
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        var html = await PageAsync(rig, "/stacks/" + App);
        Assert.Contains("/stacks/" + App + "/take-over", html);
        Assert.Contains(">Fremd<", html);
        Assert.Contains("/uninstall", html);                                                 // decision 189: a foreign stack is uninstalled like an app of ours
        Assert.DoesNotContain("Adresse setzen", html);
    }

    [Fact]
    public async Task The_address_form_of_a_store_stack_sets_a_route_and_moves_it_through_the_address_job()
    {
        await using var rig = await RunningAppAsync(address: false);
        var html = await PageAsync(rig, "/stacks/" + App);
        Assert.Contains("Adresse setzen", html);
        Assert.Contains("value=\"" + App + ".home.example.com\"", html);                    // the plain name is the field's start

        var post = await rig.Kit.Client.SendAsync(rig.Kit.Post("/stacks/" + App, rig.Owner, ("do", "address"), ("host", "")), TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.SeeOther, post.StatusCode);
        var job = post.Headers.Location!.ToString();
        Assert.StartsWith("/installs/", job);
        Assert.Equal("ok", (await rig.DoneAsync(job["/installs/".Length..])).Outcome);
        Assert.Equal(App + ".home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Contains("PUT /routes/" + App + ".home.example.com", rig.Caddy!.Calls);

        var moved = await rig.Kit.Client.SendAsync(rig.Kit.Post("/stacks/" + App, rig.Owner, ("do", "address"), ("host", "Plain.home.example.com")), TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.SeeOther, moved.StatusCode);
        Assert.Equal("ok", (await rig.DoneAsync(moved.Headers.Location!.ToString()["/installs/".Length..])).Outcome);
        Assert.Equal("plain.home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Contains("DELETE /routes/" + App + ".home.example.com", rig.Caddy.Calls);
    }

    private async Task<CatalogApp> DoorAppAsync(Rig rig) => (await rig.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);

    private static readonly System.Text.Json.JsonSerializerOptions Omit = new(System.Text.Json.JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    [Fact]
    public async Task A_kept_row_without_containers_is_listed_as_a_leftover_and_not_installed_but_only_when_the_machine_was_read()
    {
        await using var rig = await StartAsync(Catalog());
        await KeepAsync(rig, App);
        var machine = rig.Kit.App.Services.GetRequiredService<MachineSnapshot>();
        typeof(MachineSnapshot).GetField("_current", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(machine, MachineView.NotRead);
        var unread = await DoorAppAsync(rig);                                          // the machine was not read: nothing is guessed
        Assert.True(unread.Installed);
        Assert.Null(unread.Leftover);
        await machine.RefreshAsync(default);
        var left = await DoorAppAsync(rig);
        Assert.False(left.Installed);
        Assert.True(left.Leftover);
        Assert.Null(left.Blocked);
        Assert.Contains("\"leftover\":true", System.Text.Json.JsonSerializer.Serialize(left, Omit));
        rig.Engine.AddProject(App, "web", "exited");                                    // a stopped container is still a container
        await machine.RefreshAsync(default);
        var kept = await DoorAppAsync(rig);
        Assert.True(kept.Installed);
        Assert.DoesNotContain("leftover", System.Text.Json.JsonSerializer.Serialize(kept, Omit));
    }

    [Fact]
    public async Task A_persons_install_over_a_leftover_replaces_the_row_and_a_tool_or_the_app_itself_or_live_containers_keep_exists()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        await KeepAsync(rig, App);
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        rig.Engine.AddVolume(App + "_data");
        // a tool's install (not a person) is refused as before
        Assert.Equal("exists", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), false, default, byPerson: false)).Error!.Code);
        // the core and the app itself are refused, the stack stays
        await KeepAsync(rig, "julos", "core");
        Assert.NotNull((await rig.Desk.StartAsync(rig.Person, null, new InstallRequest("julos", null, null, null, false), true, default, byPerson: true)).Error);
        // a person's install replaces it
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default, byPerson: true);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Equal("family", await rig.ScalarAsync($"select kind from stacks where name = '{App}'"));
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from history where action = 'stack.forget' and stack = '{App}' and target = 'replaced by an install' and result = 'ok'"));
        Assert.True(rig.Engine.HasVolume(App + "_data"));                              // volumes are never touched
    }

    [Fact]
    public async Task An_install_over_a_kept_row_whose_name_shows_containers_in_docker_is_exists()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        await KeepAsync(rig, App);
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);     // read before the container appears: Docker is asked live
        rig.Engine.AddProject(App, "web", "running");
        Assert.Equal("exists", (await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default, byPerson: true)).Error!.Code);
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    // ---- a connect: an app that runs without a route and a link to the hub (decision 163)

    /// <summary>An app that runs (installed once, so a kept version and containers), with an address when <paramref name="address"/> says so, else without one.</summary>
    private async Task<Rig> RunningAppAsync(bool address, string? catalog = null)
    {
        var rig = await StartAsync(catalog ?? Catalog(compose: Short), caddy: true);
        Runs(rig, App, ImageRef);
        rig.Engine.SetImageConfig(ImageRef, ["PATH=/usr/bin", "BASE_DATA=/data"], "/app");
        var (first, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(error);
        await rig.QuestionAsync(first!);
        Assert.Null(rig.Desk.Answer(first!, address ? new InstallAnswer(first!, null, "home", false, false) : new InstallAnswer(first!, null, "none", null, false)));
        Assert.Equal(address ? "ok" : "ok_no_address", (await rig.DoneAsync(first!)).Outcome);
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        return rig;
    }

    private InstallRequest Connect(string? app = null, HubLink? link = null, bool replace = false) => new(app ?? App, null, "home", false, false, null, link ?? Link(), replace);

    [Fact]
    public async Task A_connect_hands_the_link_over_restarts_the_stack_with_its_version_and_puts_the_route_when_it_has_none()
    {
        await using var rig = await RunningAppAsync(address: false);
        var versions = await rig.ScalarAsync($"select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'");
        var current = await rig.ScalarAsync($"select current_version from stacks where name = '{App}'");
        var kind = await rig.ScalarAsync($"select kind from stacks where name = '{App}'");
        var calls = rig.Compose.Calls().Count;
        var (id, error) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("connect", view.Kind);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal(["address", "link", "restart"], view.Steps.Select(s => s.Key));
        Assert.All(view.Steps, s => Assert.Equal(StepState.Done, s.State));
        var host = App + ".home.example.com";
        Assert.Equal("{\"hub\":\"https://hub.example.com\",\"origin\":\"https://" + host + "\",\"code\":\"" + HubCode + "\"}", rig.Engine.Files[App + "_data/install.json"].Item1);
        Assert.Contains(rig.Engine.Writes(), w => w.Contains("/stop", StringComparison.Ordinal));     // the restart: Docker's own, in place (the engine stops, then starts)
        Assert.Contains(rig.Engine.Writes(), w => w.EndsWith("/start", StringComparison.Ordinal));
        Assert.Empty(rig.Compose.Commands().Skip(calls));                                  // no compose call at all: no up, no pull
        Assert.Contains("PUT /routes/" + host, rig.Caddy!.Calls);
        Assert.Equal(host, await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Equal(versions, await rig.ScalarAsync($"select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'"));
        Assert.Equal(current, await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
        Assert.Equal(kind, await rig.ScalarAsync($"select kind from stacks where name = '{App}'"));
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from history where action = 'app.connect' and stack = '{App}' and result = 'ok'"));
        Assert.DoesNotContain(HubCode, JsonSerializer.Serialize(view) + string.Join(" ", (await rig.Kit.AuditAsync("")).Select(a => a.Detail)) + await rig.ScalarAsync("select coalesce(string_agg(coalesce(target, '') || result || coalesce(action, ''), ' '), '') from history"));
    }

    [Fact]
    public async Task A_connect_of_an_app_that_has_an_address_skips_the_address_step_and_asks_caddy_for_nothing()
    {
        await using var rig = await RunningAppAsync(address: true);
        var puts = rig.Caddy!.Calls.Count(c => c.StartsWith("PUT ", StringComparison.Ordinal));
        var (id, error) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal([StepState.Skipped, StepState.Done, StepState.Done], view.Steps.Select(s => s.State));
        Assert.Equal(puts, rig.Caddy.Calls.Count(c => c.StartsWith("PUT ", StringComparison.Ordinal)));
        Assert.Contains("\"origin\":\"https://" + App + ".home.example.com\"", rig.Engine.Files[App + "_data/install.json"].Item1);
    }

    [Fact]
    public async Task A_connect_of_an_app_that_is_not_installed_or_is_a_leftover_is_not_installed_and_makes_nothing()
    {
        await using var rig = await StartAsync(Catalog(compose: Short), caddy: true);
        Assert.Equal("not_installed", (await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default)).Error!.Code);
        await KeepAsync(rig, App);                                                         // a kept row, no container on the machine: a leftover
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        Assert.Equal("not_installed", (await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default)).Error!.Code);
        Assert.Null(rig.Desk.Running);
        Assert.Empty(rig.Engine.Files);
        Assert.DoesNotContain(rig.Compose.Commands(), c => c == "up");
    }

    [Theory]
    [InlineData("docker-app")]
    [InlineData("caddy")]
    public async Task A_connect_of_the_app_itself_or_of_caddy_is_protected(string name)
    {
        await using var rig = await StartAsync(Catalog(compose: Short), caddy: true);
        Assert.Equal("protected", (await rig.Desk.ConnectAsync(rig.Person, null, Connect(name), default)).Error!.Code);
        Assert.Equal("protected", (await rig.DoorAsync<DoorStartInstall, DoorStartInput, InstallStarted>(new DoorStartInput(name, null, "home", false, Link(), false, true))).Error!.Code);
        Assert.Null(rig.Desk.Running);
    }

    [Fact]
    public async Task A_system_app_may_be_connected()
    {
        await using var rig = await RunningAppAsync(address: false, Catalog(compose: Short).Replace("\"versions\"", "\"system\":true,\"versions\"", StringComparison.Ordinal));
        var (id, error) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
        Assert.Null(error);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
    }

    [Fact]
    public async Task A_connect_with_a_reinstall_or_without_a_valid_link_is_refused_and_makes_nothing()
    {
        await using var rig = await RunningAppAsync(address: false);
        var calls = rig.Compose.Calls().Count;
        Assert.Equal("invalid", (await rig.Desk.ConnectAsync(rig.Person, null, Connect(replace: true), default)).Error!.Code);
        Assert.Equal("invalid", (await rig.DoorAsync<DoorStartInstall, DoorStartInput, InstallStarted>(new DoorStartInput(App, null, "home", false, Link(), true, true))).Error!.Code);
        Assert.Equal("invalid_link", (await rig.Desk.ConnectAsync(rig.Person, null, new InstallRequest(App, null, "home", false, false), default)).Error!.Code);
        Assert.Equal("invalid_link", (await rig.DoorAsync<DoorStartInstall, DoorStartInput, InstallStarted>(new DoorStartInput(App, null, "home", false, null, false, true))).Error!.Code);
        Assert.Equal("invalid_link", (await rig.Desk.ConnectAsync(rig.Person, null, Connect(link: Link(code: "jos_inst_short")), default)).Error!.Code);
        Assert.Null(rig.Desk.Running);
        Assert.Equal(calls, rig.Compose.Calls().Count);
        Assert.False(rig.Engine.Files.ContainsKey(App + "_data/install.json"));
    }

    /// <summary>
    /// A stack whose stored version is old and differs from what runs (decision 174): the file names the service "web" and an old image, the running container is service "app" with another image tag, mounts the data volume at /srv and has BASE_DATA only in its own environment.
    /// </summary>
    [Fact]
    public async Task The_tool_set_stack_address_routes_a_move_to_the_running_container_not_to_the_catalog_service()
    {
        await using var rig = await DriftedAppAsync(address: true);
        var moved = await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App, "plain.home.example.com", true), Via.Token);
        Assert.True(moved.Ok, moved.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(moved.Value!.Id)).Outcome);
        Assert.Contains("PUT /routes/plain.home.example.com", rig.Caddy!.Calls);
        Assert.Contains(App + "-app-1:8080", string.Join("\n", rig.Caddy.Bodies));
        Assert.Contains("DELETE /routes/" + App + ".home.example.com", rig.Caddy.Calls);
    }

    private async Task<Rig> DriftedAppAsync(bool address = false, string? image = null)
    {
        var rig = await StartAsync(Catalog(compose: Short), caddy: true);
        await KeepAsync(rig, App, "family");
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default))
        {
            var stacks = rig.Kit.App.Services.GetRequiredService<StackStore>();
            var row = (await stacks.FindAsync(tx, App, default))!;
            await stacks.SetCurrentAsync(tx, row.Id, 1, default);                          // the stored version: service "web", image "x", never what runs
            if (address) await stacks.SetAddressAsync(tx, row.Id, App + ".home.example.com", default);
            await tx.CommitAsync(default);
        }
        var name = rig.Engine.AddProject(App, "app", "running", image: image ?? ImageName + ":2.0.0");
        rig.Engine.EnvOf[name] = ["PATH=/usr/bin", "BASE_DATA=/srv/state", "ONLY_RUNNING=1"];
        rig.Engine.MountsOf[name] = [(App + "_data", "/srv", null, false)];
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        return rig;
    }

    [Fact]
    public async Task A_connect_works_on_what_runs_not_on_the_stored_version_finds_the_running_service_links_in_its_data_folder_routes_to_it_and_restarts_in_place_with_no_compose_call()
    {
        await using var rig = await DriftedAppAsync();
        var stored = await rig.ScalarAsync($"select v.compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'");
        var versions = await rig.ScalarAsync($"select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'");
        var kind = await rig.ScalarAsync($"select kind from stacks where name = '{App}'");
        var (id, error) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.All(view.Steps, s => Assert.Equal(StepState.Done, s.State));
        var host = App + ".home.example.com";
        // the link is in the running container's data folder: its mount /srv and its own BASE_DATA /srv/state
        Assert.Equal("{\"hub\":\"https://hub.example.com\",\"origin\":\"https://" + host + "\",\"code\":\"" + HubCode + "\"}", rig.Engine.Files[App + "_data/state/install.json"].Item1);
        Assert.Single(rig.Engine.Files);
        // the route points at the running container
        Assert.Contains("PUT /routes/" + host, rig.Caddy!.Calls);
        Assert.Contains(App + "-app-1:8080", string.Join("\n", rig.Caddy.Bodies));
        // restarted by Docker, in place (stop, then start); Compose was not called at all
        Assert.Contains(rig.Engine.Writes(), w => w.Contains("/stop", StringComparison.Ordinal));
        Assert.Contains(rig.Engine.Writes(), w => w.EndsWith("/start", StringComparison.Ordinal));
        Assert.Empty(rig.Compose.Commands());
        // the stored version is untouched
        Assert.Equal(stored, await rig.ScalarAsync($"select v.compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'"));
        Assert.Equal(versions, await rig.ScalarAsync($"select count(*) from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}'"));
        Assert.Equal(kind, await rig.ScalarAsync($"select kind from stacks where name = '{App}'"));
        Assert.DoesNotContain(HubCode, JsonSerializer.Serialize(view));
    }

    [Fact]
    public async Task A_connect_reads_the_subfolder_of_the_mount_that_holds_base_data_and_not_a_read_only_second_mount_of_the_same_volume()
    {
        await using var rig = await DriftedAppAsync();
        var name = App + "-app-1";
        rig.Engine.EnvOf[name] = ["PATH=/usr/bin", "BASE_DATA=/data"];
        rig.Engine.MountsOf[name] = [(App + "_data", "/run/db-secret", null, true), (App + "_data", "/data", "app", false)];
        var (id, error) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
        Assert.Null(error);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        Assert.Contains("\"code\":\"" + HubCode + "\"", rig.Engine.Files[App + "_data/app/install.json"].Item1);
        Assert.Single(rig.Engine.Files);
    }

    [Fact]
    public async Task A_connect_whose_container_does_not_come_back_is_not_running_takes_the_link_out_and_calls_no_compose()
    {
        await using var rig = await DriftedAppAsync(address: true);
        rig.Engine.StaysDown.Add(App + "-app-1");
        var (id, error) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("not_running", view.Outcome);
        Assert.False(rig.Engine.Files.ContainsKey(App + "_data/state/install.json"));
        Assert.Empty(rig.Compose.Commands());                                              // nothing is rolled back or deployed
    }

    [Fact]
    public async Task A_connect_finds_no_service_when_none_or_several_running_containers_match_and_restarts_nothing()
    {
        await using var rig = await DriftedAppAsync(address: true);
        rig.Engine.AddProject(App, "second", "running", image: ImageName + ":3.0.0");      // two containers of the app's image: not one
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        var (id, _) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("link_no_place", view.Outcome);
        Assert.Contains("service_not_found", view.Warnings);
        Assert.DoesNotContain(rig.Engine.Writes(), w => w.Contains("/stop", StringComparison.Ordinal));
        Assert.Empty(rig.Compose.Commands());
        Assert.Empty(rig.Engine.Files);
    }

    [Fact]
    public async Task The_door_passes_connect_through()
    {
        await using var rig = await RunningAppAsync(address: false);
        var started = await rig.DoorAsync<DoorStartInstall, DoorStartInput, InstallStarted>(new DoorStartInput(App, null, "home", false, Link(), false, true));
        Assert.True(started.Ok);
        var view = await rig.DoneAsync(started.Value!.Id);
        Assert.Equal("connect", view.Kind);
        Assert.Equal("ok", view.Outcome);
    }

    // ---- the tools of the install (decision 167): the same acts as a person's, as a tool caller, with no question

    private const string FileChange = "DB=${DB_CONNECTION}\\n      - NEW=1";

    [Fact]
    public async Task The_tool_install_app_installs_with_caddys_proposal_and_no_hub_link_and_install_status_reads_the_job_and_a_second_install_is_exists()
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        Runs(rig, App, ImageRef);
        var started = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("missing", started.Value!.HubLink);
        Assert.Contains("link", started.Value.Note);
        var view = await rig.DoneAsync(started.Value.Id);                                       // no question was opened for the address: the proposal is taken
        Assert.Equal("ok", view.Outcome);
        Assert.Equal(App + ".home.example.com", view.Address);
        Assert.Equal("1", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
        Assert.DoesNotContain(rig.Engine.Files.Keys, k => k.EndsWith("install.json", StringComparison.Ordinal));      // no link to the hub
        var status = await rig.CallAsync<InstallStatus, InstallId, InstallView>(new(started.Value.Id), Via.Token);
        Assert.True(status.Ok, status.Error?.Code);
        Assert.Equal("ok", status.Value!.Outcome);
        Assert.Equal(ErrorKind.NotFound, (await rig.CallAsync<InstallStatus, InstallId, InstallView>(new(new string('a', 32)), Via.Token)).Error!.Kind);

        Assert.Equal("exists", (await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App), Via.Token)).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new("nothing-here"), Via.Token)).Error!.Kind);
    }

    [Fact]
    public async Task The_tools_that_ask_nobody_take_no_app_to_the_internet_and_name_the_one_that_asks()   // decision 209
    {
        await using (var home = await StartAsync(Catalog(), caddy: true))
        {
            Runs(home, App, ImageRef);
            Assert.Equal("use_install_app_from_source", (await home.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, Reach: "internet"), Via.Token)).Error!.Code);
            Assert.Equal("0", await home.ScalarAsync("select count(*) from stacks"));
        }
        // an entry whose own reach is the internet
        var open = Catalog(compose: Short).Replace("\"reach\":\"home\"", "\"reach\":\"internet\"", StringComparison.Ordinal);
        await using var rig = await StartAsync(open, caddy: true);
        Runs(rig, App, ImageRef);
        Assert.Equal("use_install_app_from_source", (await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App), Via.Token)).Error!.Code);
        var started = await rig.CallAsync<InstallAppFromSource, InstallFromSourceInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(started.Value!.Id)).Outcome);
        Assert.Contains("\"reach\":\"internet\"", rig.Caddy!.Bodies.Last());
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        Assert.Equal("use_install_app_from_source", (await rig.CallAsync<ReinstallApp, AppName, AppJobStarted>(new(App), Via.Token)).Error!.Code);
        var renewed = await rig.CallAsync<InstallAppFromSource, InstallFromSourceInput, AppJobStarted>(new(App, Reinstall: true), Via.Token);
        Assert.True(renewed.Ok, renewed.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(renewed.Value!.Id)).Outcome);
    }

    [Fact]
    public async Task A_connect_that_would_set_an_address_on_the_internet_is_refused_and_names_the_tool_that_asks()   // decision 209
    {
        var open = Catalog(compose: Short).Replace("\"reach\":\"home\"", "\"reach\":\"internet\"", StringComparison.Ordinal);
        await using var rig = await RunningAppAsync(address: false, open);
        var puts = rig.Caddy!.Bodies.Count;
        Assert.Equal("use_set_stack_address", (await rig.CallAsync<ConnectApp, ConnectAppInput, AppJobStarted>(new(App), Via.Token)).Error!.Code);
        Assert.Equal(puts, rig.Caddy.Bodies.Count);
    }

    [Fact]
    public async Task A_tools_answer_to_the_address_question_keeps_the_app_at_home()   // decision 209
    {
        var open = Catalog().Replace("\"reach\":\"home\"", "\"reach\":\"internet\"", StringComparison.Ordinal);
        await using var rig = await StartAsync(open, caddy: true);
        Runs(rig, App, ImageRef);
        var (job, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(error);
        await rig.QuestionAsync(job!);
        Assert.Equal("use_set_stack_reach", (await rig.CallAsync<AnswerInstall, AnswerInstallInput, None>(new(job!), Via.Token)).Error!.Code);
        Assert.Equal("use_set_stack_reach", (await rig.CallAsync<AnswerInstall, AnswerInstallInput, None>(new(job!, Reach: "internet"), Via.Token)).Error!.Code);
        var answered = await rig.CallAsync<AnswerInstall, AnswerInstallInput, None>(new(job!, Reach: "home"), Via.Token);
        Assert.True(answered.Ok, answered.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(job!)).Outcome);
        Assert.Contains("\"reach\":\"home\"", rig.Caddy!.Bodies.Last());
    }

    [Fact]
    public async Task A_persons_answer_wins_over_what_the_tool_that_started_the_job_may_do()   // decision 209
    {
        await using var rig = await StartAsync(Catalog(), caddy: true);
        Runs(rig, App, ImageRef);
        var (job, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, HomeOnly: true), true, default);
        Assert.Null(error);
        await rig.QuestionAsync(job!);
        Assert.Null(rig.Desk.Answer(job!, new InstallAnswer(job!, null, "internet", false, false)));
        Assert.Equal("ok", (await rig.DoneAsync(job!)).Outcome);
        Assert.Contains("\"reach\":\"internet\"", rig.Caddy!.Bodies.Last());
    }

    [Fact]
    public async Task A_pull_that_fails_with_a_lease_that_does_not_exist_is_tried_once_more_by_an_install()
    {
        await using var rig = await StartAsync(Catalog());
        Runs(rig, App, ImageRef);
        rig.Compose.LeaseOnce("pull");
        var started = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App), Via.Token);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(started.Value!.Id)).Outcome);
        Assert.Equal(2, rig.Compose.Commands().Count(c => c == "pull"));
    }

    [Fact]
    public async Task The_tool_reinstall_app_renews_the_app_and_takes_caddys_proposal_for_an_app_without_a_route_and_refuses_what_is_not_installed()
    {
        await using var none = await StartAsync(Catalog(), caddy: true);
        Assert.Equal("not_installed", (await none.CallAsync<ReinstallApp, AppName, AppJobStarted>(new(App), Via.Token)).Error!.Code);

        await using var rig = await RunningAppAsync(address: false);
        File.WriteAllText(Path.Combine(rig.Data, "catalog.json"), Catalog(compose: Short).Replace("DB=${DB_CONNECTION}", FileChange));
        var started = await rig.CallAsync<ReinstallApp, AppName, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        var view = await rig.DoneAsync(started.Value!.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal("2", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
        Assert.Equal(App + ".home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task The_tool_uninstall_app_keeps_the_data_and_deleting_it_is_refused_as_invalid_and_names_the_other_tool()
    {
        await using var rig = await RunningAppAsync(address: true);
        var calls = rig.Compose.Calls().Count;
        var refused = await rig.CallAsync<UninstallApp, UninstallInput, AppJobStarted>(new(App, DeleteData: true), Via.Token);
        Assert.Equal("invalid", refused.Error!.Code);
        Assert.Contains("uninstall_app_delete_data", refused.Error.Message);
        Assert.Equal(calls, rig.Compose.Calls().Count);
        Assert.Null(rig.Desk.Running);
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));

        var kept = await rig.CallAsync<UninstallApp, UninstallInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(kept.Ok, kept.Error?.Code);
        var view = await rig.DoneAsync(kept.Value!.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Contains("database", view.Kept);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Equal("1", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
    }

    [Fact]
    public async Task The_tool_uninstall_app_delete_data_removes_the_database_and_names_the_data_step()
    {
        await using var rig = await RunningAppAsync(address: true);
        var gone = await rig.CallAsync<UninstallAppDeleteData, UninstallDeleteDataInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(gone.Ok, gone.Error?.Code);
        var view = await rig.DoneAsync(gone.Value!.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal(["address", "stop", "forget", "data"], view.Steps.Select(s => s.Key));
        Assert.All(view.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Empty(view.Kept);
        Assert.Equal("0", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task The_tool_remove_database_refuses_while_the_app_runs()
    {
        await using var rig = await RunningAppAsync(address: true);
        Assert.Equal("db_running", (await rig.CallAsync<RemoveDatabase, RemoveDatabaseToolInput, None>(new(App), Via.Token)).Error!.Code);
        Assert.Equal("1", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(App)}'")).ToString());

        // an app that does not run: its database goes on the call
        var other = "t" + _n + server.Suffix[..4] + "z";
        var made = await DatabaseAdmin.MakeAsync(server.InstallerSource, other, DbLimits.Default, DatabaseAdmin.NewPassword(), default);
        Assert.True(made.Ok, made.Error?.Code);
        var removed = await rig.CallAsync<RemoveDatabase, RemoveDatabaseToolInput, None>(new(other), Via.Token);
        Assert.True(removed.Ok, removed.Error?.Code);
        Assert.Equal("0", (await server.SuperScalarAsync<long>($"select count(*) from pg_database where datname = '{DockerApp.Databases.DbNames.Database(other)}'")).ToString());
    }

    [Fact]
    public async Task The_tool_connect_app_restarts_the_running_version_sets_the_route_skips_the_link_and_refuses_an_app_that_is_not_installed()
    {
        await using var none = await StartAsync(Catalog(compose: Short), caddy: true);
        Assert.Equal("not_installed", (await none.CallAsync<ConnectApp, ConnectAppInput, AppJobStarted>(new(App), Via.Token)).Error!.Code);

        await using var rig = await RunningAppAsync(address: false);
        var calls = rig.Compose.Calls().Count;
        var started = await rig.CallAsync<ConnectApp, ConnectAppInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("missing", started.Value!.HubLink);
        var view = await rig.DoneAsync(started.Value.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal([StepState.Done, StepState.Skipped, StepState.Done], view.Steps.Select(s => s.State));
        Assert.Contains("hub_link_missing", view.Warnings);
        Assert.Contains(rig.Engine.Writes(), w => w.Contains("/stop", StringComparison.Ordinal));
        Assert.Empty(rig.Compose.Commands().Skip(calls));                                  // in place: no up, no pull
        Assert.False(rig.Engine.Files.ContainsKey(App + "_data/install.json"));
        Assert.Equal(App + ".home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Equal(("1"), await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task The_tool_set_stack_address_puts_the_route_of_a_stack_without_one_and_refuses_a_stack_that_has_one_or_is_protected()
    {
        await using var rig = await RunningAppAsync(address: false);
        var started = await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal(App + ".home.example.com", started.Value!.Address);
        var view = await rig.DoneAsync(started.Value.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal(["address"], view.Steps.Select(s => s.Key));
        Assert.Equal(App + ".home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Equal("has_address", (await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App), Via.Token)).Error!.Code);
        Assert.Equal("protected", (await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new("caddy"), Via.Token)).Error!.Code);
        Assert.Equal("invalid", (await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App, "not a host"), Via.Token)).Error!.Code);
    }

    [Fact]
    public async Task The_tool_set_stack_address_moves_a_route_to_a_new_host_first_and_then_removes_the_old_one()
    {
        await using var rig = await RunningAppAsync(address: false);
        var first = await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App), Via.Token);
        Assert.Equal("ok", (await rig.DoneAsync(first.Value!.Id)).Outcome);
        var old = App + ".home.example.com";
        Assert.Equal("invalid", (await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App, null, true), Via.Token)).Error!.Code);
        Assert.Equal("nothing_to_do", (await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App, old, true), Via.Token)).Error!.Code);
        var moved = await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App, "plain.home.example.com", true), Via.Token);
        Assert.True(moved.Ok, moved.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(moved.Value!.Id)).Outcome);
        Assert.Equal("plain.home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        var calls = rig.Caddy!.Calls.ToList();
        Assert.True(calls.IndexOf("PUT /routes/plain.home.example.com") < calls.IndexOf("DELETE /routes/" + old), string.Join(",", calls));
    }

    [Fact]
    public void The_reach_of_a_route_is_the_asked_one_then_the_stored_one_then_the_entrys()
    {
        var entry = new CatalogInstall(App, "Todo", ImageName, "", "web", 8080, true, "home", false, []);
        Assert.Equal("home", InstallRules.Reach(null, null, entry));
        Assert.Equal("internet", InstallRules.Reach(null, "internet", entry));
        Assert.Equal("home", InstallRules.Reach("home", "internet", entry));
        Assert.Equal("internet", InstallRules.Reach("internet", null, entry));
        Assert.Equal("home", InstallRules.Reach("none", "bad", entry));
    }

    [Fact]
    public async Task The_tool_set_stack_reach_puts_the_route_once_with_the_new_reach_for_the_same_host_and_a_reinstall_keeps_it()
    {
        await using var rig = await RunningAppAsync(address: true);
        var host = App + ".home.example.com";
        Assert.Equal("home", await rig.ScalarAsync($"select reach from stacks where name = '{App}'"));
        var puts = rig.Caddy!.Calls.Count(x => x == "PUT /routes/" + host);
        var started = await rig.CallAsync<SetStackReach, StackReachInput, ReachStarted>(new(App, "internet"), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(started.Value!.Id)).Outcome);
        Assert.Equal(puts + 1, rig.Caddy.Calls.Count(x => x == "PUT /routes/" + host));
        Assert.Contains("\"reach\":\"internet\"", rig.Caddy.Bodies.Last());
        Assert.Equal("internet", await rig.ScalarAsync($"select reach from stacks where name = '{App}'"));
        Assert.Equal(host, await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Equal("nothing_to_do", (await rig.CallAsync<SetStackReach, StackReachInput, ReachStarted>(new(App, "internet"), Via.Token)).Error!.Code);
        // a reinstall that asks for no reach puts the stored one, not the entry's
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, true), true, default);
        Assert.Null(error);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        Assert.Contains("\"reach\":\"internet\"", rig.Caddy.Bodies.Last());
        Assert.Equal("internet", await rig.ScalarAsync($"select reach from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task The_tool_set_stack_reach_refuses_with_its_fixed_codes()
    {
        await using var rig = await RunningAppAsync(address: false);
        Task<string?> Code(string stack, string reach) => rig.CallAsync<SetStackReach, StackReachInput, ReachStarted>(new(stack, reach), Via.Token).ContinueWith(t => t.Result.Error?.Code);
        Assert.Equal("invalid", await Code(App, "everywhere"));
        Assert.Equal("invalid", await Code("not a stack", "home"));
        Assert.Equal("protected", await Code("caddy", "home"));
        Assert.Equal("not_found", await Code("nothing-here", "home"));
        Assert.Equal("no_address", await Code(App, "internet"));
        var answer = await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App), Via.Token);
        Assert.Equal("ok", (await rig.DoneAsync(answer.Value!.Id)).Outcome);
        Assert.Equal("nothing_to_do", await Code(App, "home"));
        // no Caddy connected
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default))
        {
            await rig.Kit.App.Services.GetRequiredService<CaddyKeyStore>().ClearAsync(tx, default);
            await tx.CommitAsync(default);
        }
        Assert.Equal("caddy_not_connected", (await rig.CallAsync<SetStackReach, StackReachInput, ReachStarted>(new(App, "internet"), Via.Token)).Error!.Code);
    }

    [Fact]
    public async Task A_protected_app_cannot_be_switched_to_home_and_the_route_of_the_protected_internet_stays_protected()
    {
        await using var rig = await RunningAppAsync(address: false, catalog: Catalog(",\"protected\":true", Short).Replace("\"reach\":\"home\"", "\"reach\":\"internet\"", StringComparison.Ordinal));
        var made = await rig.CallAsync<SetStackAddress, StackAddressInput, AddressStarted>(new(App), Via.Token);
        Assert.Equal("ok", (await rig.DoneAsync(made.Value!.Id)).Outcome);
        Assert.Contains("\"protected\":true", rig.Caddy!.Bodies.Last());
        Assert.Equal("protected_needs_internet", (await rig.CallAsync<SetStackReach, StackReachInput, ReachStarted>(new(App, "home"), Via.Token)).Error!.Code);
        Assert.Equal("nothing_to_do", (await rig.CallAsync<SetStackReach, StackReachInput, ReachStarted>(new(App, "internet"), Via.Token)).Error!.Code);
    }

    [Fact]
    public async Task A_connect_finds_the_service_of_a_hand_built_stack_by_the_image_of_its_running_container_and_a_stack_with_no_such_container_is_refused()
    {
        await using (var rig = await DriftedAppAsync())
        {
            // the running container is service "app", the catalog says "web": the image repository is the same
            var (id, error) = await rig.Desk.ConnectAsync(rig.Person, null, Connect(), default);
            Assert.Null(error);
            Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
            Assert.Contains("\"upstream\":\"" + App + "-app-1:8080\"", rig.Caddy!.Bodies.Last());
        }
        // no container of that service and none with the image: link_no_place, with the detail service_not_found
        await using var other = await DriftedAppAsync(address: true, image: "registry.example.com/other/thing:1.0");
        var (again, _) = await other.Desk.ConnectAsync(other.Person, null, Connect(), default);
        var failed = await other.DoneAsync(again!);
        Assert.Equal("link_no_place", failed.Outcome);
        Assert.Contains("service_not_found", failed.Warnings);
        Assert.Empty(other.Engine.Files);
        Assert.DoesNotContain(other.Engine.Writes(), w => w.Contains("/stop", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_connect_puts_the_route_first_uses_a_given_host_exactly_and_a_refused_host_ends_host_taken_before_the_link_and_the_restart()
    {
        await using var rig = await RunningAppAsync(address: false);
        var calls = rig.Compose.Calls().Count;
        rig.Caddy!.RouteAnswer = "refused";
        rig.Caddy.Reason = "name_unavailable";
        var (taken, error) = await rig.Desk.ConnectAsync(rig.Person, null, new InstallRequest(App, "mine.home.example.com", "home", false, false, null, Link()), default);
        Assert.Null(error);
        var failed = await rig.DoneAsync(taken!);
        Assert.Equal("host_taken", failed.Outcome);
        Assert.Equal(["address", "link", "restart"], failed.Steps.Select(s => s.Key));
        Assert.Equal([StepState.Failed, StepState.Wait, StepState.Wait], failed.Steps.Select(s => s.State));
        Assert.False(rig.Engine.Files.ContainsKey(App + "_data/install.json"));                                   // no link file
        Assert.DoesNotContain(rig.Compose.Calls().Skip(calls).Select((_, i) => rig.Compose.Rest(calls + i)), r => r.StartsWith("up", StringComparison.Ordinal));      // no restart
        Assert.Equal("", await rig.ScalarAsync($"select coalesce(address, '') from stacks where name = '{App}'"));
        Assert.Contains("host_taken", InstallRules.KnownCodes);

        // a given host is used as it is: the route is asked for exactly that name and Caddy's proposal is not asked
        rig.Caddy.RouteAnswer = "active";
        rig.Caddy.Reason = "";
        var proposals = rig.Caddy.Calls.Count(c => c.StartsWith("GET /proposal/", StringComparison.Ordinal));
        var (id, error2) = await rig.Desk.ConnectAsync(rig.Person, null, new InstallRequest(App, "mine.home.example.com", "home", false, false, null, Link()), default);
        Assert.Null(error2);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal(["address", "link", "restart"], view.Steps.Select(s => s.Key));
        Assert.Equal("mine.home.example.com", await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Contains("PUT /routes/mine.home.example.com", rig.Caddy.Calls);
        Assert.Equal(proposals + 1, rig.Caddy.Calls.Count(c => c.StartsWith("GET /proposal/", StringComparison.Ordinal)));            // one fresh proposal, to know whether Caddy would adopt (decision 172)
        Assert.Contains("\"adopt\":true", rig.Caddy.Bodies.Last());                                  // a connect with a typed host lets Caddy decide (decision 194)
        Assert.Contains("\"origin\":\"https://mine.home.example.com\"", rig.Engine.Files[App + "_data/install.json"].Item1);

        // the stack has its address now: another host is refused
        var other = await rig.Desk.ConnectAsync(rig.Person, null, new InstallRequest(App, "other.home.example.com", "home", false, false, null, Link()), default);
        Assert.Equal("invalid", other.Error!.Code);
    }

    private string PortCatalog() => Catalog(compose: Short).Replace("\"port\":8080", "\"port\":80", StringComparison.Ordinal);       // the stand-in engine publishes 80/tcp of a stack's container on 127.0.0.1:8081

    [Fact]
    public async Task A_proposal_that_says_adopt_makes_the_route_carry_adopt_and_the_published_port_and_the_step_says_adopted()
    {
        await using var rig = await StartAsync(PortCatalog(), caddy: true);
        rig.Caddy!.Adopt = true;
        Runs(rig, App, ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, false, AutoAddress: true), true, default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.Contains("\"adopt\":true", rig.Caddy.Bodies.Single());
        Assert.Contains("\"same_as\":\":8081\"", rig.Caddy.Bodies.Single());
        Assert.Contains("same_as=%3A8081", rig.Caddy.Queries.Last());
        Assert.Contains("upstream=" + Uri.EscapeDataString(App + "-web-1:80"), rig.Caddy.Queries.Last());
        Assert.Equal(App + ".home.example.com adopted", view.Steps.Single(x => x.Key == "address").Detail);
    }

    [Fact]
    public async Task A_proposal_without_adopt_sends_no_adopt_field_and_no_published_port_sends_no_same_as()
    {
        await using var rig = await StartAsync(Catalog(compose: Short), caddy: true);            // the catalog port 8080 is not published
        Runs(rig, App, ImageRef);
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, null, null, false, AutoAddress: true), true, default);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        var body = rig.Caddy!.Bodies.Single();
        Assert.DoesNotContain("adopt", body);
        Assert.DoesNotContain("same_as", body);
        Assert.DoesNotContain("same_as", rig.Caddy.Queries.Last());
        Assert.Equal(App + ".home.example.com", view.Steps.Single(x => x.Key == "address").Detail);

        // a host that is given (here the one a tool's set_stack_address took from the proposal) carries adopt only with a known port
        rig.Caddy.Adopt = true;
        rig.Caddy.Bodies.Clear();
        await rig.ScalarAsync($"update stacks set address = null where name = '{App}'");
        var (again, _, error2) = await rig.Desk.SetAddressAsync(rig.Person, null, App, null, null, null, default);
        Assert.Null(error2);
        Assert.Equal("ok", (await rig.DoneAsync(again!)).Outcome);
        Assert.DoesNotContain("adopt", rig.Caddy.Bodies.Single());
        Assert.DoesNotContain("same_as", rig.Caddy.Bodies.Single());
    }

    [Fact]
    public async Task A_given_host_is_refused_held_by_hand_as_host_taken_with_the_why_and_a_connect_with_a_typed_host_always_asks_to_adopt()
    {
        await using var rig = await RunningAppAsync(address: false, PortCatalog());
        rig.Caddy!.Adopt = true;
        rig.Caddy.RouteAnswer = "refused";
        rig.Caddy.Reason = "name_unavailable";
        rig.Caddy.Why = "held_by_hand";
        rig.Caddy.Bodies.Clear();
        var (taken, error) = await rig.Desk.ConnectAsync(rig.Person, null, new InstallRequest(App, App + ".home.example.com", "home", false, false, null, Link()), default);
        Assert.Null(error);
        var failed = await rig.DoneAsync(taken!);
        Assert.Equal("host_taken", failed.Outcome);
        Assert.Equal("caddy_refused:held_by_hand", failed.Steps.Single(x => x.Key == "address").Detail);
        Assert.Contains("\"adopt\":true", rig.Caddy.Bodies.Last());
        Assert.Contains("\"same_as\":\":8081\"", rig.Caddy.Bodies.Last());

        // a connect with a typed host that is not the one the proposal answers for still carries adopt and the running container as upstream (decision 194): Caddy decides
        rig.Caddy.RouteAnswer = "active";
        rig.Caddy.Reason = "";
        rig.Caddy.Why = "";
        rig.Caddy.Bodies.Clear();
        var (other, error2) = await rig.Desk.ConnectAsync(rig.Person, null, new InstallRequest(App, "mine.home.example.com", "home", false, false, null, Link()), default);
        Assert.Null(error2);
        Assert.Equal("ok", (await rig.DoneAsync(other!)).Outcome);
        Assert.Contains("\"adopt\":true", rig.Caddy.Bodies.Single());
        var upstream = System.Text.Json.JsonDocument.Parse(rig.Caddy.Bodies.Single()).RootElement.GetProperty("upstream").GetString()!;
        Assert.Contains("upstream=" + Uri.EscapeDataString(upstream), rig.Caddy.Queries.Last());     // the very upstream the proposal was asked with: the running container's name and port
    }

    // ---- the tools link the app to the hub (decision 177)

    private const string HubKey = "hub_key_abc123_0123456789abcdefghij0123456789";

    private static async Task<FakeHub> HubAsync(Rig rig, string? address = null)
    {
        var hub = new FakeHub();
        await rig.Kit.App.Services.GetRequiredService<Base.Web.HubKeyStore>().SaveAsync(address ?? hub.Address, null, HubKey);
        return hub;
    }

    [Fact]
    public async Task The_tool_install_app_gets_a_code_for_the_proposed_host_and_installs_with_the_link_and_a_refusal_is_a_code()
    {
        await using var rig = await StartAsync(Catalog(compose: Short), caddy: true);
        await using var hub = await HubAsync(rig);
        Runs(rig, App, ImageRef);
        rig.Engine.SetImageConfig(ImageRef, ["PATH=/usr/bin", "BASE_DATA=/data"], "/app");
        var host = App + ".home.example.com";
        var started = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("linked", started.Value!.HubLink);
        Assert.Null(started.Value.Reason);
        Assert.Equal("ok", (await rig.DoneAsync(started.Value.Id)).Outcome);
        Assert.Equal("POST /api/store/v1/link-code", Assert.Single(hub.Calls));
        Assert.Equal("Bearer " + HubKey, hub.Bearers.Single());
        Assert.Equal("{\"app\":\"" + App + "\",\"origin\":\"https://" + host + "\",\"label\":\"Todo\"}", hub.Bodies.Single());      // no other field
        Assert.Equal("{\"hub\":\"https://hub.example.com\",\"origin\":\"https://" + host + "\",\"code\":\"" + HubCode + "\"}", rig.Engine.Files[App + "_data/install.json"].Item1);
        Assert.Equal(host, await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task The_tool_install_app_says_pending_for_rights_the_owner_still_grants_and_a_given_host_is_the_origin()
    {
        await using var rig = await StartAsync(Catalog(compose: Short), caddy: true);
        await using var hub = await HubAsync(rig);
        hub.Pending = "\"agent\",\"vault\"";
        Runs(rig, App, ImageRef);
        rig.Engine.SetImageConfig(ImageRef, ["PATH=/usr/bin", "BASE_DATA=/data"], "/app");
        var started = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, "mine.home.example.com"), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("pending:agent,vault", started.Value!.HubLink);
        Assert.Contains("\"origin\":\"https://mine.home.example.com\"", hub.Bodies.Single());
        Assert.Equal("ok", (await rig.DoneAsync(started.Value.Id)).Outcome);
        Assert.Contains("\"origin\":\"https://mine.home.example.com\"", rig.Engine.Files[App + "_data/install.json"].Item1);
    }

    [Fact]
    public async Task A_401_of_the_hub_is_hub_no_install_right_and_install_app_goes_on_without_a_link_unless_the_link_was_asked()
    {
        await using var rig = await StartAsync(Catalog(compose: Short), caddy: true);
        await using var hub = await HubAsync(rig);
        hub.Refuse = (401, "unauthorized");
        var asked = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, Link: true), Via.Token);
        Assert.Equal("hub_no_install_right", asked.Error!.Code);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));          // nothing started
        Runs(rig, App, ImageRef);
        var started = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("missing", started.Value!.HubLink);
        Assert.Equal("hub_no_install_right", started.Value.Reason);
        Assert.Contains("install", started.Value.Note);
        Assert.Equal("ok", (await rig.DoneAsync(started.Value.Id)).Outcome);
        Assert.DoesNotContain(rig.Engine.Files.Keys, k => k.EndsWith("install.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_hubs_other_codes_pass_through_as_link_codes_a_closed_hub_is_unreachable_no_hub_is_not_connected_and_link_false_asks_nothing()
    {
        await using var rig = await StartAsync(Catalog(compose: Short), caddy: true);
        var none = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, Link: true), Via.Token);
        Assert.Equal("hub_not_connected", none.Error!.Code);
        await using var hub = await HubAsync(rig);
        hub.Refuse = (409, "taken_origin");
        Assert.Equal("link_taken_origin", (await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, Link: true), Via.Token)).Error!.Code);
        hub.Refuse = (429, "too_many");
        Assert.Equal("link_too_many", (await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, Link: true), Via.Token)).Error!.Code);
        await rig.Kit.App.Services.GetRequiredService<Base.Web.HubKeyStore>().SaveAsync("http://127.0.0.1:1", null, HubKey);
        Assert.Equal("hub_unreachable", (await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, Link: true), Via.Token)).Error!.Code);
        var calls = hub.Calls.Count;
        Runs(rig, App, ImageRef);
        var off = await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App, Link: false), Via.Token);
        Assert.True(off.Ok, off.Error?.Code);
        Assert.Equal("missing", off.Value!.HubLink);
        Assert.Equal(calls, hub.Calls.Count);
        Assert.Equal("ok", (await rig.DoneAsync(off.Value.Id)).Outcome);
    }

    [Fact]
    public async Task The_tool_connect_app_gets_a_code_for_the_address_of_the_stack_and_runs_the_link_step()
    {
        await using var rig = await RunningAppAsync(address: true);
        await using var hub = await HubAsync(rig);
        hub.Pending = "\"agent\"";
        var host = App + ".home.example.com";
        var started = await rig.CallAsync<ConnectApp, ConnectAppInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("pending:agent", started.Value!.HubLink);
        var view = await rig.DoneAsync(started.Value.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal(["address", "link", "restart"], view.Steps.Select(s => s.Key));
        Assert.Equal(StepState.Done, view.Steps.Single(s => s.Key == "link").State);
        Assert.Contains("\"origin\":\"https://" + host + "\"", hub.Bodies.Single());
        Assert.Equal("{\"hub\":\"https://hub.example.com\",\"origin\":\"https://" + host + "\",\"code\":\"" + HubCode + "\"}", rig.Engine.Files[App + "_data/install.json"].Item1);
    }

    [Fact]
    public async Task The_tool_connect_app_without_an_address_asks_for_the_proposed_host_and_a_refusal_runs_without_the_link()
    {
        await using var rig = await RunningAppAsync(address: false);
        await using var hub = await HubAsync(rig);
        hub.Refuse = (409, "install_off");
        var refused = await rig.CallAsync<ConnectApp, ConnectAppInput, AppJobStarted>(new(App, Link: true), Via.Token);
        Assert.Equal("link_install_off", refused.Error!.Code);
        var started = await rig.CallAsync<ConnectApp, ConnectAppInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("missing", started.Value!.HubLink);
        Assert.Equal("link_install_off", started.Value.Reason);
        Assert.Equal("ok", (await rig.DoneAsync(started.Value.Id)).Outcome);
        Assert.Contains("\"origin\":\"https://" + App + ".home.example.com\"", hub.Bodies.Last());
        Assert.False(rig.Engine.Files.ContainsKey(App + "_data/install.json"));
    }

    [Fact]
    public async Task The_tool_read_link_state_asks_for_the_stored_address_maps_the_answer_and_()
    {
        await using var rig = await RunningAppAsync(address: true);
        await using var hub = await HubAsync(rig);
        hub.State = "{\"linked\":true,\"app\":\"" + App + "\",\"scopes\":[\"signin\",\"tools\"]}";
        var read = await rig.CallAsync<ReadLinkState, LinkStateInput, LinkStateView>(new(App), Via.Token);
        Assert.True(read.Ok, read.Error?.Code);
        Assert.True(read.Value!.Linked);
        Assert.Equal(App, read.Value.App);
        Assert.Equal(["signin", "tools"], read.Value.Scopes);
        Assert.Equal("GET /api/store/v1/link-state?origin=https%3A%2F%2F" + App + ".home.example.com", hub.Calls.Single());
        Assert.Equal("Bearer " + HubKey, hub.Bearers.Single());
        hub.State = "{\"linked\":false,\"app\":null,\"scopes\":[]}";
        Assert.False((await rig.CallAsync<ReadLinkState, LinkStateInput, LinkStateView>(new(App), Via.Token)).Value!.Linked);
        Assert.Equal(ErrorKind.NotFound, (await rig.CallAsync<ReadLinkState, LinkStateInput, LinkStateView>(new("nothing-here"), Via.Token)).Error!.Kind);
    }

    [Fact]
    public async Task The_tool_read_link_state_of_a_stack_without_an_address_is_no_address_and_asks_nothing()
    {
        await using var rig = await RunningAppAsync(address: false);
        await using var hub = await HubAsync(rig);
        Assert.Equal("no_address", (await rig.CallAsync<ReadLinkState, LinkStateInput, LinkStateView>(new(App), Via.Token)).Error!.Code);
        Assert.Empty(hub.Calls);
    }
}
