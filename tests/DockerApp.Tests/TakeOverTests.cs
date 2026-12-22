using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Taking a running, hand-installed stack into the store (decisions 117 and 118) against the stand-in engine and Compose: the question and who may answer it, every refusal before anything changes, a copy of every volume before the store's version starts,
/// the way back by itself when something fails after the stop, the family row afterwards, and the exception that lets a stack join one named network. Made-up names only. Needs the test database (BASE_TEST_DB).
/// </summary>
public class TakeOverTests
{
    private const string App = "remote";
    private const string Digest = "sha256:1111111111111111111111111111111111111111111111111111111111111111";
    private const string ImageName = "registry.example.com/remote/web";
    private const string HandImage = "registry.example.com/remote/web:0.9";
    private const string Hand = "services:\n  web:\n    image: registry.example.com/remote/web:0.9\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";
    private const string Block = "services:\n  web:\n    image: {{image}}\n    volumes:\n      - data:/data\nvolumes:\n  data:\n";
    private const string Config = "{\"name\":\"remote\",\"services\":{\"web\":{\"image\":\"" + HandImage + "\",\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}},\"volumes\":{\"data\":{\"name\":\"remote_data\"}}}";

    private static string Entry(string app, string compose = Block, bool database = false, string exceptions = "") =>
        "{\"id\":\"" + app + "\",\"versions\":[{\"version\":\"1.0.0\",\"fingerprint\":\"" + (app == App ? Digest : "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(app))).ToLowerInvariant()) + "\"}],\"install\":{\"label\":\"Remote\",\"image\":\"" + ImageName + "\",\"compose\":" + JsonSerializer.Serialize(compose)
        + ",\"service\":\"web\",\"port\":8080,\"database\":" + (database ? "true" : "false") + ",\"reach\":\"home\"" + exceptions + "}}";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit; public required FakeEngine Engine; public required FakeCompose Compose; public required string Data, Owner, Root;
        public InstallDesk Desk => Kit.App.Services.GetRequiredService<InstallDesk>();
        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        public Actor Person = new("person", "Test Owner", null);

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            try { Directory.Delete(Data, true); } catch (IOException) { }
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }

        public async Task<Result<TOut>> RunAsync<TService, TIn, TOut>(TIn input, Via via) where TService : Service<TIn, TOut>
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

        public async Task<string> ScalarAsync(string sql) => (await Db.ScalarAsync<object>(sql, default))?.ToString() ?? "";

