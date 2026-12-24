using Base.Core;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Docker;
using DockerApp.Registry;
using DockerApp.Stacks;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// One stack's update (slice 6, decision 74) from the check to the way back, against a fake registry, the stand-in engine and the stand-in Compose: an update that is good, a plain one that does not come up and is taken back, what the window may take and what it
/// may not, and the mark that a failed target is not tried again by the window while a person's click ignores it. Needs the test database (BASE_TEST_DB).
/// </summary>
public class UpdateDeskTests
{
    private const string Old = "registry.example.com/demo/web:1.0", New = "registry.example.com/demo/web:1.1", Major = "registry.example.com/demo/web:2.0";
    private const string ComposeOld = "services:\n  web:\n    image: " + Old + "\n  db:\n    image: postgres:18\n";

    private static string Rendered(string web) => "{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + web + "\"},\"db\":{\"image\":\"postgres:18\"}}}";

    internal sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit; public required FakeEngine Engine; public required FakeCompose Compose; public required FakeRegistry Registry; public required string Data;
        public UpdateDesk Desk => Kit.App.Services.GetRequiredService<UpdateDesk>();
        public UpdateScanner Scanner => Kit.App.Services.GetRequiredService<UpdateScanner>();
        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        public UpdateRunner Runner => Kit.App.Services.GetRequiredService<UpdateRunner>();
        public List<string> Steps { get; } = [];

        public async Task<UpdateOutcome> RunAsync(bool window) => await Desk.UpdateStackAsync(window ? UpdateDesk.Window : new Actor("person", "Test Owner", null), null, "demo", window, (s, st, _) => Steps.Add(s + ":" + st), default);

        public async Task AddStackAsync(string name, string kind, string compose, bool autoUpdate)
        {
            var store = Kit.App.Services.GetRequiredService<StackStore>();
            await using (var tx = await SqlTx.BeginAsync(Db, default))
            {
                var id = await store.CreateAsync(tx, new NewStack(name, kind), default);
                await store.AddVersionAsync(tx, id, new NewVersion(compose, "", "first", "adopt", "test"), default);
                await store.SetCurrentAsync(tx, id, 1, default);
                await tx.CommitAsync(default);
            }
            await Db.ExecAsync("update stacks set auto_update = $1 where name = $2", default, autoUpdate, name);
        }

        public async Task SetAsync(string key, string json) => await Db.ExecAsync("insert into instance_settings (key, value) values ($1, $2::text::jsonb) on conflict (key) do update set value = excluded.value", default, key, json);

        public async Task<string> ScalarAsync(string sql) => (await Db.ScalarAsync<object>(sql, default))?.ToString() ?? "";

