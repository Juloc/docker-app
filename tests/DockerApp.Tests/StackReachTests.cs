using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Adopt;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// Every Compose project without a take-over (decision 101): how far the app reaches a project (pure), the list that merges the live projects with the kept ones, and pull, update and down in place or by the engine against the stand-in engine and
/// the stand-in Compose. A project is in reach only when its files lie under an import root of the form <c>/x=/x</c>. Needs the test database (BASE_TEST_DB).
/// </summary>
public class StackReachTests
{
    private static readonly IReadOnlyList<ImportRoot> Roots = ImportPaths.Parse("/opt/stacks=/opt/stacks,/opt/mounted=/import/1", out _);

    [Fact]
    public void A_project_is_in_place_only_when_every_file_and_the_folder_have_the_same_path_on_the_host_and_in_the_container()
    {
        Assert.Equal(StackReach.InPlace, StackReach.Of(false, Roots, ["/opt/stacks/paper/compose.yaml"], "/opt/stacks/paper"));
        Assert.Equal(StackReach.InPlace, StackReach.Of(false, Roots, ["/opt/stacks/paper/compose.yaml", "/opt/stacks/paper/override.yaml"], "/opt/stacks/paper"));
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, Roots, ["/opt/stacks/paper/compose.yaml", "/srv/other/override.yaml"], "/opt/stacks/paper"));   // one file outside
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, Roots, ["/opt/stacks/paper/compose.yaml"], "/srv/paper"));                                          // the folder outside
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, Roots, ["/opt/mounted/paper/compose.yaml"], "/opt/mounted/paper"));                                 // a root whose container path differs
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, Roots, ["/opt/stacks-x/paper/compose.yaml"], "/opt/stacks-x/paper"));                               // whole names only
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, Roots, ["/opt/stacks/../etc/compose.yaml"], "/opt/stacks/paper"));                                  // no ".."
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, Roots, [], "/opt/stacks/paper"));                                                                   // no file named
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, Roots, ["/opt/stacks/paper/compose.yaml"], null));                                                  // no folder named
        Assert.Equal(StackReach.EngineOnly, StackReach.Of(false, [], ["/opt/stacks/paper/compose.yaml"], "/opt/stacks/paper"));                                      // no roots at all
        Assert.Equal(StackReach.Kept, StackReach.Of(true, [], [], null));                                                                                            // a kept stack is the app's own file
    }

    [Fact]
    public void The_kind_the_state_and_the_image_to_pull_of_a_project_follow_fixed_rules()
    {
        var listed = new HashSet<string> { "extra" };
        Assert.Equal(["core", "core", "family", "foreign"], new[] { StackReach.KindOf("caddy", listed, false), StackReach.KindOf("extra", listed, false), StackReach.KindOf("mine", listed, true), StackReach.KindOf("paper", listed, false) });
        Assert.Equal(["absent", "running", "stopped", "partial"], new[] { StackReach.StateOf(0, 0), StackReach.StateOf(2, 2), StackReach.StateOf(0, 2), StackReach.StateOf(1, 2) });
        Assert.Equal(("registry.example.com/a/b:1.0", "registry.exa"), DeployDesk.PullTarget("registry.example.com/a/b:1.0"));
        Assert.Equal("postgres:latest", DeployDesk.PullTarget("postgres")!.Value.Reference);
        Assert.Null(DeployDesk.PullTarget("postgres@sha256:" + new string('a', 64)));
        Assert.Null(DeployDesk.PullTarget(null));
    }

    // ---- with the app

    private const string Clean = "{\"name\":\"paper\",\"services\":{\"web\":{\"image\":\"registry.example.com/paper/web:1.0\"}}}";
    private const string Refused = "{\"name\":\"paper\",\"services\":{\"web\":{\"image\":\"registry.example.com/paper/web:1.0\",\"build\":{\"context\":\".\"}}}}";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit;
        public required FakeEngine Engine;
        public required FakeCompose Compose;
        public required string Data, Owner, Root;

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
            var result = await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
            var desk = Kit.App.Services.GetRequiredService<DeployDesk>();                                    // a deploy answers when accepted (decision 159): wait for its job
            for (var i = 0; i < 400 && desk.Status(null) is { Ok: true, Value.State: "running" }; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
            return result;
        }

        /// <summary>A project "paper" whose file really lies under the root (same path inside and out), and "faraway" whose file does not.</summary>
        public string Project(string name, bool inReach)
        {
            var dir = inReach ? Path.Combine(Root, name) : "/srv/" + name;
            if (inReach)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "compose.yaml"), "services:\n  web:\n    image: registry.example.com/" + name + "/web:1.0\n");
            }
            Engine.AddProject(name, "web", "running", new() { ["com.docker.compose.project.config_files"] = dir + "/compose.yaml", ["com.docker.compose.project.working_dir"] = dir });
            return dir;
        }

        public async Task SeedKeptAsync(string name)
        {
            var store = Kit.App.Services.GetRequiredService<StackStore>();
            await using var tx = await SqlTx.BeginAsync(Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), TestContext.Current.CancellationToken);
            var id = await store.CreateAsync(tx, new NewStack(name, "family"), default);
            await store.AddVersionAsync(tx, id, new NewVersion("services:\n  web:\n    image: registry.example.com/demo/web:1.0\n", "", "first", "adopt", "test"), default);
            await store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(default);
        }

        public async Task<string> ScalarAsync(string sql) => (await Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>().ScalarAsync<object>(sql, default))?.ToString() ?? "";

        public async Task<string> HistoryAsync(string action) =>
            (await Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>().ScalarAsync<object>("select string_agg(result, ',' order by id) from history where action = $1", default, action))?.ToString() ?? "";

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            try { Directory.Delete(Data, true); } catch (IOException) { }
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    private static async Task<Rig> StartAsync()
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var data = Directory.CreateTempSubdirectory("reachdata").FullName;
        var root = Directory.CreateTempSubdirectory("reachroot").FullName;
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "julos";
            b.Configuration["DOCKER_IMPORT_ROOTS"] = root + "=" + root;
            b.Configuration["BASE_DATA"] = data;
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        return new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data, Owner = owner.Token, Root = root };
    }

    [Fact]
    public async Task The_list_merges_every_project_with_the_kept_ones_and_says_how_far_the_app_reaches_each()
    {
        await using var rig = await StartAsync();
        var dir = rig.Project("paper", inReach: true);
        rig.Project("faraway", inReach: false);
        await rig.SeedKeptAsync("demo");
        var list = (await rig.RunAsync<ListStacks, None, StackList>(default, Via.Token)).Value!.Stacks.ToDictionary(s => s.Name);

        Assert.Equal((true, "kept", 2, "running"), (list["demo"].Kept, list["demo"].Reach, list["demo"].Total, list["demo"].State));          // kept, and also on the machine
        Assert.Equal((false, "in_place", "foreign", "running", 1, 1), (list["paper"].Kept, list["paper"].Reach, list["paper"].Kind, list["paper"].State, list["paper"].Running, list["paper"].Total));
        Assert.Equal([dir + "/compose.yaml"], list["paper"].ConfigFiles);
        Assert.Equal((false, "engine_only"), (list["faraway"].Kept, list["faraway"].Reach));                                               // its file is outside the root
        Assert.Equal(("core", true, "engine_only"), (list["caddy"].Kind, list["caddy"].Protected, list["caddy"].Reach));                      // a core stack with no file in sight
        Assert.Equal("stopped", list["shop"].State);
        Assert.All(list.Values, s => Assert.DoesNotContain("secret", string.Join(" ", s.ConfigFiles ?? []), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_refusal_of_the_lint_blocks_an_update_in_place_and_a_clean_file_is_pulled_and_started_where_it_lies()
    {
        await using var rig = await StartAsync();
        var dir = rig.Project("paper", inReach: true);
        rig.Compose.Config(Refused, "paper");
        var refused = await rig.RunAsync<UpdateStack, UpdateInput, DeployStarted>(new("paper"), Via.Token);
        Assert.Equal("unsafe_compose", refused.Error!.Code);
        Assert.Contains("build", refused.Error.Message);
        Assert.DoesNotContain(rig.Compose.Calls(), c => c.Contains("pull") || c.Contains("up"));                                              // nothing ran

        rig.Compose.Config(Clean, "paper");
        var done = await rig.RunAsync<UpdateStack, UpdateInput, DeployStarted>(new("paper"), Via.Token);
        Assert.True(done.Ok, done.Error?.Code);
        var calls = rig.Compose.Calls();
        var pull = Assert.Single(calls, c => c.Contains("pull"));
        Assert.Equal(["compose", "-p", "paper", "-f", dir + "/compose.yaml", "--project-directory", dir, "pull"], pull);
        Assert.Single(calls, c => c.Contains("up") && c.Contains("--project-directory"));
        Assert.Equal("ok", await rig.HistoryAsync("stack.update"));                                                                       // the refused call wrote no line, the update did
    }

    [Fact]
    public async Task A_project_out_of_reach_is_pulled_and_taken_down_by_the_engine_and_never_updated()
    {
        await using var rig = await StartAsync();
        rig.Project("faraway", inReach: false);

        var update = await rig.RunAsync<UpdateStackByPerson, StackCallInput, DeployStarted>(new("faraway"), Via.Browser);
        Assert.Equal("file_unreachable", update.Error!.Code);
        Assert.Empty(rig.Compose.Calls());

        var pulled = await rig.RunAsync<PullStackByPerson, StackCallInput, StackDone>(new("faraway"), Via.Browser);
        Assert.Equal(("pull", "engine_only", 1), (pulled.Value!.Verb, pulled.Value.Reach, pulled.Value.Count));
        Assert.Contains(rig.Engine.Writes(), w => w.Contains("/images/create"));
        Assert.Empty(rig.Compose.Calls());

        var down = await rig.RunAsync<DownStackByPerson, StackCallInput, StackDone>(new("faraway"), Via.Browser);                                  // a down asks nothing (decision 165)
        Assert.True(down.Ok, down.Error?.Code);
        Assert.False(rig.Engine.HasContainer("faraway-web-1"));                                                                           // stopped, then removed
        Assert.Equal("ok,ok", await rig.HistoryAsync("stack.pull") + "," + await rig.HistoryAsync("stack.down"));
    }

    [Fact]
    public async Task The_core_is_taken_down_by_a_person_at_once_the_app_itself_is_never_taken_down_and_a_tool_or_an_unknown_name_gets_nothing()
    {
        await using var rig = await StartAsync();
        Assert.Equal("self_stop", (await rig.RunAsync<DownStackByPerson, StackCallInput, StackDone>(new("docker-app", Confirmed: true), Via.Browser)).Error!.Code);
        Assert.Equal("self_update_by_core_program", (await rig.RunAsync<UpdateStackByPerson, StackCallInput, DeployStarted>(new("docker-app", Confirmed: true), Via.Browser)).Error!.Code);
        Assert.Equal("protected", (await rig.RunAsync<DownStackByPerson, StackCallInput, StackDone>(new("caddy", Confirmed: true), Via.Token)).Error!.Code);      // a yes of a tool is none
        Assert.Equal("protected", (await rig.RunAsync<UpdateStack, UpdateInput, DeployStarted>(new("caddy"), Via.Token)).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.RunAsync<PullStackByPerson, StackCallInput, StackDone>(new("nothing-here"), Via.Browser)).Error!.Kind);
        Assert.True(rig.Engine.HasContainer("caddy-caddy-1") && rig.Engine.HasContainer("docker-app-app-1"));
        Assert.Empty(rig.Engine.Writes());
        var core = await rig.RunAsync<DownStackByPerson, StackCallInput, StackDone>(new("caddy"), Via.Browser);                               // a person's click goes
        Assert.True(core.Ok, core.Error?.Code);
        Assert.False(rig.Engine.HasContainer("caddy-caddy-1"));
    }

    [Fact]
    public async Task A_kept_stack_without_containers_is_forgotten_by_a_click_and_never_while_a_container_is_left_or_for_the_app_itself()
    {
        await using var rig = await StartAsync();
        await rig.SeedKeptAsync("ghost");                                                               // kept, and nothing of it runs
        await rig.SeedKeptAsync("demo");                                                                // kept, and its containers are there
        await rig.SeedKeptAsync("docker-app");

        Assert.Equal("has_containers", (await rig.RunAsync<ForgetStackByPerson, StackCallInput, StackDone>(new("demo", Confirmed: true), Via.Browser)).Error!.Code);
        Assert.Equal("self_stop", (await rig.RunAsync<ForgetStackByPerson, StackCallInput, StackDone>(new("docker-app", Confirmed: true), Via.Browser)).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.RunAsync<ForgetStackByPerson, StackCallInput, StackDone>(new("paper", Confirmed: true), Via.Browser)).Error!.Kind);   // not kept
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stacks"));

        var done = await rig.RunAsync<ForgetStackByPerson, StackCallInput, StackDone>(new("ghost", Confirmed: true), Via.Browser);
        Assert.True(done.Ok, done.Error?.Code);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks where name = 'ghost'"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stack_versions v where not exists (select 1 from stacks s where s.id = v.stack_id)"));
        Assert.Equal("ok", await rig.HistoryAsync("stack.forget"));                                       // the line stays
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stacks"));
    }

    [Fact]
    public async Task The_tools_down_stack_and_forget_stack_act_without_a_question_and_leave_the_core_and_the_app_itself_alone()
    {
        await using var rig = await StartAsync();
        rig.Project("faraway", inReach: false);
        await rig.SeedKeptAsync("ghost");
        await rig.SeedKeptAsync("demo");
        await rig.SeedKeptAsync("docker-app");

        // down: a stack that is not the core's goes down at once (volumes stay), the core and the app itself are protected
        var down = await rig.RunAsync<DownStack, StackInput, StackDone>(new("faraway"), Via.Token);
        Assert.True(down.Ok, down.Error?.Code);
        Assert.False(rig.Engine.HasContainer("faraway-web-1"));
        Assert.Equal("ok", await rig.HistoryAsync("stack.down"));
        Assert.Equal("protected", (await rig.RunAsync<DownStack, StackInput, StackDone>(new("caddy"), Via.Token)).Error!.Code);
        Assert.Equal("protected", (await rig.RunAsync<DownStack, StackInput, StackDone>(new("docker-app"), Via.Token)).Error!.Code);
        Assert.True(rig.Engine.HasContainer("caddy-caddy-1") && rig.Engine.HasContainer("docker-app-app-1"));

        // forget: no question for a kept stack with no container, refused while a container is left, for the core and the app itself
        Assert.Equal("has_containers", (await rig.RunAsync<ForgetStack, StackInput, StackDone>(new("demo"), Via.Token)).Error!.Code);
        Assert.Equal("protected", (await rig.RunAsync<ForgetStack, StackInput, StackDone>(new("docker-app"), Via.Token)).Error!.Code);
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stacks"));
        var done = await rig.RunAsync<ForgetStack, StackInput, StackDone>(new("ghost"), Via.Token);
        Assert.True(done.Ok, done.Error?.Code);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks where name = 'ghost'"));
        Assert.Equal("ok", await rig.HistoryAsync("stack.forget"));
    }

    [Fact]
    public async Task A_kept_stack_with_no_container_left_has_its_forget_button_and_a_row_and_one_with_containers_has_none_of_it()
    {
        await using var rig = await StartAsync();
        await rig.SeedKeptAsync("ghost");                                                               // kept, nothing of it runs
        await rig.SeedKeptAsync("demo");                                                                // kept, its containers are there
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        async Task<(HttpStatusCode Code, string Html)> Get(string url)
        {
            var r = await rig.Kit.Client.SendAsync(rig.Kit.Get(url, rig.Owner), TestContext.Current.CancellationToken);
            return (r.StatusCode, await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var (code, page) = await Get("/stacks/ghost");
        Assert.Equal(HttpStatusCode.OK, code);
        Assert.Contains("action=\"/stacks/ghost\"", page);
        Assert.Contains("value=\"forget\"", page);                                                      // the button posts at once
        Assert.DoesNotContain("/confirm/forget", (await Get("/stacks/demo")).Html);                       // containers are there: no Forget
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/stacks/ghost/confirm/forget")).Code);          // no question page

        var post = await rig.Kit.Client.SendAsync(rig.Kit.Post("/stacks/ghost", rig.Owner, ("do", "forget")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, post.StatusCode);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks where name = 'ghost'"));
        Assert.Equal("ok", await rig.HistoryAsync("stack.forget"));
    }
}
