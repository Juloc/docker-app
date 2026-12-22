using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Stacks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>A stand-in for the proxy check: what <see cref="Answer"/> says, asked every time.</summary>
internal sealed class FakeProbe() : HealthProbe(new ConfigurationBuilder().Build())
{
    public Func<bool> Answer { get; set; } = () => true;

    public int Asked;

    public override Task<bool> OkAsync(DeployHealth health, CancellationToken ct) { Interlocked.Increment(ref Asked); return Task.FromResult(Answer()); }
}

/// <summary>
/// The deploy tools on a started app with a stand-in <c>docker compose</c> and Docker engine, and the app's own tables (decision 66): the stack's files are written from the version in the table, the Compose file is checked before anything runs,
/// the protected names and the docker app itself are refused before Compose is asked, the guard takes a bad update back, the limits hold, the lines of the history carry image references and nothing else. Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class DeployTests
{
    private const string Health = "{\"demo\":{\"host\":\"app.example.com\",\"path\":\"/health\"}}";
    private const string Old = "registry.example.com/demo/web:1.0", New = "registry.example.com/demo/web:2.0";
    private const string ComposeOld = "services:\n  web:\n    image: " + Old + "\n  db:\n    image: postgres:18\n";
    private const string ComposeNew = "services:\n  web:\n    image: " + New + "\n  db:\n    image: postgres:18\n";
    private const string EnvNew = "DB_PASSWORD=TOPSECRET\n";

    /// <summary>The compose file as Compose renders it for each version: the new one changes the image of the web service.</summary>
    private static string Rendered(string web, string extra = "") => "{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + web + "\"" + extra + "},\"db\":{\"image\":\"postgres:18\"}}}";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit;
        public required FakeEngine Engine;
        public required FakeCompose Compose;
        public required FakeProbe Probe;
        public required string Data;
        public required string Owner;
        public Action OpenGuard = () => { };
        public DeployDesk Desk => Kit.App.Services.GetRequiredService<DeployDesk>();
        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            try { Directory.Delete(Data, true); } catch (IOException) { }
        }

        public async Task<Result<TOut>> CallAsync<TService, TIn, TOut>(TIn input) where TService : Service<TIn, TOut>
        {
            await using var scope = Kit.App.Services.CreateAsyncScope();
            var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
            request.Enter();
            await request.ResolveCallerAsync(Owner, TestContext.Current.CancellationToken);
            return await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
        }

        /// <summary>A stack "demo" (the project of the stand-in engine) with two versions; <paramref name="current"/> is the one that runs.</summary>
        public async Task<StackRow> SeedAsync(string name = "demo", string kind = "family", int? current = 1, int versions = 2)
        {
            var store = Kit.App.Services.GetRequiredService<StackStore>();
            await using var tx = await SqlTx.BeginAsync(Db, TestContext.Current.CancellationToken);
            var id = await store.CreateAsync(tx, new NewStack(name, kind), default);
            await store.AddVersionAsync(tx, id, new NewVersion(ComposeOld, "", "first", "adopt", "test"), default);
            if (versions > 1) await store.AddVersionAsync(tx, id, new NewVersion(ComposeNew, EnvNew, "the new image", "person", "Test Owner"), default);
            if (current is { } c) for (var v = 1; v <= c; v++) await store.SetCurrentAsync(tx, id, v, default);                  // the versions up to the current one have run
            var row = (await store.FindAsync(tx, name, default))!;
            await tx.CommitAsync(default);
            return row;
        }

        public async Task<string> ScalarAsync(string sql, params object[] args) => (await Db.ScalarAsync<object>(sql, default, args))?.ToString() ?? "";

        /// <summary>Waits until the job of a started deploy has ended and gives its status (a deploy answers when it is accepted, the work runs on as a job).</summary>
        public async Task<DeployState> DoneAsync(Result<DeployStarted> started)
        {
            Assert.True(started.Error is null, started.Error?.Code);
            await FinishedAsync(started.Value!.Job);
            return (await CallAsync<DeployStatus, JobInput, DeployState>(new(started.Value.Job))).Value!;
        }

        /// <summary>Waits until a guard job has ended and says how.</summary>
        public async Task<string> FinishedAsync(string job)
        {
            for (var i = 0; i < 400; i++)
            {
                var status = await CallAsync<DeployStatus, JobInput, DeployState>(new(job));
                if (status.Value!.State != "running") return status.Value.State;
                await Task.Delay(25, TestContext.Current.CancellationToken);
            }
            throw new TimeoutException("the guard did not end");
        }
    }

    private static async Task<Rig> StartAsync(string health = "{}", string? protectedNames = "julos,caddy", string? cli = null, GuardTiming? timing = null, string? backup = null, Action<WebApplicationBuilder>? extra = null)
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var probe = new FakeProbe();
        var data = Directory.CreateTempSubdirectory("deploydata").FullName;
        var healthFile = Path.Combine(data, "health.json");
        File.WriteAllText(healthFile, health);
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = cli ?? compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_HEALTH"] = healthFile;
            b.Configuration["BASE_DATA"] = data;
            if (protectedNames is not null) b.Configuration["DOCKER_PROTECTED"] = protectedNames;
            b.Services.AddSingleton(timing ?? new GuardTiming(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(20), 2, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20), 0));
            b.Services.AddSingleton<HealthProbe>(probe);
            if (backup is not null) { b.Configuration["DOCKER_BACKUP_DIR"] = backup; b.Configuration["DOCKER_BACKUP_HOST_DIR"] = backup; b.Configuration["DOCKER_POINTS"] = "on"; }
            extra?.Invoke(b);
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        return new Rig { Kit = kit, Engine = engine, Compose = compose, Probe = probe, Data = data, Owner = owner.Token };
    }

    [Fact]
    public void The_health_file_is_read_strictly_and_a_wrong_row_empties_the_whole_file()
    {
        Assert.Equal("app.example.com", HealthFile.Parse(System.Text.Encoding.UTF8.GetBytes(Health))["demo"].Host);
        foreach (var bad in new[] { "[]", "{\"web\":{\"host\":\"a b\",\"path\":\"/\"}}", "{\"web\":{\"host\":\"a.example.com\",\"path\":\"/h?x=1\"}}", "{\"web\":{\"host\":\"a.example.com\",\"path\":\"/\",\"header\":\"x\"}}",
                                    "{\"web\":{\"host\":\"a.example.com\"}}", "{\"web\":{\"host\":\"a.example.com\",\"path\":\"/\"},\"web\":{\"host\":\"b.example.com\",\"path\":\"/\"}}", "{\"Web\":{\"host\":\"a.example.com\",\"path\":\"/\"}}", "not json" })
            Assert.Empty(HealthFile.Parse(System.Text.Encoding.UTF8.GetBytes(bad)));
    }

    [Fact]
    public async Task A_protected_stack_or_container_is_refused_before_compose_or_docker_is_asked()
    {
        await using var rig = await StartAsync();
        rig.Engine.Clear();
        Assert.Equal("protected", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("julos"))).Error!.Code);
        Assert.Equal("protected", (await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("caddy"))).Error!.Code);
        Assert.Equal("back_needs_person", (await rig.CallAsync<RollbackStack, StackInput, DeployStarted>(new("julos"))).Error!.Code);
        Assert.Equal("protected", (await rig.CallAsync<PlanStackUpdate, UpdateInput, StackPlan>(new("julos"))).Error!.Code);
        Assert.Equal("protected", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("docker-app"))).Error!.Code);        // the app itself is never a tool's
        Assert.Equal("protected", (await rig.CallAsync<StopContainer, ContainerInput, ActionId>(new("julos"))).Error!.Code);
        Assert.Empty(rig.Compose.Commands());
        Assert.Empty(rig.Engine.Writes());
        Assert.Empty(await rig.Kit.AuditAsync("deploy."));
    }

    [Fact]
    public async Task The_docker_app_cannot_replace_itself_even_by_a_click_and_a_core_stack_takes_the_guarded_update_by_a_tool_or_a_click_and_nothing_else_by_a_tool()
    {
        await using var rig = await StartAsync(Health);
        var actor = new Actor("person", "Test Owner", null);
        Assert.Equal("self_update_by_core_program", (await rig.Desk.UpdateAsync(actor, null, "docker-app", null, true, default)).Error!.Code);
        Assert.Equal("self_update_by_core_program", (await rig.Desk.GuardedAsync(actor, null, "docker-app", null, true, default)).Error!.Code);
        Assert.Equal("self_update_by_core_program", (await rig.Desk.RollbackAsync(actor, null, "docker-app", true, default)).Error!.Code);
        await rig.SeedAsync("demo", "core");                                                                                              // a core stack by its kind in the table, not on the list of names
        Assert.Null(rig.Desk.Refuse("demo", false, true, "core", updating: true));                                                          // a tool may update a core stack, with the guard
        Assert.Equal("protected", rig.Desk.Refuse("demo", false, true, "core")!.Code);                                                      // any other change of it is a person's
        Assert.Equal("no_health", rig.Desk.Refuse("demo", false, false, "core", updating: true)!.Code);                                      // never without the guard
        File.WriteAllText(Path.Combine(rig.Data, "health.json"), "{}");
        Assert.Equal("no_health", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo"))).Error!.Code);
        Assert.Equal("no_health", (await rig.Desk.UpdateAsync(actor, null, "demo", null, true, default)).Error!.Code);
        Assert.Empty(rig.Compose.Commands());
    }

    [Fact]
    public async Task A_core_stack_goes_only_forward_by_a_tool_and_a_person_may_go_back_and_a_stack_that_is_not_core_is_as_before()
    {
        await using var rig = await StartAsync(Health);
        var person = new Actor("person", "Test Owner", null);
        await rig.SeedAsync("demo", "core", current: 2);                                                                                  // version 2 runs
        rig.Compose.Config(Rendered(Old));
        // a tool: back to version 1 or to the one before is refused, and nothing runs
        Assert.Equal("back_needs_person", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 1))).Error!.Code);
        Assert.Equal("back_needs_person", (await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 1))).Error!.Code);
        Assert.Equal("back_needs_person", (await rig.CallAsync<RollbackStack, StackInput, DeployStarted>(new("demo"))).Error!.Code);
        Assert.Equal("back_needs_person", (await rig.Desk.RestoreAsync(person, null, "demo", 1, false, default)).Error!.Code);
        Assert.DoesNotContain("up", rig.Compose.Commands());
        // the same version (fetch again) is not a step back
        Assert.NotEqual("back_needs_person", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2))).Error?.Code);
        // the dangerous tool is the way: it is not refused for that reason (the hub asks the owner before it is called)
        Assert.NotEqual("back_needs_person", (await rig.CallAsync<StepBackCoreStack, RestoreInput, DeployStarted>(new("demo", 1))).Error?.Code);
        // a person on the page may go back
        Assert.NotEqual("back_needs_person", (await rig.Desk.UpdateAsync(person, null, "demo", 1, true, default)).Error?.Code);
        await rig.SeedAsync("other-core", "core", current: 1);
        // forward works: a higher version is not refused for being a step back
        Assert.NotEqual("back_needs_person", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("other-core", 2))).Error?.Code);
        // a stack that is not core: a tool goes back as before
        await rig.SeedAsync("plain", "family", current: 2);
        Assert.NotEqual("back_needs_person", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("plain", 1))).Error?.Code);
        Assert.NotEqual("back_needs_person", (await rig.CallAsync<RollbackStack, StackInput, DeployStarted>(new("plain"))).Error?.Code);
    }

    [Fact]
    public async Task Names_that_are_no_names_and_versions_that_are_no_versions_never_get_to_compose()
    {
        await using var rig = await StartAsync();
        foreach (var stack in new[] { "../etc", "A", "a b", "", "-x", new string('a', 64) })
            Assert.Equal("invalid", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new(stack))).Error!.Code);
        Assert.Equal("invalid", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("web", 0))).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("nothing-here"))).Error!.Kind);
        Assert.Empty(rig.Compose.Commands());
    }

    [Fact]
    public async Task A_stack_with_a_health_row_takes_the_guard_by_itself_and_the_guarded_way_back_needs_the_row()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Old));
        Assert.Equal("nothing_to_do", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2))).Error!.Code);        // the guard's own check: update_stack took the guard
        await rig.SeedAsync("other");
        Assert.Equal("no_health", (await rig.CallAsync<RollbackStack, StackInput, DeployStarted>(new("other"))).Error!.Code);
        Assert.DoesNotContain("pull", rig.Compose.Commands());
        Assert.DoesNotContain("up", rig.Compose.Commands());
    }

    [Fact]
    public async Task A_plain_update_writes_the_version_runs_compose_keeps_the_version_and_leaves_lines_of_image_references_only()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var result = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.True(result.Error is null, result.Error?.Code);
        Assert.Equal(2, result.Value!.Version);
        Assert.Equal(Old, result.Value.Changes.Single().Old);
        Assert.Equal(New, result.Value.Changes.Single().New);
        var done = await rig.DoneAsync(result);                                                                      // the call answered when the deploy was accepted; the job does the rest
        Assert.Equal(("ok", null), (done.State, done.Code));
        Assert.Equal(["done", "done", "done"], done.Steps.Select(x => x.State));
        Assert.Equal(["pull", "up", "wait"], done.Steps.Select(x => x.Step));
        Assert.Equal(["config", "pull", "up"], rig.Compose.Commands());
        // the files the compose calls read are the version's: the file, and its settings
        Assert.Equal(ComposeNew, rig.Compose.SeenCompose(2));
        Assert.Equal(EnvNew, rig.Compose.SeenEnv(3));
        Assert.Equal("compose -p demo -f " + Path.Combine(rig.Data, "stacks", "demo", "compose.yml") + " --env-file " + Path.Combine(rig.Data, "stacks", "demo", ".env") + " pull", string.Join(' ', rig.Compose.Calls()[1]));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(rig.Data, "stacks", "demo", ".env")));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(rig.Data, "stacks", "demo", "compose.yml")));
        }
        Assert.Empty(Directory.GetDirectories(Path.Combine(rig.Data, "stacks", "demo")));                               // the scratch folder of the check is gone
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("stack.update|demo|ok", await rig.ScalarAsync("select action || '|' || stack || '|' || result from history"));
        Assert.Equal("person|Test Owner", await rig.ScalarAsync("select who_kind || '|' || who_id from history"));
        var lines = await rig.Kit.AuditAsync("deploy.");
        Assert.Equal(["deploy.start", "deploy.ok"], lines.Select(l => l.Event));
        Assert.Contains(Old + " -> " + New, lines[1].Detail);
        Assert.DoesNotContain("TOPSECRET", string.Join(" ", lines.Select(l => l.Detail)) + JsonSerializer.Serialize(result.Value) + await rig.ScalarAsync("select string_agg(result || coalesce(target, ''), ' ') from history"));
    }

    [Fact]
    public async Task A_plain_update_that_does_not_come_up_in_time_says_so_and_still_keeps_the_version()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));                                                                            // up changes nothing in the engine: the web service never runs the new image
        var done = await rig.DoneAsync(await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2)));
        Assert.Equal(("failed", "not_running"), (done.State, done.Code));
        Assert.Equal("failed", done.Steps.Single(x => x.Step == "wait").State);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));       // `up` worked, so this is what runs now
        Assert.Equal("failed:not_running", await rig.ScalarAsync("select result from history"));
        Assert.Equal(["deploy.start", "deploy.failed"], (await rig.Kit.AuditAsync("deploy.")).Select(l => l.Event));
    }

    [Fact]
    public async Task A_compose_file_that_breaks_a_rule_is_refused_before_pull_and_up_and_the_message_holds_safe_words_only()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config("{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"x:1\",\"privileged\":true},\"<script>\":{\"image\":\"x:1\",\"network_mode\":\"host\"}}}");
        var refused = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("unsafe_compose", refused.Error!.Code);
        Assert.Contains("web:privileged", refused.Error.Message);
        Assert.Contains("script:network_mode_host", refused.Error.Message);
        Assert.DoesNotContain("<script>", refused.Error.Message);
        Assert.Equal(["config"], rig.Compose.Commands());
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal(["deploy.start", "deploy.failed"], (await rig.Kit.AuditAsync("deploy.")).Select(l => l.Event));
        Assert.False(File.Exists(Path.Combine(rig.Data, "stacks", "demo", "compose.yml")));                          // a refused file is never laid down as the stack's own
    }

    [Fact]
    public async Task The_words_of_the_file_as_written_are_checked_too_and_a_file_that_compose_cannot_read_is_said_so()
    {
        await using var rig = await StartAsync();
        var row = await rig.SeedAsync();
        var store = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default))
        {
            await store.AddVersionAsync(tx, row.Id, new NewVersion("services:\n  web:\n    image: x:1\n    extends: other\n", "", "", "person", "t"), default);
            await tx.CommitAsync(default);
        }
        var refused = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 3));
        Assert.Equal("unsafe_compose", refused.Error!.Code);
        Assert.Contains("file:source", refused.Error.Message);
        Assert.Empty(rig.Compose.Commands());                                                                         // the first look is the text itself
        rig.Compose.Fail("config");
        Assert.Equal("compose_unreadable", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2))).Error!.Code);
    }

    [Fact]
    public async Task A_failed_compose_step_is_a_code_and_a_line_and_a_missing_program_is_said_so()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Fail("pull");
        var failed = await rig.DoneAsync(await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2)));
        Assert.Equal(("failed", "tool_failed", "failed"), (failed.State, failed.Code, failed.Steps.Single(x => x.Step == "pull").State));
        Assert.Equal(["config", "pull"], rig.Compose.Commands());
        Assert.Equal("failed:tool_failed", await rig.ScalarAsync("select result from history"));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        await using var none = await StartAsync(cli: "/nonexistent/docker");
        await none.SeedAsync();
        Assert.Equal("compose_unavailable", (await none.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2))).Error!.Code);          // refused at once: the check cannot run
    }

    [Fact]
    public async Task A_plan_shows_the_image_changes_only_and_changes_nothing()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        var plan = await rig.CallAsync<PlanStackUpdate, UpdateInput, StackPlan>(new("demo", 2));
        Assert.True(plan.Error is null, plan.Error?.Code);
        Assert.Equal(2, plan.Value!.Version);
        Assert.True(plan.Value.Baseline);
        var change = Assert.Single(plan.Value.Changes);
        Assert.Equal(("web", Old, New), (change.Service, change.Old, change.New));
        Assert.Equal(["config"], rig.Compose.Commands());
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Empty(await rig.Kit.AuditAsync("deploy."));
        Assert.DoesNotContain("TOPSECRET", JsonSerializer.Serialize(plan.Value));
    }

    [Fact]
    public async Task A_guarded_update_that_stays_good_makes_the_version_current_and_records_the_fingerprints_it_left()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.True(result.Error is null, result.Error?.Code);
        Assert.True(result.Value!.Guarded);
        Assert.Equal(32, result.Value.Job.Length);
        Assert.Equal("ok", await rig.FinishedAsync(result.Value.Job));
        Assert.Equal(["config", "pull", "up"], rig.Compose.Commands());
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Contains("sha256:", await rig.ScalarAsync("select digests::text from stack_versions sv join stacks s on s.id = sv.stack_id where s.name = 'demo' and sv.version = 1"));
        Assert.Equal("ok", await rig.ScalarAsync("select result from history"));
        Assert.Equal(["deploy.start", "deploy.accepted", "deploy.ok"], (await rig.Kit.AuditAsync("deploy.")).Select(l => l.Event));
        Assert.True(rig.Probe.Asked >= 2);
    }

    [Fact]
    public async Task A_guarded_update_that_is_not_good_is_taken_back_to_the_old_files_and_the_next_one_waits_ten_minutes()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Compose.Effect("up", 2, ("demo-web-1", Old));                                                           // the way back makes the old container again
        rig.Probe.Answer = () => rig.Engine.ImageNow("demo-web-1") == Old;                                           // the proxy answers only while the old version runs
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.True(result.Error is null, result.Error?.Code);
        Assert.Equal("rolled_back", await rig.FinishedAsync(result.Value!.Job));
        Assert.Equal(["config", "pull", "up", "up", "up"], rig.Compose.Commands());
        Assert.Equal("up -d --force-recreate --no-deps web", rig.Compose.Rest(3));                                  // only web differs: db is not made again
        Assert.Equal("up -d", rig.Compose.Rest(4));
        Assert.Equal(ComposeOld, rig.Compose.SeenCompose(4));                                                       // the previous version's file, laid down again
        Assert.Equal("", rig.Compose.SeenEnv(4));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("rolled_back", await rig.ScalarAsync("select result from history"));
        // the owner is told once, with the stack's name and the outcome, never a line of a log or a setting
        Assert.Equal("update_failed|/stacks/demo|update_failed:demo|admin", await rig.ScalarAsync("select string_agg(kind || '|' || href || '|' || dedupe || '|' || audience_role, ',') from hub_messages"));
        Assert.Equal("Das Update von demo ist fehlgeschlagen. Die alte Version läuft wieder.", await rig.ScalarAsync("select body from hub_messages"));
        Assert.Equal(["deploy.start", "deploy.accepted", "deploy.rolled_back"], (await rig.Kit.AuditAsync("deploy.")).Select(l => l.Event));
        var again = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal(ErrorKind.TooMany, again.Error!.Kind);
        Assert.InRange(again.Error.RetryAfter, 500, 600);
    }

    [Fact]
    public async Task When_the_old_version_does_not_come_back_either_it_says_so()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Probe.Answer = () => false;
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("rollback_failed", await rig.FinishedAsync(result.Value!.Job));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("rollback_failed", await rig.ScalarAsync("select result from history"));
        Assert.Contains("deploy.rollback_failed", (await rig.Kit.AuditAsync("deploy.")).Select(l => l.Event));
    }

    [Fact]
    public async Task A_guarded_update_is_refused_without_a_version_that_runs_for_no_change_and_for_an_unpinned_image()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync("fresh", current: null);
        File.WriteAllText(Path.Combine(rig.Data, "health.json"), "{\"demo\":{\"host\":\"app.example.com\",\"path\":\"/health\"},\"fresh\":{\"host\":\"b.example.com\",\"path\":\"/\"}}");
        Assert.Equal("no_baseline", (await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("fresh"))).Error!.Code);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Old));
        Assert.Equal("nothing_to_do", (await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2))).Error!.Code);
        rig.Compose.Config(Rendered("registry.example.com/demo/web:latest"));
        Assert.Equal("unpinned", (await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2))).Error!.Code);
        rig.Compose.Config(Rendered(New));
        Assert.DoesNotContain("pull", rig.Compose.Commands());
        Assert.DoesNotContain("up", rig.Compose.Commands());
    }

    [Fact]
    public async Task The_way_back_runs_the_version_before_the_current_one_under_a_guard_and_needs_one_to_go_to()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync(current: 2);
        rig.Engine.SetImage("demo-web-1", New);                                                                       // version 2 runs
        rig.Compose.Config(Rendered(Old));
        rig.Compose.Effect("up", 1, ("demo-web-1", Old));
        var result = await rig.CallAsync<RollbackStack, StackInput, DeployStarted>(new("demo"));
        Assert.True(result.Error is null, result.Error?.Code);
        Assert.Equal(1, result.Value!.Version);
        Assert.Equal("ok", await rig.FinishedAsync(result.Value.Job));
        Assert.Equal(["config", "pull", "up", "up"], rig.Compose.Commands());
        Assert.Equal("up -d --force-recreate --no-deps web", rig.Compose.Rest(2));                                  // the way back: only web differs, db keeps running
        Assert.Equal("up -d", rig.Compose.Rest(3));
        Assert.Equal(ComposeOld, rig.Compose.SeenCompose(2));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("stack.rollback|ok", await rig.ScalarAsync("select action || '|' || result from history"));
        await rig.SeedAsync("single", current: 1, versions: 1);
        File.WriteAllText(Path.Combine(rig.Data, "health.json"), "{\"single\":{\"host\":\"app.example.com\",\"path\":\"/\"}}");
        Assert.Equal("no_previous", (await rig.CallAsync<RollbackStack, StackInput, DeployStarted>(new("single"))).Error!.Code);
    }

    private const string HealthTwo = "{\"demo\":{\"host\":\"app.example.com\",\"path\":\"/health\"},\"other\":{\"host\":\"b.example.com\",\"path\":\"/\"}}";
    private static readonly Actor Person = new("person", "Test Owner", null);

    /// <summary>A guarded update of "demo" that keeps watching until <see cref="FakeProbe.Answer"/> says yes: the window in which a guard is running.</summary>
    private static async Task<string> WatchedAsync(Rig rig)
    {
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var open = false;
        rig.Probe.Answer = () => Volatile.Read(ref open);
        rig.OpenGuard = () => Volatile.Write(ref open, true);
        var started = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.True(started.Error is null, started.Error?.Code);
        return started.Value!.Job;
    }

    [Fact]
    public async Task A_persons_edit_of_a_stack_that_is_not_healthy_rolls_out_without_the_guard_and_a_tool_update_of_it_keeps_the_guard()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Engine.Health = "unhealthy";
        var tool = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));                                     // a tool: no refusal, and the guard stays on
        Assert.True(tool.Error is null, tool.Error?.Code);
        Assert.True(tool.Value!.Guarded);
        await rig.FinishedAsync(tool.Value.Job);
        var saved = await rig.Desk.SaveAsync(Person, null, "demo", ComposeNew, null, "fix it", 1, true, "stack.edit", default);        // a person's click: the version is rolled out
        Assert.True(saved.Error is null, saved.Error?.Code);
        var rolled = await rig.DoneAsync(saved.Value!.Deploy is { } started ? started : throw new Xunit.Sdk.XunitException("no job"));
        Assert.Equal(("failed", "not_running"), (rolled.State, rolled.Code));                                       // the stack is unhealthy, so the wait does not see it good; the version runs all the same
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Contains("up", rig.Compose.Commands());
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from history where action = 'stack.update_guarded' and target = 'version 3'"));
    }

    [Fact]
    public async Task While_a_guard_watches_a_stack_it_is_not_taken_down_pulled_or_edited()
    {
        await using var rig = await StartAsync(Health);
        var job = await WatchedAsync(rig);
        Assert.Equal("deploy_busy", (await rig.Desk.DownAsync(Person, null, "demo", true, true, default)).Error!.Code);
        Assert.Equal("deploy_busy", (await rig.Desk.PullAsync(Person, null, "demo", true, default)).Error!.Code);
        var saved = await rig.Desk.SaveAsync(Person, null, "demo", ComposeNew + "# again\n", null, "second", 1, true, "stack.edit", default);
        Assert.Equal("deploy_busy", saved.Error!.Code);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));                                                         // nothing saved that could never run
        rig.OpenGuard();
        Assert.Equal("ok", await rig.FinishedAsync(job));
        Assert.DoesNotContain("down", rig.Compose.Commands());
    }

    [Fact]
    public async Task A_refused_deploy_does_not_use_up_the_hours_budget()
    {
        await using var rig = await StartAsync(HealthTwo);
        var job = await WatchedAsync(rig);
        await rig.SeedAsync("other");
        for (var i = 0; i < 40; i++) Assert.Equal("deploy_busy", (await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2))).Error!.Code);
        rig.OpenGuard();
        Assert.Equal("ok", await rig.FinishedAsync(job));
        await rig.SeedAsync("plain");
        var plain = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("plain", 2));
        Assert.NotEqual(ErrorKind.TooMany, plain.Error?.Kind);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from history where stack = 'plain'"));                                      // it started
    }

    [Fact]
    public async Task When_up_fails_in_a_guarded_update_the_old_version_is_made_again_and_the_line_says_so()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.FailOnce("up");
        var done = await rig.DoneAsync(await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2)));
        Assert.Equal(("failed", "rolled_back"), (done.State, done.Code));
        Assert.Equal(["config", "pull", "up", "up", "up"], rig.Compose.Commands());                                                             // the failed up, then the way back's two
        Assert.Equal("up -d --force-recreate --no-deps web", rig.Compose.Rest(3));
        Assert.Equal(ComposeOld, rig.Compose.SeenCompose(4));                                                                                   // the old file is back on disk and in use
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("rolled_back", await rig.ScalarAsync("select result from history"));
    }

    [Fact]
    public async Task The_way_back_goes_to_a_version_that_ran_not_to_one_that_was_only_saved()
    {
        await using var rig = await StartAsync(Health);
        var stack = await rig.SeedAsync(current: 1);                                                                                             // version 1 ran, version 2 was saved and never ran
        var store = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(rig.Db, TestContext.Current.CancellationToken))
        {
            await store.AddVersionAsync(tx, stack.Id, new NewVersion(ComposeNew, "", "third", "person", "Test Owner"), default);
            await store.SetCurrentAsync(tx, stack.Id, 3, default);
            await tx.CommitAsync(default);
        }
        await using var read = await SqlTx.BeginAsync(rig.Db, TestContext.Current.CancellationToken);
        Assert.Equal(1, await store.PreviousVersionAsync(read, stack.Id, 3, default));
        Assert.Null(await store.PreviousVersionAsync(read, stack.Id, 1, default));
    }

    [Fact]
    public async Task The_status_of_a_job_nobody_knows_is_not_found_and_the_last_job_is_the_default()
    {
        await using var rig = await StartAsync(Health);
        Assert.Equal(ErrorKind.NotFound, (await rig.CallAsync<DeployStatus, JobInput, DeployState>(new())).Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, (await rig.CallAsync<DeployStatus, JobInput, DeployState>(new(new string('a', 32)))).Error!.Kind);
        Assert.Equal("invalid", (await rig.CallAsync<DeployStatus, JobInput, DeployState>(new("nope"))).Error!.Code);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var started = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal(started.Value!.Job, (await rig.CallAsync<DeployStatus, JobInput, DeployState>(new())).Value!.Job);
        await rig.FinishedAsync(started.Value.Job);
    }

    [Fact]
    public async Task Thirty_updates_an_hour_and_not_more()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Old));                                                                            // nothing changes, so every call is at once good
        for (var i = 0; i < 30; i++) Assert.Equal("ok", (await rig.DoneAsync(await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo")))).State);
        Assert.Equal(ErrorKind.TooMany, (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo"))).Error!.Kind);
        Assert.Equal(30, rig.Compose.Commands().Count(c => c == "up"));                                              // the thirty-first was refused before anything ran
    }

    [Fact]
    public async Task The_list_of_stacks_is_limited_to_six_a_minute()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        var first = await rig.CallAsync<ListStacks, None, StackList>(new None());
        var row = Assert.Single(first.Value!.Stacks, s => s.Name == "demo");                                                        // the live projects of the machine are listed too (decision 101)
        Assert.Equal(("demo", "family", false, true, 1), (row.Name, row.Kind, row.Protected, row.HasHealth, row.Version));
        Assert.Equal(["caddy", "demo", "docker-app", "shop"], first.Value.Stacks.Select(s => s.Name));
        Assert.Equal([false, true, false, false], first.Value.Stacks.Select(s => s.Kept));
        for (var i = 1; i < 6; i++) Assert.Null((await rig.CallAsync<ListStacks, None, StackList>(new None())).Error);
        Assert.Equal(ErrorKind.TooMany, (await rig.CallAsync<ListStacks, None, StackList>(new None())).Error!.Kind);
        Assert.Empty(rig.Compose.Commands());
    }

    [Fact]
    public async Task A_deploy_answers_when_it_is_accepted_while_a_slow_pull_goes_on_as_a_job_that_deploy_status_follows()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Compose.Sleep("pull", 3);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.True(result.Error is null, result.Error?.Code);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2.5), "the call waited for the pull: " + clock.Elapsed);
        Assert.Equal(32, result.Value!.Job.Length);
        // the pull still runs: the job says so, and the version does not run yet
        var now = (await rig.CallAsync<DeployStatus, JobInput, DeployState>(new(result.Value.Job))).Value!;
        Assert.Equal("running", now.State);
        Assert.Equal("running", now.Steps.Single(x => x.Step == "pull").State);
        Assert.Equal("wait", now.Steps.Single(x => x.Step == "up").State);
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        var done = await rig.DoneAsync(result);
        Assert.Equal("ok", done.State);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("stack.update|demo|ok", await rig.ScalarAsync("select action || '|' || stack || '|' || result from history"));
    }

    [Fact]
    public async Task A_caller_that_cancels_its_request_does_not_stop_the_job()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Compose.Sleep("pull", 1);
        using var gone = new CancellationTokenSource();
        var result = await rig.Desk.UpdateAsync(Person, null, "demo", 2, false, gone.Token);
        gone.Cancel();                                                                                              // the tool client gave up
        Assert.Equal("ok", (await rig.DoneAsync(result)).State);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal(["config", "pull", "up"], rig.Compose.Commands());
    }

    [Fact]
    public async Task A_crash_in_the_job_ends_it_failed_with_a_line_in_the_history_and_frees_the_gate()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var blocked = Path.Combine(rig.Data, "stacks", "demo", "compose.yml");
        Directory.CreateDirectory(blocked);                                                                         // the file of the version cannot be written: the job's task throws
        var done = await rig.DoneAsync(await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2)));
        Assert.Equal(("failed", "error"), (done.State, done.Code));
        Assert.Equal("failed:error", await rig.ScalarAsync("select result from history"));
        Directory.Delete(blocked);
        var again = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2));                  // the gate is free: not deploy_busy
        Assert.True(again.Error is null, again.Error?.Code);
        Assert.Equal("ok", (await rig.DoneAsync(again)).State);
    }

    [Fact]
    public async Task Saving_the_same_text_twice_saves_one_version_and_rolls_out_the_one_that_has_not_run_or_says_nothing_changed()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Compose.FailOnce("pull");                                                                               // the first roll-out does not go: version 3 is saved and never runs
        var text = ComposeNew + "# retry\n";
        var first = await rig.Desk.SaveAsync(Person, null, "demo", text, null, "n", 1, true, "stack.edit", default);
        Assert.Equal((3, null), (first.Value!.Version, first.Value.Outcome));
        Assert.Equal("failed", (await rig.DoneAsync(first.Value.Deploy!)).State);
        // the retry (it still starts from version 1): nothing new is saved, version 3 is rolled out
        var second = await rig.Desk.SaveAsync(Person, null, "demo", text, null, "n", 1, true, "stack.edit", default);
        Assert.Equal((3, "existing_version"), (second.Value!.Version, second.Value.Outcome));
        Assert.Equal("ok", (await rig.DoneAsync(second.Value.Deploy!)).State);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stack_versions"));
        // now it runs: the same text again is nothing_changed, with no job and no compose call
        var calls = rig.Compose.Commands().Length;
        var third = await rig.Desk.SaveAsync(Person, null, "demo", text, null, "n", 1, true, "stack.edit", default);
        Assert.True(third.Error is null, third.Error?.Code);
        Assert.Equal((3, "nothing_changed", null), (third.Value!.Version, third.Value.Outcome, third.Value.Deploy));
        Assert.Null(third.Value.DeployError);
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal(calls + 1, rig.Compose.Commands().Length);                                                     // only the check's `config`
    }

    [Fact]
    public async Task One_deploy_of_a_stack_runs_at_a_time_different_stacks_run_together_and_a_fourth_is_busy()
    {
        await using var rig = await StartAsync();
        foreach (var name in new[] { "demo", "other", "third", "fourth" }) await rig.SeedAsync(name);
        rig.Compose.Config(Rendered(Old));
        rig.Compose.Sleep("pull", 2);
        var first = rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo"));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        var same = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo"));
        Assert.Equal(("deploy_busy", "Another deploy of this stack is running."), (same.Error!.Code, same.Error.Message));
        var second = rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("other"));                       // another stack: at the same time
        var third = rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("third"));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        var fourth = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("fourth"));
        Assert.Equal(("deploy_busy", "Three deploys are running."), (fourth.Error!.Code, fourth.Error.Message));
        Assert.True((await first).Error is null);
        Assert.True((await second).Error is null);
        Assert.True((await third).Error is null);
    }

    [Fact]
    public async Task The_log_tool_never_reads_a_protected_log_and_thirty_container_calls_an_hour_are_the_limit()
    {
        await using var rig = await StartAsync();
        rig.Engine.Clear();
        var logs = await rig.CallAsync<ContainerLogs, LogsInput, LogLines>(new("demo-web-1", 5));
        Assert.True(logs.Error is null, logs.Error?.Code);
        Assert.Equal("protected", (await rig.CallAsync<ContainerLogs, LogsInput, LogLines>(new("caddy-caddy-1", 5))).Error!.Code);       // "caddy" is on the list of DOCKER_PROTECTED
        Assert.Equal("protected", (await rig.CallAsync<ContainerLogs, LogsInput, LogLines>(new("docker-app-app-1", 5))).Error!.Code);   // and the app's own project protects itself
        Assert.Single(rig.Engine.Requests(), r => r.Contains("/logs"));                                                                  // only the log of "demo-web-1" was read
        Assert.Equal("invalid", (await rig.CallAsync<ContainerLogs, LogsInput, LogLines>(new("demo-web-1", 201))).Error!.Code);
        for (var i = 0; i < 30; i++) await rig.CallAsync<RestartContainer, ContainerInput, ActionId>(new("no-such-container"));          // counted whether or not the container exists
        Assert.Equal(ErrorKind.TooMany, (await rig.CallAsync<RestartContainer, ContainerInput, ActionId>(new("no-such-container"))).Error!.Kind);
    }
}