        public async ValueTask DisposeAsync() { await Kit.DisposeAsync(); Compose.Dispose(); await Engine.DisposeAsync(); await Registry.DisposeAsync(); try { Directory.Delete(Data, true); } catch (IOException) { } }
    }

    internal static async Task<Rig> StartAsync(bool autoUpdate = true, string[]? tags = null, TimeProvider? clock = null, bool drift = false)
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var registry = new FakeRegistry();
        registry.Tags["demo/web"] = tags ?? ["1.0", "1.1"];
        registry.Tags["library/postgres"] = ["18"];
        registry.Digests["library/postgres:18"] = FakeEngine.Digest(2);                                // the tag has not moved: it is what runs
        registry.Digests["demo/web:1.0"] = FakeEngine.Digest(1);
        var data = Directory.CreateTempSubdirectory("updatedata").FullName;
        Directory.CreateDirectory(Path.Combine(data, "backups"));
        File.WriteAllText(Path.Combine(data, "health.json"), "{}");
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_HEALTH"] = Path.Combine(data, "health.json");
            b.Configuration["BASE_DATA"] = data;
            b.Configuration["DOCKER_PROTECTED"] = "julos,caddy";
            b.Configuration["DOCKER_BACKUP_DIR"] = Path.Combine(data, "backups");
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = Path.Combine(data, "backups");
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(20), 2, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20), 0));
            b.Configuration["DOCKER_CORE_REQUESTS"] = Path.Combine(data, "core");
            b.Services.AddSingleton<RegistryRoutes>(registry.Routes);
            if (drift) b.Configuration["DOCKER_DRIFT"] = "on";
            if (clock is not null) b.Services.AddSingleton(clock);
        });
        var rig = new Rig { Kit = kit, Engine = engine, Compose = compose, Registry = registry, Data = data };
        var store = kit.App.Services.GetRequiredService<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default))
        {
            var id = await store.CreateAsync(tx, new NewStack("demo", "family"), default);
            await store.AddVersionAsync(tx, id, new NewVersion(ComposeOld, "", "first", "adopt", "test"), default);
            await store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(default);
        }
        await rig.Db.ExecAsync("update stacks set auto_update = $1 where name = 'demo'", default, autoUpdate);
        return rig;
    }

    [Fact]
    public async Task The_check_finds_the_newer_tag_of_the_same_major_and_a_person_may_take_a_major_one_but_the_window_never()
    {
        await using var rig = await StartAsync(tags: ["1.0", "1.1", "2.0", "latest"]);
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        var c = scan.Candidates.Single();
        Assert.Equal(New, c.NewRef);
        Assert.Equal("minor", c.Change);
        Assert.False(c.Major);
        Assert.Empty(scan.Problems);
        await using var only2 = await StartAsync(tags: ["1.0", "2.0"]);
        var major = (await only2.Scanner.ScanAsync(true, default))!.Candidates.Single();
        Assert.True(major.Major);
        Assert.NotEmpty(UpdateDesk.Applicable([major], "demo", window: false));
        Assert.Empty(UpdateDesk.Applicable([major], "demo", window: true));
    }

    [Theory]
    [InlineData(new[] { "18", "19" }, "18", 1)]                              // only a higher major: no candidate, no row, no count
    [InlineData(new[] { "18.1", "18.2", "19.0" }, "18.1", 2)]                // the database's part goes to 18.2, never to 19
    public async Task A_database_is_offered_only_a_tag_of_its_own_major_and_the_apps_part_goes_on(string[] tags, string running, int candidates)
    {
        await using var rig = await StartAsync();
        rig.Registry.Tags["library/postgres"] = tags;
        rig.Registry.Digests["library/postgres:" + running] = FakeEngine.Digest(2);
        await rig.Db.ExecAsync("update stack_versions set compose = $1", default, ComposeOld.Replace("postgres:18", "postgres:" + running));
        rig.Engine.SetImage("demo-db-1", "postgres:" + running);
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        Assert.Equal(candidates, scan.Candidates.Count);
        Assert.Contains(scan.Candidates, c => c.NewRef == New);
        if (candidates == 2) Assert.Equal("postgres:18.2", scan.Candidates.Single(c => c.Service == "db").NewRef);
        Assert.Empty(scan.Others);
    }

    [Fact]
    public async Task A_database_tag_that_names_no_major_and_moved_is_no_candidate()
    {
        await using var rig = await StartAsync(tags: ["1.0"]);
        await rig.Db.ExecAsync("update stack_versions set compose = $1", default, ComposeOld.Replace("postgres:18", "postgres:latest"));
        rig.Engine.SetImage("demo-db-1", "postgres:latest");
        rig.Registry.Digests["library/postgres:latest"] = FakeEngine.Digest(9);
        Assert.Empty((await rig.Scanner.ScanAsync(true, default))!.Candidates);
    }

    [Fact]
    public async Task A_registry_that_fails_is_a_problem_of_the_check_and_not_a_candidate()
    {
        await using var rig = await StartAsync();
        rig.Registry.Status = 429;
        var scan = (await rig.Scanner.ScanAsync(true, default))!;
        Assert.Empty(scan.Candidates);
        Assert.All(scan.Problems, p => Assert.Equal("registry_rate_limited", p.Code));
        Assert.NotEmpty(scan.Problems);
    }

    [Theory]
    [InlineData("", false, "      BASE_PROXY_TRUSTED: caddy", 1)]                             // a base app without the line gets it, and the history says so
    [InlineData("    environment:\n      - BASE_PROXY_TRUSTED=other\n", false, "- BASE_PROXY_TRUSTED=other", 0)]   // its own value is never changed
    [InlineData("", true, null, 0)]                                                          // an entry of a source never gets it
    public async Task An_update_tells_a_family_app_behind_the_proxy_which_proxy_to_believe(string environment, bool foreign, string? expected, int lines)
    {
        await using var rig = await StartAsync();
        var compose = "services:\n  web:\n    image: " + Old + "\n" + environment + "    networks:\n      - proxy\n  db:\n    image: postgres:18\nnetworks:\n  proxy:\n    external: true\n";
        await rig.Db.ExecAsync("update stack_versions set compose = $1", default, compose);
        if (foreign) await rig.Db.ExecAsync("update stacks set kind = 'foreign', source_id = $1, source_name = 'Example'", default, Guid.NewGuid());
        await rig.Scanner.ScanAsync(true, default);
        // the catalog knows the app (read at each look; written after the check so the candidate stays the registry's)
        File.WriteAllText(Path.Combine(rig.Data, "catalog.json"), "{\"apps\":[{\"id\":\"demo\",\"install\":{\"label\":\"Demo\",\"image\":\"registry.example.com/demo/web\",\"compose\":\"services:\\n  web:\\n    image: {{image}}\\n\",\"service\":\"web\",\"port\":8080},\"versions\":[]}]}");
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var outcome = await rig.RunAsync(window: false);
        Assert.True(outcome.Ok, outcome.Code);
        var saved = await rig.ScalarAsync("select compose from stack_versions v join stacks s on s.id = v.stack_id where v.version = s.current_version");
        if (expected is null) Assert.DoesNotContain("BASE_PROXY_TRUSTED", saved); else Assert.Contains(expected + "\n", saved);
        Assert.Equal(lines.ToString(System.Globalization.CultureInfo.InvariantCulture), await rig.ScalarAsync("select count(*)::text from history where action = 'stack.proxy_trusted'"));
    }

    [Fact]
    public async Task An_update_that_comes_up_makes_the_new_version_current_and_leaves_one_line_for_the_whole()
    {
        await using var rig = await StartAsync();
        await rig.Scanner.ScanAsync(true, default);
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var outcome = await rig.RunAsync(window: true);
        Assert.True(outcome.Ok, outcome.Code);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("ok", await rig.ScalarAsync("select result from history where action = 'update.run'"));
        Assert.Equal("window", await rig.ScalarAsync("select who_kind from history where action = 'update.run'"));
        Assert.Contains("copy:Done", rig.Steps);
        // a stack with a database is stopped for its copy and started again: a running database's files are no copy
        var writes = rig.Engine.Writes();
        var stop = Array.FindIndex(writes, w => w.Contains("/stop"));
        var helper = Array.FindIndex(writes, w => w.Contains("containers/create?name=dockerapp-helper"));
        var start = Array.FindLastIndex(writes, w => w.EndsWith("/start"));
        Assert.True(stop >= 0 && stop < helper && helper < start, string.Join(" ", writes));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_failures"));
    }

    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "0")]
    public async Task An_update_that_fails_before_anything_changed_is_told_only_when_it_started_by_itself(bool window, string messages)
    {
        await using var rig = await StartAsync();
        await rig.Scanner.ScanAsync(true, default);
        rig.Compose.Config(Rendered(New));
        rig.Compose.FailOnce("pull");
        var outcome = await rig.RunAsync(window);
        Assert.False(outcome.Ok);
        Assert.Equal(messages, await rig.ScalarAsync("select count(*)::text from hub_messages where kind = 'update_failed'"));
        if (window) Assert.Equal("Das Update von demo ist nicht durchgelaufen. Mehr steht auf der Seite des Stacks.", await rig.ScalarAsync("select body from hub_messages where kind = 'update_failed'"));
    }

    [Fact]
    public async Task An_update_that_does_not_come_up_is_taken_back_marked_and_not_tried_again_by_the_window_but_by_a_click()
    {
        await using var rig = await StartAsync();
        await rig.Scanner.ScanAsync(true, default);
        rig.Compose.Config(Rendered(New));                                                          // the first up changes nothing: the new image never runs
        rig.Compose.ConfigAfterUp(1, Rendered(Old));
        rig.Compose.Effect("up", 2, ("demo-web-1", Old));                                           // the way back makes the old container again
        var outcome = await rig.RunAsync(window: true);
        Assert.True(outcome.Code == "rolled_back", outcome.Code + " " + string.Join(",", rig.Compose.Commands()) + " " + string.Join(",", rig.Steps) + " " + await rig.ScalarAsync("select string_agg(action || ':' || result, ' ') from history"));
        Assert.Contains("back:Done", rig.Steps);
        Assert.Equal("rolled_back", await rig.ScalarAsync("select result from history where action = 'update.run'"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*)::text from hub_messages where kind = 'update_failed'"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from update_failures where stack = 'demo'"));
        Assert.Contains(Old, await File.ReadAllTextAsync(Path.Combine(rig.Data, "stacks", "demo", "compose.yml")));
        Assert.Single(rig.Scanner.Failures);
        // a person's click is not held by the mark: it is asked of the desk the same way (the hold is the runner's)
        Assert.False(UpdateRules.Held(rig.Scanner.Failures[0].FailedAt.AddDays(-4), DateTimeOffset.UtcNow));
        Assert.True(UpdateRules.Held(rig.Scanner.Failures[0].FailedAt, DateTimeOffset.UtcNow));
        Assert.Equal(New, rig.Scanner.Failures[0].Target);                                           // one mark for each new image
        // the window, and so a schedule that updates the stack, leaves the held target alone
        var calls = rig.Compose.Commands().Length;
        Assert.Equal("nothing_to_do", (await rig.RunAsync(window: true)).Code);
        Assert.Equal(calls, rig.Compose.Commands().Length);
    }

    [Fact]
    public async Task A_database_stack_stopped_for_its_copy_is_started_again_when_the_copy_breaks_off_with_an_exception()
    {
        await using var rig = await StartAsync();
        await rig.Scanner.ScanAsync(true, default);
        rig.Compose.Config(Rendered(New));
        // the row of the copy cannot be written (the history line's own failures are caught, this one is not): the exception comes out of the copy loop, after the stop
        await rig.Db.ExecAsync("create function fail_copy_line() returns trigger language plpgsql as $$ begin raise exception 'test: no copy row'; end $$", default);
        await rig.Db.ExecAsync("create trigger fail_copy_line before insert on copies for each row execute function fail_copy_line()", default);
        try
        {
            var outcome = await rig.RunAsync(window: true);
            Assert.Equal("failed", outcome.Code);
            Assert.True(outcome.Transient);                                                          // nothing was changed: the window tries again later, no mark
            var writes = rig.Engine.Writes();
            Assert.True(Array.FindIndex(writes, w => w.Contains("/stop")) is var stop and >= 0 && Array.FindLastIndex(writes, w => w.EndsWith("/start")) > stop, string.Join(" ", writes));
            Assert.Equal("failed", await rig.ScalarAsync("select result from history where action = 'update.run'"));
            Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_failures"));
        }
        finally
        {
            await rig.Db.ExecAsync("drop trigger fail_copy_line on copies", default);
            await rig.Db.ExecAsync("drop function fail_copy_line()", default);
        }
    }

    [Fact]
    public async Task Nothing_to_do_is_said_and_touches_nothing()
    {
        await using var rig = await StartAsync(tags: ["1.0"]);
        await rig.Scanner.ScanAsync(true, default);
        var outcome = await rig.RunAsync(window: false);
        Assert.Equal("nothing_to_do", outcome.Code);
        Assert.Empty(rig.Compose.Commands());
    }
}
