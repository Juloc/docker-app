using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web.Settings;
using Npgsql;
using DockerApp.Actions;
using DockerApp.Caddy;
using DockerApp.Install;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>Decision 184: an entry of a source is installed like one of our own apps, and signs in through the hub. Against the stand-in engine, Compose, Caddy and hub.</summary>
[Collection(SharedServerCollection.Name)]
public class SourceInstallTests(SharedServer server)
{
    private const string HubKey = "hub_key_abc123_0123456789abcdefghij0123456789";
    private const string CaddyKey = "cdy_abc123_0123456789abcdefghij0123456789";
    private const string ClientSecret = "cs_test_secret_value_abcdef0123456789";

    private readonly string _n = Guid.NewGuid().ToString("N")[..8];
    private string App => "s" + _n + server.Suffix[..5];

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit; public required FakeEngine Engine; public required FakeCompose Compose; public required string Data;
        public FakeCaddy? Caddy; public FakeHub? Hub;
        public InstallDesk Desk => Kit.App.Services.GetRequiredService<InstallDesk>();
        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        public Actor Person = new("person", "Test Owner", null);

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            if (Caddy is not null) await Caddy.DisposeAsync();
            if (Hub is not null) await Hub.DisposeAsync();
            try { Directory.Delete(Data, true); } catch (IOException) { }
        }

        public async Task<Result<TOut>> DoorAsync<TService, TIn, TOut>(TIn input) where TService : Service<TIn, TOut>
        {
            await using var scope = Kit.App.Services.CreateAsyncScope();
            var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
            request.Enter();
            request.MarkDoorPassed();
            return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
        }

        public async Task<InstallView> DoneAsync(string id)
        {
            for (var i = 0; i < 600; i++)
            {
                if (Desk.Find(id) is { Done: true } v) return v;
                await Task.Delay(25, TestContext.Current.CancellationToken);
            }
            throw new TimeoutException("the install did not end");
        }

        public required string Owner;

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

        public async Task ExecAsync(string sql, params object?[] args)
        {
            await using var tx = await SqlTx.BeginAsync(Db, default);
            await tx.ExecAsync(sql, default, args);
            await tx.CommitAsync(default);
        }

        public async Task<string> ScalarAsync(string sql) => (await Db.ScalarAsync<object>(sql, default))?.ToString() ?? "";

        public async Task<string> EnvAsync(string app)
        {
            await using var tx = await SqlTx.BeginAsync(Db, default);
            var stacks = Kit.App.Services.GetRequiredService<StackStore>();
            var row = await stacks.FindAsync(tx, app, default) ?? throw new InvalidOperationException("no stack");
            return (await stacks.VersionAsync(tx, row.Id, row.CurrentVersion!.Value, default))!.Env;
        }

        public async Task<string> EverythingAsync(InstallView view) =>
            await ScalarAsync("select coalesce(string_agg(coalesce(target, '') || result || action, ' '), '') from history") + string.Join(" ", (await Kit.AuditAsync("")).Select(a => a.Detail)) + JsonSerializer.Serialize(view);
    }

    private async Task<Rig> StartAsync(bool hub = true)
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var data = Directory.CreateTempSubdirectory("sourceinstall").FullName;
        var file = Path.Combine(data, "catalog.json");
        File.WriteAllText(file, "{\"apps\":[]}");
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_HEALTH"] = Path.Combine(data, "health.json");
            b.Configuration["DOCKER_CATALOG"] = file;
            b.Configuration["BASE_DATA"] = data;
            Directory.CreateDirectory(Path.Combine(data, "backups"));
            b.Configuration["DOCKER_BACKUP_DIR"] = Path.Combine(data, "backups");
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = Path.Combine(data, "backups");
            b.Configuration["DOCKER_PROTECTED"] = "julos,caddy";
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(20), 2, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20), 0));
            b.Services.AddSingleton(new InstallTiming(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(1)));
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var rig = new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data, Owner = owner.Token };
        rig.Caddy = new FakeCaddy();
        await kit.App.Services.GetRequiredService<SettingsStore>().SetInstanceAsync(CaddyClient.AddressKey, JsonSerializer.Serialize(rig.Caddy.Address));
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default))
        {
            await kit.App.Services.GetRequiredService<CaddyKeyStore>().SetAsync(tx, CaddyKey, default);
            await tx.CommitAsync(default);
        }
        if (hub)
        {
            rig.Hub = new FakeHub();
            await kit.App.Services.GetRequiredService<Base.Web.HubKeyStore>().SaveAsync(rig.Hub.Address, null, HubKey);
        }
        return rig;
    }

    private string Yml(bool oidc, string extraService = "", string volume = "") =>
        "x-matos:\n  id: " + App + "\n  name: Notes\n  ui:\n    service: web\n    port: 8080\n  variables:\n    - key: SECRET_KEY\n      type: secret\n      generate: true\n      required: true\n    - key: ADMIN_MAIL\n      label: Admin mail\n      required: true\n    - key: MODE\n      default: fast\n"
        + (oidc ? "  consumes:\n    - capability: identity.oidc\n      params:\n        callback: /auth/callback\n" : "")
        + "services:\n  web:\n    image: registry.example.com/notes/web:1.2.0\n    environment:\n      - SECRET_KEY=${SECRET_KEY}\n      - ADMIN_MAIL=${ADMIN_MAIL}\n      - MODE=${MODE}\n" + volume + extraService;

    /// <summary>A source with one entry, as the fetch would have stored it (the parser reads the file).</summary>
    private async Task SeedAsync(Rig rig, string yml, string state = "ok")
    {
        var read = SourceEntryParser.Read(yml, null, new HashSet<string>());
        Assert.True(read.Ok, string.Join("; ", read.Errors));
        var source = Guid.NewGuid();
        await rig.ExecAsync("insert into app_sources (id, name, url, added_by) values ($1, $2, $3, 'test')", source, "Example source", "https://git.example.com/team/apps");
        await rig.ExecAsync("insert into app_source_entries (source_id, path, app_id, name, compose, fields, state) values ($1, $2, $3, $4, $5, $6::jsonb, $7)", source, App + "/matos.yml", App, "Notes", yml, read.Entry!.FieldsJson, state);
    }

    private static string Config(string name, string extra = "") =>
        "{\"name\":\"" + name + "\",\"services\":{\"web\":{\"image\":\"registry.example.com/notes/web:1.2.0\"" + extra + "}}}";

    private void Runs(Rig rig, string config)
    {
        rig.Compose.Config(config, App);
        rig.Compose.Creates("up", 1, App, "web", "registry.example.com/notes/web:1.2.0");
    }

    private static readonly Dictionary<string, string> Inputs = new() { ["ADMIN_MAIL"] = "admin@example.com" };

    [Fact]
    public async Task The_store_door_proposes_an_address_for_an_entry_of_a_source_and_an_unknown_id_stays_not_found()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: false));
        var choice = await rig.Desk.ProposalAsync(App, default);                                          // the store asks this before it installs (decision 195)
        Assert.True(choice.Ok, choice.Error?.Code);
        Assert.False(string.IsNullOrEmpty(choice.Value!.Host));
        Assert.Equal("home", choice.Value.Reach);
        Assert.False(choice.Value.Protected);
        Assert.Equal(ErrorKind.NotFound, (await rig.Desk.ProposalAsync("nothing-here", default)).Error!.Kind);
    }

    [Fact]
    public async Task An_entry_installs_with_its_settings_sealed_its_address_and_a_record_that_says_where_it_came_from()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: false));
        Runs(rig, Config(App));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.True(view.Sourced);
        Assert.Equal(App + ".home.example.com", view.Address);
        Assert.Equal("foreign", await rig.ScalarAsync($"select kind from stacks where name = '{App}'"));
        Assert.Equal("Example source", await rig.ScalarAsync($"select source_name from stacks where name = '{App}'"));
        Assert.NotEqual("", await rig.ScalarAsync($"select coalesce(source_id::text, '') from stacks where name = '{App}'"));

        var env = await rig.EnvAsync(App);
        string Get(string k) => env.Split('\n').First(l => l.StartsWith(k + "=")).Split('=', 2)[1];
        var secret = Get("SECRET_KEY");
        Assert.True(secret.Length >= 32);
        Assert.Equal("admin@example.com", Get("ADMIN_MAIL"));
        Assert.Equal("fast", Get("MODE"));
        Assert.Equal("https://" + App + ".home.example.com", Get("MAT_PUBLIC_URL"));
        Assert.Equal("http://web:8080", Get("MAT_INTERNAL_URL"));
        Assert.True(Get("MAT_API_KEY").Length >= 32);
        Assert.Equal(new Uri(rig.Hub!.Address).GetLeftPart(UriPartial.Authority), Get("MAT_FRAME_ANCESTORS"));
        Assert.DoesNotContain("MATIDENTITY", env);
        Assert.Empty(rig.Hub.Calls);                                                                              // no sign-in asked: no hub call

        // the file: the ui service joins the proxy network and reads the settings; the images stay as the entry has them
        var text = await rig.ScalarAsync($"select v.compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}' and v.version = 1");
        Assert.Contains("registry.example.com/notes/web:1.2.0", text);
        Assert.Contains("- proxy", text);
        Assert.Contains("  proxy:\n    external: true", text);
        Assert.Contains("- MAT_PUBLIC_URL=${MAT_PUBLIC_URL}", text);
        Assert.Contains("- MAT_API_KEY=${MAT_API_KEY}", text);

        // no secret in an answer, a history line or the security history
        var everything = await rig.EverythingAsync(view);
        foreach (var value in new[] { secret, Get("MAT_API_KEY") }) Assert.DoesNotContain(value, everything);
        Assert.Contains("PUT /routes/" + App + ".home.example.com", rig.Caddy!.Calls);
    }

    [Fact]
    public async Task An_entry_that_declares_BASE_DATA_is_installed_with_the_proxy_trust_line()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: false).Replace("      - MODE=${MODE}\n", "      - MODE=${MODE}\n      - BASE_DATA=/data\n"));
        Runs(rig, Config(App));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        var text = await rig.ScalarAsync($"select v.compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}' and v.version = 1");
        Assert.Contains("- BASE_PROXY_TRUSTED=caddy", text);
    }

    [Fact]
    public async Task A_secret_the_installer_made_is_no_finding_for_the_person_and_a_secret_typed_into_the_file_stays_one()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        rig.Compose.Config(Config(App, ",\"environment\":{\"SECRET_KEY\":\"generated-value-0123456789\",\"MAT_API_KEY\":\"generated-value-0123456789\",\"MATIDENTITY_CLIENT_SECRET\":\"" + ClientSecret + "\",\"MATOS_NOTIFY_TOKEN\":\"nt_test_token_value_abcdef0123456789\",\"TYPED_PASSWORD\":\"typed-by-a-person-1\"}"), App);
        rig.Compose.Creates("up", 1, App, "web", "registry.example.com/notes/web:1.2.0");
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal(["web:TYPED_PASSWORD:secret_env"], view.Warnings.Where(w => w.EndsWith(":secret_env", StringComparison.Ordinal)));
        Assert.Equal("1", view.Steps.Single(s => s.Key == "check").Detail);
    }

    private async Task<Rig> RunningForeignAsync(bool container = true)
    {
        var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        if (container) rig.Engine.AddProject(App, "web", "running", image: "registry.example.com/notes/web:1.2.0");
        rig.Engine.AddVolume(App + "_data", App, "data");
        rig.Engine.VolumesInUse.Clear();                                                                        // the containers are down when the data goes
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        return rig;
    }

    [Fact]
    public async Task The_page_of_a_foreign_stack_offers_Uninstall_and_the_uninstall_removes_row_route_and_client_and_keeps_the_volumes()
    {
        await using var rig = await RunningForeignAsync();
        var response = await rig.Kit.Client.SendAsync(rig.Kit.Get("/stacks/" + App, rig.Owner), TestContext.Current.CancellationToken);
        Assert.Contains("/stacks/" + App + "/uninstall", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var gone = await rig.CallAsync<UninstallApp, UninstallInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(gone.Ok, gone.Error?.Code);
        var view = await rig.DoneAsync(gone.Value!.Id);
        Assert.Equal("ok", view.Outcome);
        Assert.Contains("volumes", view.Kept);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Contains("DELETE /routes/" + App + ".home.example.com", rig.Caddy!.Calls);
        Assert.Equal("DELETE /api/store/v1/oidc-client?app=" + App, rig.Hub!.Calls[^1]);
        Assert.True(rig.Engine.HasVolume(App + "_data"));
    }

    [Fact]
    public async Task The_tool_uninstall_with_data_removes_the_volumes_of_a_foreign_stack_too()
    {
        await using var rig = await RunningForeignAsync(container: false);
        rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RecountStorage();
        rig.Engine.RemoveProject(App);                                                                          // the fake Compose leaves its containers: a real down takes them
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        var gone = await rig.CallAsync<UninstallAppDeleteData, UninstallDeleteDataInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(gone.Ok, gone.Error?.Code);
        var view = await rig.DoneAsync(gone.Value!.Id);
        Assert.True(view.Outcome == "ok", view.Outcome + " " + string.Join(",", view.Steps.Select(x => x.Key + ":" + x.State + ":" + x.Detail)));
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Equal("DELETE /api/store/v1/oidc-client?app=" + App, rig.Hub!.Calls[^1]);
        Assert.False(rig.Engine.HasVolume(App + "_data"));
    }

    [Fact]
    public async Task The_page_offers_uninstall_with_the_data_that_names_the_volumes_and_after_the_yes_they_are_gone_and_copies_exist()
    {
        await using var rig = await RunningForeignAsync(container: false);
        rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RecountStorage();
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        var page = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/stacks/" + App, rig.Owner), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("/stacks/" + App + "/uninstall?data=1", page);
        var question = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/stacks/" + App + "/uninstall?data=1", rig.Owner), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(App + "_data", question);
        Assert.Contains("7", question);
        rig.Engine.RemoveProject(App);                                                                          // the fake Compose leaves its containers: a real down takes them
        var done = await rig.Kit.Client.SendAsync(rig.Kit.Post("/stacks/" + App + "/uninstall", rig.Owner, ("do", "data")), TestContext.Current.CancellationToken);
        Assert.True((int)done.StatusCode < 400, done.StatusCode.ToString());
        for (var i = 0; i < 200 && rig.Engine.HasVolume(App + "_data"); i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.False(rig.Engine.HasVolume(App + "_data"));
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from copies where target = '{App}_data' and removed_at is null"));
    }

    [Fact]
    public async Task The_door_uninstall_with_deleteData_removes_the_volumes_after_a_copy_and_without_it_the_data_stays()
    {
        await using var kept = await RunningForeignAsync(container: false);
        kept.Engine.RemoveProject(App);
        var keep = await kept.DoorAsync<DoorUninstall, DoorUninstallInput, InstallStarted>(new DoorUninstallInput(App));
        Assert.True(keep.Ok, keep.Error?.Code);
        var keptView = await kept.DoneAsync(keep.Value!.Id);
        Assert.Equal("ok", keptView.Outcome);
        Assert.Contains("volumes", keptView.Kept);
        Assert.True(kept.Engine.HasVolume(App + "_data"));
        Assert.Equal("0", await kept.ScalarAsync($"select count(*) from copies where target = '{App}_data'"));

        await using var rig = await RunningForeignAsync(container: false);
        rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RecountStorage();
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        rig.Engine.RemoveProject(App);
        var gone = await rig.DoorAsync<DoorUninstall, DoorUninstallInput, InstallStarted>(new DoorUninstallInput(App, true));
        Assert.True(gone.Ok, gone.Error?.Code);
        var view = await rig.DoneAsync(gone.Value!.Id);
        Assert.True(view.Outcome == "ok", view.Outcome + " " + string.Join(",", view.Steps.Select(x => x.Key + ":" + x.State + ":" + x.Detail)));
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.False(rig.Engine.HasVolume(App + "_data"));
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from copies where target = '{App}_data' and removed_at is null"));
    }

    [Theory]
    [InlineData("    volumes:\n      - /var/run/docker.sock:/var/run/docker.sock\n", true)]
    [InlineData("    volumes:\n      - type: bind\n        source: /run/docker.sock\n        target: /var/run/docker.sock\n", true)]
    [InlineData("    volumes:\n      - data:/data\n", false)]
    [InlineData("", false)]
    public async Task The_door_list_says_dockerAccess_for_a_source_entry_that_mounts_the_Docker_socket_and_leaves_it_out_otherwise(string volume, bool access)
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: false, volume: volume));
        var app = (await rig.DoorAsync<DoorListApps, None, CatalogList>(new None())).Value!.Apps.Single(a => a.Id == App);
        Assert.Equal(access ? true : null, app.DockerAccess);
        var json = JsonSerializer.Serialize(app, new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        Assert.Equal(access, json.Contains("\"dockerAccess\":true", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("services:\n  a:\n    volumes:\n      - \"/var/run/docker.sock:/s:ro\"\n", true)]
    [InlineData("services:\n  a:\n    volumes:\n      - /var/run/docker.sock.bak:/s\n", false)]
    [InlineData("services:\n  a:\n    image: x\n", false)]
    [InlineData("services:\n  a:\n    volumes: [unterminated\n", true)]
    [InlineData("&anchor: not yaml: [", true)]
    public void The_Docker_access_rule_reads_the_mounts_and_counts_a_file_it_cannot_read_as_access(string compose, bool access)
    {
        Assert.Equal(access, SocketAccess.OfCompose(compose));
    }

    [Fact]
    public void The_Docker_access_rule_counts_a_missing_text_as_access() => Assert.True(SocketAccess.OfCompose(null));

    [Fact]
    public async Task A_required_input_that_is_missing_is_refused_before_anything_is_made()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: false));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true), true, default, true);
        Assert.Null(id);
        Assert.Equal("invalid", error!.Code);
        Assert.Equal("required", error.Fields!["var_ADMIN_MAIL"]);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task An_entry_that_signs_in_through_the_hub_asks_for_its_client_before_the_start_and_gets_it_in_its_environment()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("ok", view.Outcome);
        Assert.Equal("POST /api/store/v1/oidc-client", Assert.Single(rig.Hub!.Calls));
        Assert.Equal("Bearer " + HubKey, rig.Hub.Bearers.Single());
        Assert.Equal("{\"app\":\"" + App + "\",\"origin\":\"https://" + App + ".home.example.com\",\"callback\":\"/auth/callback\"}", rig.Hub.Bodies.Single());
        // the call is a step of its own that ends before the start begins
        var actions = (await rig.ScalarAsync("select string_agg(action, ',' order by id) from history")).Split(',');
        Assert.True(Array.IndexOf(actions, "install.step.oidc") >= 0 && Array.IndexOf(actions, "install.step.oidc") < Array.IndexOf(actions, "install.step.start"));

        var env = await rig.EnvAsync(App);
        Assert.Contains("MATIDENTITY_AUTHORITY=https://hub.example.com", env);
        Assert.Contains("MATIDENTITY_CLIENT_ID=cl_test_1", env);
        Assert.Contains("MATIDENTITY_CLIENT_SECRET=" + ClientSecret, env);
        Assert.Contains("MATOS_NOTIFY_URL=https://hub.example.com/api/notify", env);
        Assert.Contains("MATOS_NOTIFY_TOKEN=nt_test_token_value_abcdef0123456789", env);
        Assert.DoesNotContain("MATIDENTITY_INTERNAL_URL", env);                                                 // the door gave none
        var text = await rig.ScalarAsync($"select v.compose from stack_versions v join stacks s on s.id = v.stack_id where s.name = '{App}' and v.version = 1");
        Assert.Contains("- MATIDENTITY_CLIENT_SECRET=${MATIDENTITY_CLIENT_SECRET}", text);
        Assert.DoesNotContain(ClientSecret, text);
        var everything = await rig.EverythingAsync(view);
        Assert.DoesNotContain(ClientSecret, everything);
        Assert.DoesNotContain("nt_test_token_value", everything);
        // a tool sees no secret of it
        var mask = new SecretMask(SecretMask.EnvValues(env));
        Assert.DoesNotContain(ClientSecret, mask.Apply("x " + ClientSecret + " y").Text);
    }

    private static string Answer(string? secret, string? token, string id = "cl_test_1") =>
        "{\"authority\":\"https://hub.example.com\",\"internalUrl\":null,\"clientId\":\"" + id + "\",\"clientSecret\":" + (secret is null ? "null" : "\"" + secret + "\"")
        + ",\"notifyUrl\":\"https://hub.example.com/api/notify\",\"notifyToken\":" + (token is null ? "null" : "\"" + token + "\"") + "}";

    [Fact]
    public async Task A_repeat_answer_without_a_secret_is_asked_again_once_with_rotate_and_its_values_are_stored()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        rig.Hub!.OidcQueue.Enqueue((200, Answer(null, null)));
        rig.Hub.OidcQueue.Enqueue((200, Answer("cs_rotated_secret_abcdef0123456789", "nt_rotated_token_abcdef0123456789")));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        Assert.Equal(["POST /api/store/v1/oidc-client", "POST /api/store/v1/oidc-client"], rig.Hub.Calls);
        Assert.DoesNotContain("rotate", rig.Hub.Bodies[0]);
        Assert.Contains("\"rotate\":true", rig.Hub.Bodies[1]);
        var env = await rig.EnvAsync(App);
        Assert.Contains("MATIDENTITY_CLIENT_SECRET=cs_rotated_secret_abcdef0123456789", env);
        Assert.Contains("MATOS_NOTIFY_TOKEN=nt_rotated_token_abcdef0123456789", env);
    }

    [Fact]
    public async Task A_notice_address_without_its_token_counts_as_a_repeat_answer()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        rig.Hub!.OidcQueue.Enqueue((200, Answer("cs_first_secret_abcdef0123456789", null)));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        Assert.Equal(2, rig.Hub.Calls.Count);
        Assert.Contains("MATOS_NOTIFY_TOKEN=nt_test_token_value_abcdef0123456789", await rig.EnvAsync(App));
    }

    [Fact]
    public async Task A_null_secret_after_rotate_is_hub_bad_answer_and_the_client_is_taken_back()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        rig.Hub!.OidcQueue.Enqueue((200, Answer(null, null)));
        rig.Hub.OidcQueue.Enqueue((200, Answer(null, null)));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Equal("hub_bad_answer", (await rig.DoneAsync(id!)).Outcome);
        Assert.Equal(["POST /api/store/v1/oidc-client", "POST /api/store/v1/oidc-client", "DELETE /api/store/v1/oidc-client?app=" + App], rig.Hub.Calls);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task A_path_the_entry_does_not_give_is_not_sent_and_an_empty_callback_is_never_sent()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true).Replace("        callback: /auth/callback\n", ""));
        Runs(rig, Config(App));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        Assert.Equal("{\"app\":\"" + App + "\",\"origin\":\"https://" + App + ".home.example.com\"}", rig.Hub!.Bodies.Single());
    }

    [Theory]
    [InlineData(400, "request_too_large")]
    [InlineData(400, "bad_request")]
    [InlineData(400, "bad_origin")]
    [InlineData(409, "not_in_catalog")]
    [InlineData(409, "not_foreign")]
    [InlineData(409, "own_origin")]
    [InlineData(409, "taken_origin")]
    [InlineData(409, "taken_app")]
    [InlineData(409, "install_off")]
    [InlineData(429, "too_many")]
    [InlineData(409, "origin_changed")]
    public async Task Each_refusal_of_the_door_is_a_link_code_with_a_text_in_both_languages(int status, string code)
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        rig.Hub!.OidcQueue.Enqueue((status, "{\"error\":{\"code\":\"" + code + "\"}}"));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("link_" + code, view.Outcome);
        Assert.Contains("link_" + code, InstallRules.KnownCodes);
        foreach (var file in new[] { "en", "de" })
            Assert.Contains("\nerr.link_" + code + " = ", "\n" + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "DockerApp", "Texts", file + ".txt")));
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task A_move_of_the_address_asks_the_door_again_with_the_new_origin_and_rotate_and_redeploys_with_the_new_secret()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        rig.Hub!.OidcQueue.Enqueue((200, Answer("cs_moved_secret_abcdef0123456789", "nt_moved_token_abcdef0123456789")));
        rig.Compose.Creates("up", 2, App, "web", "registry.example.com/notes/web:1.2.0");
        var (moveId, host, error) = await rig.Desk.SetAddressAsync(rig.Person, null, App, "new-" + App + ".home.example.com", null, null, default, move: true);
        Assert.Null(error);
        var view = await rig.DoneAsync(moveId!);
        Assert.True(view.Succeeded, view.Outcome);
        Assert.Equal(2, rig.Hub.Calls.Count);
        Assert.Contains("\"origin\":\"https://" + host + "\"", rig.Hub.Bodies[1]);
        Assert.Contains("\"rotate\":true", rig.Hub.Bodies[1]);
        var env = await rig.EnvAsync(App);
        Assert.Contains("MATIDENTITY_CLIENT_SECRET=cs_moved_secret_abcdef0123456789", env);
        Assert.Contains("MAT_PUBLIC_URL=https://" + host, env);
        Assert.Equal("2", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task When_the_hub_refuses_the_moved_sign_in_the_move_stands_and_the_job_says_so()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        rig.Hub!.OidcQueue.Enqueue((409, "{\"error\":{\"code\":\"taken_origin\"}}"));
        var (moveId, host, error) = await rig.Desk.SetAddressAsync(rig.Person, null, App, "new-" + App + ".home.example.com", null, null, default, move: true);
        Assert.Null(error);
        var view = await rig.DoneAsync(moveId!);
        Assert.Contains("sign_in_not_moved:link_taken_origin", view.Warnings);
        Assert.Equal(host, await rig.ScalarAsync($"select address from stacks where name = '{App}'"));
        Assert.Equal("1", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task A_failed_install_takes_the_client_back_at_the_hub_and_leaves_no_stack()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        rig.Compose.Fail("up");
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.False(view.Succeeded);
        Assert.Equal(["POST /api/store/v1/oidc-client", "DELETE /api/store/v1/oidc-client?app=" + App], rig.Hub!.Calls);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task An_uninstall_takes_the_client_back_and_a_reinstall_keeps_the_secrets_and_asks_the_hub_nothing()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        var (id, _) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Equal("ok", (await rig.DoneAsync(id!)).Outcome);
        var before = await rig.EnvAsync(App);

        rig.Compose.Creates("up", 2, App, "web", "registry.example.com/notes/web:1.2.0");
        var (again, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, Replace: true, AutoAddress: true), true, default, true);
        Assert.Null(error);
        var renewed = await rig.DoneAsync(again!);
        Assert.True(renewed.Succeeded, renewed.Outcome);
        Assert.Equal("2", await rig.ScalarAsync($"select current_version from stacks where name = '{App}'"));
        var after = await rig.EnvAsync(App);
        foreach (var key in new[] { "SECRET_KEY", "MAT_API_KEY", "MATIDENTITY_CLIENT_SECRET", "MATIDENTITY_CLIENT_ID", "MATOS_NOTIFY_TOKEN", "ADMIN_MAIL" })
            Assert.Equal(before.Split('\n').First(l => l.StartsWith(key + "=")), after.Split('\n').First(l => l.StartsWith(key + "=")));
        Assert.Single(rig.Hub!.Calls);                                                                          // only the first install asked

        var (gone, error2) = await rig.Desk.UninstallAsync(rig.Person, null, App, default);
        Assert.Null(error2);
        Assert.Equal("ok", (await rig.DoneAsync(gone!)).Outcome);
        Assert.Equal(["POST /api/store/v1/oidc-client", "DELETE /api/store/v1/oidc-client?app=" + App], rig.Hub.Calls);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
    }

    [Fact]
    public async Task Without_a_link_to_the_hub_an_entry_that_signs_in_is_refused_and_any_other_installs()
    {
        await using var rig = await StartAsync(hub: false);
        await SeedAsync(rig, Yml(oidc: true));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(id);
        Assert.Equal("needs_hub_link", error!.Code);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));

        await rig.ExecAsync("delete from app_sources");
        await SeedAsync(rig, Yml(oidc: false));
        Runs(rig, Config(App));
        var (plain, error2) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error2);
        var view = await rig.DoneAsync(plain!);
        Assert.Equal("ok", view.Outcome);
        Assert.DoesNotContain("MATIDENTITY", await rig.EnvAsync(App));
        Assert.Contains("MAT_FRAME_ANCESTORS=\"'self'\"", await rig.EnvAsync(App));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(403)]
    public async Task A_door_that_does_not_know_the_sign_in_or_refuses_it_is_needs_hub_link_and_nothing_stays(int status)
    {
        await using var rig = await StartAsync();
        rig.Hub!.OidcStatus = status;
        await SeedAsync(rig, Yml(oidc: true));
        Runs(rig, Config(App));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("needs_hub_link", view.Outcome);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.Equal(["POST /api/store/v1/oidc-client"], rig.Hub.Calls);                                         // nothing was made at the hub, so nothing is taken back
        Assert.DoesNotContain("up", rig.Compose.Commands());
    }

    [Fact]
    public async Task An_entry_with_a_bind_mount_is_refused_by_the_check_and_nothing_stays()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: false, volume: "    volumes:\n      - ./data:/data\n"));
        Runs(rig, Config(App, ",\"volumes\":[{\"type\":\"bind\",\"source\":\"/srv/other\",\"target\":\"/data\"}]"));
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false, AutoAddress: true, Variables: Inputs), true, default, true);
        Assert.Null(error);
        var view = await rig.DoneAsync(id!);
        Assert.Equal("unsafe_compose", view.Outcome);
        Assert.Equal("0", await rig.ScalarAsync($"select count(*) from stacks where name = '{App}'"));
        Assert.DoesNotContain("up", rig.Compose.Commands());
    }

    [Fact]
    public async Task The_tool_installs_an_entry_by_its_id_and_the_listing_marks_it_foreign_with_its_source()
    {
        await using var rig = await StartAsync();
        await SeedAsync(rig, Yml(oidc: false).Replace("      required: true\n    - key: MODE", "      default: me@example.com\n    - key: MODE"));
        Runs(rig, Config(App));
        var listed = await rig.CallAsync<ReadCatalogApps, None, CatalogList>(default, Via.Token);
        var app = Assert.Single(listed.Value!.Apps, a => a.Id == App);
        Assert.True(app.Foreign);
        Assert.Equal("Example source", app.Source);
        Assert.False(app.Installed);
        // a source's text is not the owner's catalog: the tool that asks nobody refuses it and names the one that asks (decision 209)
        Assert.Equal("use_install_app_from_source", (await rig.CallAsync<InstallApp, InstallAppInput, AppJobStarted>(new(App), Via.Token)).Error!.Code);
        var started = await rig.CallAsync<InstallAppFromSource, InstallFromSourceInput, AppJobStarted>(new(App), Via.Token);
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(started.Value!.Id)).Outcome);
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(default);
        Assert.Equal("use_install_app_from_source", (await rig.CallAsync<ReinstallApp, AppName, AppJobStarted>(new(App), Via.Token)).Error!.Code);
        var after = await rig.CallAsync<ReadCatalogApps, None, CatalogList>(default, Via.Token);
        var installed = Assert.Single(after.Value!.Apps, a => a.Id == App);
        Assert.True(installed.Installed);
        Assert.True(installed.Foreign);
    }
}