        /// <summary>A project that runs, whose file lies under the import root (so the app reads it where it is), with its settings file beside it and its volume.</summary>
        public void Project(string name, string text = Hand, string image = HandImage, bool volume = true)
        {
            var dir = Path.Combine(Root, name);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "compose.yml"), text);
            File.WriteAllText(Path.Combine(dir, ".env"), "TOKEN=made-up\n");
            Engine.AddProject(name, "web", "running", new() { ["com.docker.compose.project.config_files"] = dir + "/compose.yml", ["com.docker.compose.project.working_dir"] = dir }, image);
            if (volume) Engine.AddVolume(name + "_data");
        }

        public async Task<InstallView> DoneAsync(string id)
        {
            for (var i = 0; i < 600; i++)
            {
                if (Desk.Find(id) is { Done: true } v) return v;
                await Task.Delay(25, TestContext.Current.CancellationToken);
            }
            throw new TimeoutException("the take-over did not end");
        }

        public async Task<InstallView> TakeAsync(string app = App, string? host = null)
        {
            var (id, error) = await Desk.StartTakeOverAsync(Person, null, app, host, confirmed: true, TestContext.Current.CancellationToken);
            Assert.True(error is null, error?.Code);
            return await DoneAsync(id!);
        }

        public async Task<string> ErrorOfAsync(string app, bool confirmed = true) =>
            (await Desk.StartTakeOverAsync(Person, null, app, null, confirmed, TestContext.Current.CancellationToken)).Error?.Code ?? "started";
    }

    private static async Task<Rig> StartAsync(string catalog, string protectedNames = "julos,caddy", string? config = Config)
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        if (config is not null) compose.Config(config, App);
        var data = Directory.CreateTempSubdirectory("takedata").FullName;
        var root = Directory.CreateTempSubdirectory("takeroot").FullName;
        var file = Path.Combine(data, "catalog.json");
        File.WriteAllText(file, "{\"apps\":[" + catalog + "]}");
        Directory.CreateDirectory(Path.Combine(data, "backups"));
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_HEALTH"] = Path.Combine(data, "health.json");
            b.Configuration["DOCKER_CATALOG"] = file;
            b.Configuration["BASE_DATA"] = data;
            b.Configuration["DOCKER_BACKUP_DIR"] = Path.Combine(data, "backups");
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = Path.Combine(data, "backups");
            b.Configuration["DOCKER_PROTECTED"] = protectedNames;
            b.Configuration["DOCKER_IMPORT_ROOTS"] = root + "=" + root;
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(20), 2, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20), 0));
            b.Services.AddSingleton(new InstallTiming(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(1)));
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        return new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data, Owner = owner.Token, Root = root };
    }

    private static async Task<Rig> RunningAsync(string catalog, string text = Hand, string? config = Config, string app = App)
    {
        var rig = await StartAsync(catalog, config: config);
        rig.Project(app, text);
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        return rig;
    }

    private static string[] Ups(Rig rig) => [.. rig.Compose.Commands().Select((c, i) => (c, i)).Where(x => x.c == "up").Select(x => rig.Compose.SeenCompose(x.i + 1) ?? "")];

    [Fact]
    public async Task A_hand_installed_stack_is_taken_in_with_a_copy_of_every_volume_before_the_store_version_starts_and_ends_a_family_app_with_version_one_kept()
    {
        await using var rig = await RunningAsync(Entry(App));
        var view = await rig.TakeAsync();
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Equal(TakeIntoStoreRules.Steps, view.Steps.Select(s => s.Key));
        Assert.All(view.Steps, s => Assert.Equal(StepState.Done, s.State));

        // the row is the store's: family, version 2 runs, version 1 is what ran by hand (file and settings), and the way back is there
        Assert.Equal(("family", "2"), (await rig.ScalarAsync("select kind from stacks where name = 'remote'"), await rig.ScalarAsync("select current_version from stacks where name = 'remote'")));
        var versions = await rig.ScalarAsync("select string_agg(version::text || ':' || note, ',' order by version) from stack_versions v join stacks s on s.id = v.stack_id where s.name = 'remote'");
        Assert.StartsWith("1:", versions);
        Assert.Contains(",2:take over into the store 1.0.0", versions);
        Assert.Equal(Hand, rig.Compose.SeenCompose(rig.Compose.Commands().ToList().IndexOf("down") + 1));      // down with the file of version 1 ...
        Assert.Equal("TOKEN=made-up\n", rig.Compose.SeenEnv(rig.Compose.Commands().ToList().IndexOf("down") + 1));   // ... and its settings
        Assert.Equal(["down"], rig.Compose.Calls().Where(c => c.Contains("down")).Select(c => string.Join(' ', c.Skip(Array.IndexOf(c, "down")))));     // never -v, never --remove-orphans
        Assert.DoesNotContain(rig.Compose.Calls(), c => c.Contains("-v") || c.Contains("--volumes") || c.Contains("--remove-orphans"));
        var up = Assert.Single(Ups(rig));
        Assert.Contains(ImageName + "@" + Digest, up);                                                           // the store's block, by its fingerprint

        // a copy of the volume was made while nothing ran, before the one up: the helper container, the row of the copy, the order of the history
        Assert.Single(rig.Engine.Made, h => h.Mounts.Any(m => m.Source == "remote_data"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from copies where target = 'remote_data'"));
        var order = (await rig.ScalarAsync("select string_agg(action, ',' order by id) from history where action in ('install.step.copy', 'stack.take_over_up', 'app.take_over')")).Split(',');
        Assert.True(Array.IndexOf(order, "install.step.copy") < Array.IndexOf(order, "stack.take_over_up"), string.Join(",", order));
        Assert.Equal(["docker.install.start", "docker.install.done"], (await rig.Kit.AuditAsync("docker.install.")).Select(a => a.Event));

        // forgetting is still refused while containers exist (the app never drops a running stack's file)
        var forget = await rig.RunAsync<ForgetStackByPerson, StackCallInput, StackDone>(new(App, Confirmed: true), Via.Browser);
        Assert.Equal("has_containers", forget.Error!.Code);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stacks where name = 'remote'"));
    }

    [Fact]
    public async Task The_tool_take_over_stack_takes_a_hand_made_stack_in_with_no_question_and_refuses_the_core_the_app_itself_and_a_grant_of_exceptions()
    {
        const string Lan = "caddy_lan";
        const string Joined = "{\"name\":\"remote\",\"services\":{\"web\":{\"image\":\"" + HandImage + "\",\"networks\":{\"" + Lan + "\":null},\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}},"
            + "\"networks\":{\"" + Lan + "\":{\"name\":\"" + Lan + "\",\"external\":true}},\"volumes\":{\"data\":{\"name\":\"remote_data\"}}}";
        // a take-over that has to grant a network is a person's yes: refused, nothing changes
        await using (var granting = await RunningAsync(Entry(App, exceptions: ",\"exceptions\":[{\"kind\":\"network\",\"value\":\"" + Lan + "\"}]"), config: Joined))
        {
            var refused = await granting.RunAsync<TakeOverStack, TakeOverStackInput, InstallStarted>(new(App), Via.Token);
            Assert.Equal("exceptions_need_person", refused.Error!.Code);
            Assert.Equal("0", await granting.ScalarAsync("select count(*) from stacks where name = 'remote'"));
        }

        await using var rig = await StartAsync(string.Join(",", Entry(App), Entry("caddy"), Entry("docker-app")));
        rig.Project(App);
        rig.Project("caddy");
        rig.Compose.Config(Config.Replace("\"name\":\"remote\"", "\"name\":\"caddy\"").Replace("remote_data", "caddy_data"), "caddy");
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("protected", (await rig.RunAsync<TakeOverStack, TakeOverStackInput, InstallStarted>(new("caddy"), Via.Token)).Error!.Code);
        Assert.Equal("self", (await rig.RunAsync<TakeOverStack, TakeOverStackInput, InstallStarted>(new("docker-app"), Via.Token)).Error!.Code);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks"));

        var started = await rig.RunAsync<TakeOverStack, TakeOverStackInput, InstallStarted>(new(App), Via.Token);                  // the call is the yes
        Assert.True(started.Ok, started.Error?.Code);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(started.Value!.Id)).Outcome);
        Assert.Equal("family", await rig.ScalarAsync("select kind from stacks where name = 'remote'"));
    }

    [Fact]
    public async Task When_the_copy_cannot_be_made_the_store_version_never_starts_and_the_hand_version_is_brought_up_again()
    {
        await using var rig = await RunningAsync(Entry(App));
        rig.Engine.HelperFails = true;
        var view = await rig.TakeAsync();
        Assert.Equal("failed_way_back", view.Outcome);
        Assert.Contains(view.Steps, s => s is { Key: "copy", State: StepState.Failed, Detail: "copy_failed" });
        var ups = Ups(rig);
        Assert.Single(ups);                                                                                      // only the way back came up ...
        Assert.Equal(Hand, ups[0]);                                                                              // ... with the file of version 1; the store's version never ran
        Assert.DoesNotContain(rig.Compose.Calls(), c => c.Any(a => a.Contains(ImageName)));
    }

    [Fact]
    public async Task A_failure_after_the_stop_brings_version_one_up_again_by_itself_and_puts_the_kind_back()
    {
        await using var rig = await RunningAsync(Entry(App));
        rig.Compose.FailOnce("up");                                                                              // the store's version does not start
        var view = await rig.TakeAsync();
        Assert.Equal("failed_way_back", view.Outcome);
        Assert.Contains(view.Steps, s => s is { Key: "start", State: StepState.Failed });
        var order = rig.Compose.Commands().Where(c => c is "down" or "up").ToArray();
        Assert.Equal(["down", "up", "up"], order);                                                                // down, the store's version (failed), then the hand version
        var ups = Ups(rig);
        Assert.Contains(ImageName, ups[0]);
        Assert.Equal(Hand, ups[1]);
        Assert.Equal(("foreign", "1"), (await rig.ScalarAsync("select kind from stacks where name = 'remote'"), await rig.ScalarAsync("select current_version from stacks where name = 'remote'")));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from copies where target = 'remote_data'"));    // the copy stays
        Assert.Contains("failed_way_back", string.Join(" ", (await rig.Kit.AuditAsync("docker.install.")).Select(a => a.Detail)));
    }

    [Fact]
    public async Task When_even_the_way_back_fails_the_outcome_is_failed_and_the_copies_are_named()
    {
        await using var rig = await RunningAsync(Entry(App));
        rig.Compose.Fail("up");
        var view = await rig.TakeAsync();
        Assert.Equal("failed", view.Outcome);
        Assert.Contains("copies", view.Kept);
        Assert.Contains("copy:remote_data", view.Warnings);
        Assert.Equal("foreign", await rig.ScalarAsync("select kind from stacks where name = 'remote'"));
    }

    [Fact]
    public async Task Every_refusal_comes_before_anything_changes_and_with_its_own_code()
    {
        var database = Entry("dbapp", database: true);
        var envNeeds = Entry("needs", compose: Block.Replace("image: {{image}}\n", "image: {{image}}\n    environment:\n      - KEY=${NEEDED}\n"));
        var gone = Entry("novol", compose: Block.Replace("data:/data", "other:/data").Replace("volumes:\n  data:\n", "volumes:\n  other:\n"));
        await using var rig = await StartAsync(string.Join(",", Entry(App), database, envNeeds, gone, Entry("idle"), Entry("docker-app"), Entry("family-one"), Entry("far")));
        foreach (var name in new[] { "dbapp", "needs", "novol", "family-one" }) rig.Project(name);
        rig.Engine.AddProject("far", "web", "running");                                                         // no file in reach
        rig.Compose.Config(Config.Replace("\"name\":\"remote\"", "\"name\":\"dbapp\""), "dbapp");
        rig.Compose.Config(Config.Replace("\"name\":\"remote\"", "\"name\":\"needs\"").Replace("\"remote_data\"", "\"needs_data\""), "needs");
        rig.Compose.Config(Config.Replace("\"name\":\"remote\"", "\"name\":\"novol\"").Replace("\"data\":{\"name\":\"remote_data\"}", "\"other\":{\"name\":\"novol_other\"}"), "novol");
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default))
        {
            await rig.Kit.App.Services.GetRequiredService<StackStore>().CreateAsync(tx, new NewStack("family-one", "family"), default);
            await tx.CommitAsync(default);
        }

        Assert.Equal("self", await rig.ErrorOfAsync("docker-app"));
        Assert.Equal("self", await rig.ErrorOfAsync("docker-app", confirmed: false));                            // the app itself is refused before it is asked
        Assert.Equal("not_in_catalog", await rig.ErrorOfAsync("demo"));                                          // runs here, the catalog does not know it
        Assert.Equal("not_running", await rig.ErrorOfAsync("idle"));                                             // in the catalog, nothing runs
        Assert.Equal("unreachable_file", await rig.ErrorOfAsync("far"));
        Assert.Equal("already_store", await rig.ErrorOfAsync("family-one"));
        Assert.Equal("database_take_over", await rig.ErrorOfAsync("dbapp"));
        Assert.Equal("volume_missing", await rig.ErrorOfAsync("novol"));
        Assert.Equal("env_missing", await rig.ErrorOfAsync("needs"));

        var missing = (await rig.Desk.PlanAsync("novol", default)).Value!;
        Assert.Equal(["other"], missing.MissingVolumes);                                                         // the keys are listed
        Assert.Equal(["NEEDED"], (await rig.Desk.PlanAsync("needs", default)).Value!.MissingEnv);                // so are the names of the settings, never a value
        // nothing was started, stopped, copied or written
        Assert.DoesNotContain(rig.Compose.Commands(), c => c is "down" or "up" or "pull");
        Assert.Empty(rig.Engine.Made);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from copies"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks where name in ('dbapp', 'needs', 'novol', 'far')"));
    }

    [Fact]
    public async Task Only_a_person_in_the_browser_can_use_the_page_service_the_core_too_and_never_the_app_itself()
    {
        await using var rig = await StartAsync(string.Join(",", Entry(App), Entry("caddy"), Entry("docker-app")));
        rig.Project(App);
        rig.Project("caddy");
        rig.Compose.Config(Config.Replace("\"name\":\"remote\"", "\"name\":\"caddy\"").Replace("remote_data", "caddy_data"), "caddy");
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        // not a tool, and a token, a tool or a schedule is refused before anything is looked at
        Assert.NotNull(typeof(TakeIntoStore).GetCustomAttributes(typeof(NoToolAttribute), false).SingleOrDefault());
        Assert.Null(typeof(ReadTakeInPlan).GetCustomAttributes(typeof(NoToolAttribute), false).SingleOrDefault());          // the plan is a read tool (slice 4b)
        Assert.Equal("person_only", (await rig.RunAsync<TakeIntoStore, TakeInInput, InstallStarted>(new(App, Confirmed: true), Via.Token)).Error!.Code);
        // the question is gone (decision 165): the plan page is the one step before, a person's click starts it
        // never the app itself, with or without the yes
        Assert.Equal("self", (await rig.RunAsync<TakeIntoStore, TakeInInput, InstallStarted>(new("docker-app", Confirmed: true), Via.Browser)).Error!.Code);

        // the same one yes takes a core stack in
        var core = await rig.RunAsync<TakeIntoStore, TakeInInput, InstallStarted>(new("caddy", Confirmed: true), Via.Browser);
        Assert.True(core.Ok, core.Error?.Code);
        Assert.Equal("ok_no_address", (await rig.DoneAsync(core.Value!.Id)).Outcome);
        Assert.Equal("family", await rig.ScalarAsync("select kind from stacks where name = 'caddy'"));
    }

    [Fact]
    public async Task A_grant_of_a_network_lets_exactly_that_network_through_and_the_take_over_grants_it_with_its_one_yes()
    {
        const string Lan = "caddy_lan";
        const string Joined = "{\"name\":\"remote\",\"services\":{\"web\":{\"image\":\"" + HandImage + "\",\"networks\":{\"" + Lan + "\":null},\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}},"
            + "\"networks\":{\"" + Lan + "\":{\"name\":\"" + Lan + "\",\"external\":true}},\"volumes\":{\"data\":{\"name\":\"remote_data\"}}}";
        await using var rig = await RunningAsync(Entry(App, exceptions: ",\"exceptions\":[{\"kind\":\"network\",\"value\":\"" + Lan + "\"}]"), config: Joined);

        // the question names the network and whose it is
        var plan = (await rig.Desk.PlanAsync(App, default)).Value!;
        Assert.Null(plan.Refusal);
        Assert.Equal([new TakeInNetwork(Lan, "caddy")], plan.Networks);
        Assert.Equal(["remote_data"], plan.Volumes);
        Assert.Equal(["remote-web-1"], plan.Containers);

        var view = await rig.TakeAsync();
        Assert.Equal("ok_no_address", view.Outcome);
        Assert.Equal("network " + Lan, await rig.ScalarAsync("select kind || ' ' || value from stack_exceptions where stack = 'remote'"));
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'remote'"));
    }

    [Fact]
    public async Task Without_the_grant_the_network_of_a_core_stack_stops_the_take_over_before_anything_is_stopped()
    {
        const string Lan = "caddy_lan";
        const string Joined = "{\"name\":\"remote\",\"services\":{\"web\":{\"image\":\"" + HandImage + "\",\"networks\":{\"" + Lan + "\":null}}},\"networks\":{\"" + Lan + "\":{\"name\":\"" + Lan + "\",\"external\":true}},\"volumes\":{\"data\":{\"name\":\"remote_data\"}}}";
        await using var rig = await RunningAsync(Entry(App), config: Joined);                                    // the block lists no network exception
        var view = await rig.TakeAsync();
        Assert.Equal("unsafe_compose", view.Outcome);                                                            // the kept file is refused: its network is the core's
        Assert.DoesNotContain(rig.Compose.Commands(), c => c is "down" or "up");
        Assert.Empty(rig.Engine.Made);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stack_exceptions"));
    }

    [Fact]
    public async Task The_address_step_runs_only_when_a_host_was_given_and_a_wrong_host_is_refused_at_once()
    {
        await using var rig = await RunningAsync(Entry(App));
        var (id, error) = await rig.Desk.StartTakeOverAsync(rig.Person, null, App, "not a host", true, default);
        Assert.Null(id);
        Assert.Equal("invalid", error!.Code);
        var view = await rig.TakeAsync();
        Assert.Equal("", view.Steps.Single(s => s.Key == "address").Detail);
        Assert.Null(view.Address);
    }
}
