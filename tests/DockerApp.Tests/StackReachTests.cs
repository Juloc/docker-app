using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Adopt;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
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
    public void The_kind_and_the_state_of_a_project_follow_fixed_rules()
    {
        var listed = new HashSet<string> { "extra" };
        Assert.Equal(["core", "core", "family", "foreign"], new[] { StackReach.KindOf("caddy", listed, false), StackReach.KindOf("extra", listed, false), StackReach.KindOf("mine", listed, true), StackReach.KindOf("paper", listed, false) });
        Assert.Equal(["absent", "running", "stopped", "partial"], new[] { StackReach.StateOf(0, 0), StackReach.StateOf(2, 2), StackReach.StateOf(0, 2), StackReach.StateOf(1, 2) });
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
            return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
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
}
