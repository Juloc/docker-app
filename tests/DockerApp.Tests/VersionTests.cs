using System.Net;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.Versions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Slice 4, editing a stack and its versions (decision 72): a new text is checked and shown against the version that runs before anything is saved, a save makes the NEXT version (the settings carried over) and rolls it out through the deploy code, a refusal saves
/// nothing, an old version put back is a new version and nothing of the history goes, the form becomes text without touching the rest, and the pages work without script inside their budgets. Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class VersionTests
{
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), kb=(\d+)")] private static partial Regex Budget();
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), statements=(\d+), bytes=(\d+)")] private static partial Regex Counts();

    private const string Web1 = "registry.example.com/demo/web:1.0", Web2 = "registry.example.com/demo/web:2.0";
    private const string File1 = "services:\n  web:\n    image: " + Web1 + "\n    restart: unless-stopped\n    ports:\n      - \"127.0.0.1:8080:8080\"\n    environment:\n      MODE: fast\n      DB_PASSWORD: \"hunter2\"\n    healthcheck:\n      interval: 30s\n  db:\n    image: postgres:18\n";
    private const string Env1 = "SECRET_TOKEN=TOPSECRET\n";

    private static string Rendered(string web, string extra = "") => "{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + web + "\"" + extra + "},\"db\":{\"image\":\"postgres:18\"}}}";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit { get; init; }
        public required FakeEngine Engine { get; init; }
        public required FakeCompose Compose { get; init; }
        public required string Data { get; init; }
        public required string Owner { get; init; }
        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        public StackStore Store => Kit.App.Services.GetRequiredService<StackStore>();

        public async Task<(string Html, HttpResponseMessage Response)> GetAsync(string url)
        {
            var request = Kit.Get(url, Owner);
            request.Headers.Add("Accept-Language", "en");
            var response = await Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
            return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
        }

        public async Task<(string Html, HttpResponseMessage Response)> PostAsync(string url, params (string, string)[] fields)
        {
            var request = Kit.Post(url, Owner, fields);
            request.Headers.Add("Accept-Language", "en");
            var response = await Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            await SettleAsync();
            return (html, response);
        }

        /// <summary>A save answers when its roll-out is accepted (decision 159); the job runs on. The tests that look at what ran wait for the last job here.</summary>
        public async Task SettleAsync()
        {
            var desk = Kit.App.Services.GetRequiredService<DockerApp.Deploy.DeployDesk>();
            for (var i = 0; i < 400 && desk.Status(null) is { Ok: true, Value.State: "running" }; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        public async Task<Result<TOut>> RunAsync<TIn, TOut>(Service<TIn, TOut> service, TIn input, Via via = Via.Browser)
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
            var result = await request.Run(service, input, TestContext.Current.CancellationToken);
            await SettleAsync();
            return result;
        }

        public T Service<T>() where T : notnull => Kit.App.Services.GetRequiredService<T>();

        /// <summary>A stack with two versions of its file (the second is current): version 1 is the older file with the old image, version 2 is File1 with the settings.</summary>
        public async Task SeedAsync(string name = "demo", string kind = "family", string? second = null)
        {
            await using var tx = await SqlTx.BeginAsync(Db, TestContext.Current.CancellationToken);
            var id = await Store.CreateAsync(tx, new NewStack(name, kind), default);
            await Store.AddVersionAsync(tx, id, new NewVersion("services:\n  web:\n    image: registry.example.com/demo/web:0.9\n  db:\n    image: postgres:18\n", "", "first", "adopt", "test"), default);
            await Store.AddVersionAsync(tx, id, new NewVersion(second ?? File1, Env1, "the second", "person", "Test Owner"), default);
            await Store.SetCurrentAsync(tx, id, 2, default);
            await tx.CommitAsync(default);
        }

        public async Task<string> ScalarAsync(string sql, params object[] args) => (await Db.ScalarAsync<object>(sql, default, args))?.ToString() ?? "";

        public async Task<StackVersion> VersionAsync(int n)
        {
            await using var tx = await SqlTx.BeginAsync(Db, TestContext.Current.CancellationToken);
            var row = (await Store.FindAsync(tx, "demo", default))!;
            return (await Store.VersionAsync(tx, row.Id, n, default))!;
        }

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            try { Directory.Delete(Data, true); } catch (IOException) { }
        }
    }

    private static async Task<Rig> StartAsync(string health = "{}", string? protectedNames = "julos,caddy")
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var data = Directory.CreateTempSubdirectory("versiondata").FullName;
        var healthFile = Path.Combine(data, "health.json");
        File.WriteAllText(healthFile, health);
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_HEALTH"] = healthFile;
            b.Configuration["BASE_DATA"] = data;
            if (protectedNames is not null) b.Configuration["DOCKER_PROTECTED"] = protectedNames;
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(20), 2, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20), 0));
            b.Services.AddSingleton<HealthProbe>(new FakeProbe());
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        return new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data, Owner = owner.Token };
    }

    private static void KeepsItsBudget(string url, HttpResponseMessage response)
    {
        var counts = Counts().Match(response.Headers.GetValues("X-Base-Counts").Single());
        var budget = Budget().Match(response.Headers.GetValues("X-Base-Budget").Single());
        Assert.True(counts.Success && budget.Success, url);
        Assert.True(int.Parse(counts.Groups[1].Value) <= int.Parse(budget.Groups[1].Value), $"{url}: {counts.Groups[1]} service calls, budget {budget.Groups[1]}");
        Assert.True(int.Parse(counts.Groups[2].Value) <= int.Parse(budget.Groups[2].Value), $"{url}: {counts.Groups[2]} trips, budget {budget.Groups[2]}");
        Assert.True(int.Parse(counts.Groups[4].Value) <= int.Parse(budget.Groups[3].Value) * 1000, $"{url}: {counts.Groups[4]} bytes, budget {budget.Groups[3]} kB");
    }

    // ------------------------------------------------------------------ look before saving

    [Fact]
    public async Task A_new_text_is_looked_at_with_its_check_and_its_difference_and_nothing_is_saved_or_run()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web2));
        var text = File1.Replace(Web1, Web2);
        var look = await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", text));
        Assert.True(look.Error is null, look.Error?.Code);
        Assert.True(look.Value!.Ok);
        Assert.Equal(2, look.Value.BaseVersion);
        Assert.Equal((1, 1), (look.Value.Added, look.Value.Removed));
        Assert.Contains(look.Value.Diff, l => l.Op == '+' && l.Text.Contains("web:2.0"));
        Assert.Equal(Web1, look.Value.Changes.Single().Old);                        // what runs now, against what the file says
        Assert.Equal(Web2, look.Value.Changes.Single().New);
        Assert.False(look.Value.Guarded);
        Assert.Equal(["config"], rig.Compose.Commands());                           // the look renders the file, it never pulls or ups
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from history"));

        // a refusal is part of the look, not an error: it says what a rule refuses
        rig.Compose.Config(Rendered(Web2, ",\"privileged\":true"));
        var refused = await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", text));
        Assert.False(refused.Value!.Ok);
        Assert.Contains(refused.Value.Refusals, f => f.Rule == "privileged");

        rig.Compose.Fail("config");
        Assert.Equal("compose_unreadable", (await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", text))).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("nothing", text))).Error!.Kind);
        Assert.Equal("invalid", (await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("Bad Name", text))).Error!.Code);
        Assert.Equal("required", (await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", " "))).Error!.Fields!["compose"]);
    }

    [Fact]
    public async Task The_form_becomes_text_that_changes_only_the_touched_lines_and_every_wrong_field_is_named_at_once()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web2));
        var edits = new[] { new ServiceEdit("web", Image: Web2, Ports: ["127.0.0.1:8080:8080"], Environment: [new("MODE", "fast"), new("DB_PASSWORD", null)]) };
        var look = await rig.RunAsync(rig.Service<PreviewStackForm>(), new StackFormInput("demo", null, edits));
        Assert.True(look.Error is null, look.Error?.Code);
        Assert.Equal(File1.Replace(Web1, Web2), look.Value!.Compose);              // the secret was kept by its name, the healthcheck and the other service stand as they were
        Assert.Equal((1, 1), (look.Value.Added, look.Value.Removed));

        var bad = await rig.RunAsync(rig.Service<PreviewStackForm>(), new StackFormInput("demo", null, [new ServiceEdit("web", Image: "a b", Restart: "sometimes", Volumes: ["x:/x"]), new ServiceEdit("db", Image: "")]));
        Assert.Equal("invalid", bad.Error!.Fields!["s0_image"]);
        Assert.Equal("invalid", bad.Error.Fields["s0_restart"]);
        Assert.Equal("required", bad.Error.Fields["s1_image"]);
        Assert.False(bad.Error.Fields.ContainsKey("s0_volumes"));

        await rig.SeedAsync("anchored", second: "services:\n  web: &w\n    image: a:1\n");
        Assert.Equal("text_only", (await rig.RunAsync(rig.Service<PreviewStackForm>(), new StackFormInput("anchored", null, [new ServiceEdit("web", Image: "a:2")]))).Error!.Code);
    }

    // ------------------------------------------------------------------ save and roll out

    [Fact]
    public async Task A_save_makes_the_next_version_with_the_settings_of_the_old_one_and_rolls_it_out_through_the_deploy_code()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web2));
        rig.Compose.Effect("up", 1, ("demo-web-1", Web2));
        var text = File1.Replace(Web1, Web2);
        var saved = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text, "newer image", 2));
        Assert.True(saved.Error is null, saved.Error?.Code);
        Assert.Equal(3, saved.Value!.Version);
        Assert.Null(saved.Value.DeployError);
        Assert.Equal(Web2, saved.Value.Deploy!.Changes.Single().New);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        var v3 = await rig.VersionAsync(3);
        Assert.Equal((text, Env1, "newer image", "person", "Test Owner"), (v3.Compose, v3.Env, v3.Note, v3.AuthorKind, v3.AuthorId));
        Assert.Equal(["config", "config", "pull", "up"], rig.Compose.Commands());   // the check, the plan inside the roll-out, then pull and up
        Assert.Equal(text, rig.Compose.SeenCompose(4));                              // the files of the new version are what ran
        Assert.Equal(Env1, rig.Compose.SeenEnv(4));
        Assert.Equal(["stack.edit|ok", "stack.update|ok"], (await rig.Db.QueryAsync("select action || '|' || result from history order by id", r => r.GetString(0), default)).ToArray());
        Assert.Contains("deploy.version_saved", (await rig.Kit.AuditAsync("deploy.")).Select(l => l.Event));
        Assert.DoesNotContain("TOPSECRET", string.Join(" ", (await rig.Kit.AuditAsync("deploy.")).Select(l => l.Detail)) + await rig.ScalarAsync("select string_agg(coalesce(target, '') || result, ' ') from history"));
    }

    [Fact]
    public async Task A_refusal_saves_nothing_a_newer_version_since_is_refused_and_a_save_that_cannot_roll_out_still_keeps_the_version()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var text = File1.Replace(Web1, Web2);
        rig.Compose.Config(Rendered(Web2, ",\"privileged\":true"));
        var refused = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text));
        Assert.Equal("unsafe_compose", refused.Error!.Code);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal(["config"], rig.Compose.Commands());

        rig.Compose.Config(Rendered(Web2));
        Assert.Equal("stale_base", (await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text, null, 1))).Error!.Code);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));

        rig.Compose.Fail("pull");                                                      // the roll-out fails after the version was saved
        var kept = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text, "try", 2));
        Assert.Equal(3, kept.Value!.Version);
        Assert.Null(kept.Value.DeployError);                                           // the roll-out was accepted; its job is what fails
        Assert.Equal(("failed", "tool_failed"), rig.Service<DockerApp.Deploy.DeployDesk>().Status(kept.Value.Deploy!.Job).Value is { } failed ? (failed.State, failed.Code) : default);
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));   // what runs is still version 2
    }

    [Fact]
    public async Task The_undo_of_a_restored_version_puts_back_the_version_that_ran_before_that_call_from_its_id_alone_and_is_refused_when_the_stack_moved_on()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered("registry.example.com/demo/web:0.9"));
        rig.Compose.Effect("up", 1, ("demo-web-1", "registry.example.com/demo/web:0.9"));
        // a tool may not ask for the data: it would lose what was written since
        Assert.Equal("invalid", (await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput("demo", 1, WithData: true), Via.Token)).Error!.Code);
        var back = await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput("demo", 1), Via.Token);
        Assert.True(back.Error is null, back.Error?.Code);
        Assert.NotEqual(Guid.Empty, back.Value!.Id);                                                    // the id the call is recorded with
        for (var i = 0; i < 200 && await rig.ScalarAsync("select current_version from stacks where name = 'demo'") != "3"; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));

        // the undo takes the id and nothing else: version 2 ran before, so it comes back as a new version 4 (nothing is deleted)
        rig.Compose.Config(Rendered(Web1));
        rig.Compose.Effect("up", 2, ("demo-web-1", Web1));
        var undone = await rig.RunAsync(rig.Service<UndoStackChange>(), back.Value.Id);
        Assert.True(undone.Error is null, undone.Error?.Code);
        Assert.Equal(("version", 4), (undone.Value!.What, undone.Value.Version));
        Assert.Equal(File1, (await rig.VersionAsync(4)).Compose);
        for (var i = 0; i < 200 && await rig.ScalarAsync("select current_version from stacks where name = 'demo'") != "4"; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.Equal("4", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("4", await rig.ScalarAsync("select count(*) from stack_versions"));

        // the stack is not how that call left it any more (version 3 no longer runs): the same id puts nothing back, and an unknown id is not found
        Assert.Equal("changed_since", (await rig.RunAsync(rig.Service<UndoStackChange>(), back.Value.Id)).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.RunAsync(rig.Service<UndoStackChange>(), Guid.NewGuid())).Error!.Kind);
        Assert.Equal("4", await rig.ScalarAsync("select count(*) from stack_versions"));
    }

    [Fact]
    public async Task The_undo_of_down_stack_starts_the_stack_again_from_the_ids_alone_and_is_refused_when_it_was_started_in_between()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var down = await rig.RunAsync(rig.Service<DownStack>(), new StackInput("demo"), Via.Token);
        Assert.True(down.Error is null, down.Error?.Code);
        Assert.NotEqual(Guid.Empty, down.Value!.Id);
        Assert.Contains("down", rig.Compose.ComposeCommands());
        rig.Engine.RemoveProject("demo");                                                                      // the fake Compose leaves its containers: a real down takes them
        await rig.Kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        rig.Compose.Config(Rendered(Web1));
        rig.Compose.Effect("up", 1, ("demo-web-1", Web1));
        var undone = await rig.RunAsync(rig.Service<UndoStackChange>(), down.Value.Id);
        Assert.True(undone.Error is null, undone.Error?.Code);
        Assert.Equal("down", undone.Value!.What);
        Assert.False(string.IsNullOrEmpty(undone.Value.Job));                                           // the roll-out of the version that runs, to ask about
        for (var i = 0; i < 400 && (await rig.RunAsync(rig.Service<DeployStatus>(), new JobInput(undone.Value.Job))).Value!.State == "running"; i++) await Task.Delay(25, TestContext.Current.CancellationToken);

        // it runs now (started in between), so the same id puts nothing back
        rig.Engine.AddProject("demo", "web", "running");
        Assert.Equal("changed_since", (await rig.RunAsync(rig.Service<UndoStackChange>(), down.Value.Id)).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.RunAsync(rig.Service<UndoStackChange>(), Guid.NewGuid())).Error!.Kind);
    }

    [Fact]
    public async Task A_stack_with_a_health_row_rolls_an_edit_out_under_the_guard_even_when_no_image_changes()
    {
        await using var rig = await StartAsync("{\"demo\":{\"host\":\"app.example.com\",\"path\":\"/health\"}}");
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web1));
        var text = File1.Replace("127.0.0.1:8080:8080", "127.0.0.1:8081:8080");
        var saved = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", text, "other port", 2));
        Assert.True(saved.Error is null, saved.Error?.Code);
        Assert.True(saved.Value!.Deploy!.Guarded);
        Assert.Equal(string.Empty, saved.Value.DeployError ?? "");
        var job = saved.Value.Deploy.Job;
        for (var i = 0; i < 400; i++)
        {
            var status = await rig.RunAsync(rig.Service<DeployStatus>(), new JobInput(job));
            if (status.Value!.State != "running") { Assert.Equal("ok", status.Value.State); break; }
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
    }

    [Fact]
    public async Task An_old_version_put_back_is_a_new_version_with_its_file_and_settings_and_nothing_of_the_history_goes()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var old = await rig.VersionAsync(1);
        rig.Compose.Config("{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"registry.example.com/demo/web:0.9\"},\"db\":{\"image\":\"postgres:18\"}}}");
        rig.Compose.Effect("up", 1, ("demo-web-1", "registry.example.com/demo/web:0.9"));
        var back = await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput("demo", 1));
        Assert.True(back.Error is null, back.Error?.Code);
        Assert.Equal(3, back.Value!.Version);
        var v3 = await rig.VersionAsync(3);
        Assert.Equal((old.Compose, old.Env, "rollback:1"), (v3.Compose, v3.Env, v3.Note));
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stack_versions"));        // 1, 2 and 3: none was deleted or changed
        Assert.Equal(File1, (await rig.VersionAsync(2)).Compose);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal(["stack.version_restore|ok", "stack.update|ok"], (await rig.Db.QueryAsync("select action || '|' || result from history order by id", r => r.GetString(0), default)).ToArray());

        Assert.Equal("already_current", (await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput("demo", 3))).Error!.Code);
        Assert.Equal(ErrorKind.NotFound, (await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput("demo", 9))).Error!.Kind);
        Assert.Equal("invalid", (await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput("demo", 0))).Error!.Code);

        // today's rules apply to an old file too: a version that a rule refuses now is not put back
        rig.Compose.Config(Rendered(Web1, ",\"privileged\":true"));
        Assert.Equal("unsafe_compose", (await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput("demo", 2))).Error!.Code);
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stack_versions"));
    }

    [Fact]
    public async Task A_tool_never_edits_a_protected_stack_or_the_docker_app_and_the_list_of_versions_holds_no_file_and_no_setting()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync("caddy");
        await rig.SeedAsync("core1", "core");
        foreach (var stack in new[] { "caddy", "docker-app" })
        {
            Assert.Equal("protected", (await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput(stack, File1), Via.Token)).Error!.Code);
            Assert.Contains((await rig.RunAsync(rig.Service<RestoreStackVersion>(), new RestoreInput(stack, 1), Via.Token)).Error!.Code, new[] { "protected", "back_needs_person" });          // a step back of a core stack is a person's (decision 183)
            Assert.Equal("protected", (await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput(stack, File1), Via.Token)).Error!.Code);
        }
        Assert.Equal("self_update_by_core_program", (await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("docker-app", File1))).Error!.Code);     // not even by a click
        Assert.Equal("protected", (await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("core1", File1), Via.Token)).Error!.Code);
        Assert.Empty(rig.Compose.Commands());

        await rig.SeedAsync();
        var list = await rig.RunAsync(rig.Service<ReadStackVersions>(), new StackName("demo"), Via.Token);
        Assert.Equal([2, 1], list.Value!.Rows.Select(r => r.Version));
        Assert.True(list.Value.Rows[0].Current);
        var json = System.Text.Json.JsonSerializer.Serialize(list.Value);
        Assert.DoesNotContain("TOPSECRET", json);
        Assert.DoesNotContain("hunter2", json);
        Assert.DoesNotContain("registry.example.com/demo/web:1.0", json.Replace("\"Image\":null", ""));
    }

    [Fact]
    public async Task The_file_of_a_version_is_for_those_who_may_write_a_viewer_gets_neither_the_page_nor_a_link_to_it()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var viewer = await rig.Kit.AddPersonAsync("Viewer", "viewer");
        var (tab, tabResponse) = await GetAsAsync(rig, "/stacks/demo?tab=versions", viewer.Token);
        Assert.Equal(HttpStatusCode.OK, tabResponse.StatusCode);
        Assert.DoesNotContain("/stacks/demo/versions/", tab);
        var (page, response) = await GetAsAsync(rig, "/stacks/demo/versions/2", viewer.Token);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("hunter2", page);
        Assert.Equal(HttpStatusCode.OK, (await rig.GetAsync("/stacks/demo/versions/2")).Response.StatusCode);
    }

    private static async Task<(string Html, HttpResponseMessage Response)> GetAsAsync(Rig rig, string url, string token)
    {
        var request = rig.Kit.Get(url, token);
        request.Headers.Add("Accept-Language", "en");
        var response = await rig.Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
        return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
    }

    [Fact]
    public async Task A_first_edit_that_the_save_would_refuse_does_not_take_the_stack_over_and_a_note_may_not_look_like_the_apps_own()
    {
        await using var rig = await StartAsync();
        var refused = await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("caddy", File1));                    // a core stack that is not kept, with no health row: only a guarded roll-out may change it
        Assert.Equal("no_health", refused.Error!.Code);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks"));
        Assert.Empty(rig.Compose.Commands());

        await rig.SeedAsync();
        foreach (var note in new[] { "rollback:1", " rollback:9", "env:set X", "env:" })
            Assert.Equal("invalid", (await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", File1.Replace(Web1, Web2), note, 2))).Error!.Code);
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Empty(rig.Compose.Commands());
    }

    [Fact]
    public async Task A_service_that_does_not_run_yet_shows_its_new_image_on_the_review()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config("{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + Web1 + "\"},\"db\":{\"image\":\"postgres:18\"},\"cache\":{\"image\":\"redis:7.4\"}}}");
        var (review, _) = await rig.PostAsync("/stacks/demo/edit?tab=text", ("do", "check_text"), ("base", "2"), ("compose", File1 + "  cache:\n    image: redis:7.4\n"));
        Assert.Contains("– → redis:7.4", review);
    }

    // ------------------------------------------------------------------ the pages

    [Fact]
    public async Task The_edit_page_works_without_script_shows_a_secret_as_dots_and_leads_through_the_check_to_the_save()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var (form, response) = await rig.GetAsync("/stacks/demo/edit");
        KeepsItsBudget("/stacks/demo/edit", response);
        Assert.Contains("name=\"s0_image\"", form);
        Assert.Contains("DB_PASSWORD=" + StackEditPage.Mask, form);
        Assert.DoesNotContain("hunter2", form);
        Assert.DoesNotContain("TOPSECRET", form);
        Assert.Contains("MODE=fast", form);
        Assert.Contains("name=\"_token\"", form);
        var (text, textResponse) = await rig.GetAsync("/stacks/demo/edit?tab=text");
        KeepsItsBudget("/stacks/demo/edit?tab=text", textResponse);
        Assert.Contains("name=\"compose\"", text);
        Assert.Contains("healthcheck:", text);
        Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync("/stacks/nothing/edit")).Response.StatusCode);

        // the form's check: the image changed, the secret was left as dots and is kept
        rig.Compose.Config(Rendered(Web2));
        var fields = new List<(string, string)> { ("do", "check_form"), ("base", "2"), ("s0_image", Web2), ("s0_restart", "unless-stopped"), ("s0_ports", "127.0.0.1:8080:8080"), ("s0_env", "MODE=fast\nDB_PASSWORD=" + StackEditPage.Mask), ("s0_volumes", ""), ("s1_image", "postgres:18"), ("s1_restart", ""), ("s1_ports", ""), ("s1_env", ""), ("s1_volumes", "") };
        var (review, reviewResponse) = await rig.PostAsync("/stacks/demo/edit", [.. fields]);
        Assert.Equal(HttpStatusCode.OK, reviewResponse.StatusCode);
        Assert.Contains("1 lines new, 1 lines gone", review);
        Assert.Contains("web:2.0", review);
        Assert.Contains("The file passes the check.", review);
        Assert.Contains("name=\"do\" value=\"save\"", review);
        Assert.Contains("DB_PASSWORD: &quot;hunter2&quot;", review.Replace("DB_PASSWORD: \"hunter2\"", "DB_PASSWORD: &quot;hunter2&quot;"));   // the file is kept whole in the hidden field
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from stack_versions"));

        // a wrong field is shown at its field and nothing is checked
        var (wrong, wrongResponse) = await rig.PostAsync("/stacks/demo/edit", [("do", "check_form"), ("base", "2"), ("s0_image", "a b"), ("s0_restart", "unless-stopped"), ("s0_ports", ""), ("s0_env", ""), ("s0_volumes", ""), ("s1_image", "postgres:18"), ("s1_restart", ""), ("s1_ports", ""), ("s1_env", ""), ("s1_volumes", "")]);
        Assert.NotEqual(HttpStatusCode.SeeOther, wrongResponse.StatusCode);
        Assert.Contains("This is not valid.", wrong);

        // the save leads to the list of versions
        rig.Compose.Effect("up", 1, ("demo-web-1", Web2));
        var (_, saved) = await rig.PostAsync("/stacks/demo/edit", ("do", "save"), ("base", "2"), ("compose", File1.Replace(Web1, Web2)), ("note", "from the page"));
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        Assert.Equal("/stacks/demo?tab=versions", saved.Headers.Location!.OriginalString);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("from the page", (await rig.VersionAsync(3)).Note);
    }

    [Fact]
    public async Task A_refusal_on_the_review_has_the_button_for_an_exception_and_no_save_and_a_file_the_form_cannot_hold_is_text_only()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(Web1, ",\"cap_add\":[\"NET_ADMIN\"]"));
        var (review, _) = await rig.PostAsync("/stacks/demo/edit?tab=text", ("do", "check_text"), ("base", "2"), ("compose", File1 + "\n"));
        Assert.Contains("/stacks/demo/exceptions/new?kind=cap_add&amp;value=NET_ADMIN&amp;image=registry.example.com%2Fdemo%2Fweb&amp;from=edit", review);
        Assert.DoesNotContain("name=\"do\" value=\"save\"", review);
        Assert.Contains("name=\"do\" value=\"back\"", review);
        var (back, _) = await rig.PostAsync("/stacks/demo/edit", ("do", "back"), ("base", "2"), ("compose", File1 + "# a draft\n"));
        Assert.Contains("# a draft", back);                                                                       // back leads to the editor with the draft
        Assert.Equal("/stacks/demo/edit", (await rig.PostAsync("/stacks/demo/exceptions/new", ("kind", "cap_add"), ("value", "NET_ADMIN"), ("target", ""), ("note", ""), ("from", "edit"))).Response.Headers.Location!.OriginalString);

        await rig.SeedAsync("anchored", second: "services:\n  web: &w\n    image: a:1\n");
        var (only, onlyResponse) = await rig.GetAsync("/stacks/anchored/edit");
        KeepsItsBudget("/stacks/anchored/edit", onlyResponse);
        Assert.Contains("This file can be edited as text only.", only);
        Assert.Contains("It uses anchors, aliases, merge keys or tags.", only);
        Assert.DoesNotContain("name=\"s0_image\"", only);
        Assert.Contains("name=\"compose\"", only);
    }

    [Fact]
    public async Task The_versions_tab_lists_every_version_a_version_page_shows_its_difference_and_putting_back_is_one_click()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync();
        var (tab, tabResponse) = await rig.GetAsync("/stacks/demo?tab=versions");
        KeepsItsBudget("/stacks/demo?tab=versions", tabResponse);
        Assert.Contains("Runs now", tab);
        Assert.Contains("/stacks/demo/versions/1", tab);                                                         // the number leads to the version's page
        Assert.DoesNotContain("/panels/versions/", tab);                                                         // a row opens the version's own page, no side panel (UI-22 is gone)
        var (own1, _) = await rig.GetAsync("/stacks/demo/versions/1");                                             // its page has the way to put it back
        Assert.Contains("/stacks/demo/versions/1/restore", own1);
        Assert.Contains("/stacks/demo/edit", tab);
        Assert.DoesNotContain("TOPSECRET", tab);

        var (one, oneResponse) = await rig.GetAsync("/stacks/demo/versions/1");
        KeepsItsBudget("/stacks/demo/versions/1", oneResponse);
        Assert.Contains("web:0.9", one);
        Assert.Contains("Version 1 against 2, which runs", one);
        Assert.Contains("/stacks/demo/versions/1/restore", one);
        Assert.DoesNotContain("TOPSECRET", one);
        Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync("/stacks/demo/versions/9")).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync("/stacks/demo/versions/x")).Response.StatusCode);

        // putting an old version back is one click (decision 165): a get only leads to the version, the post does it
        var (_, led) = await rig.GetAsync("/stacks/demo/versions/1/restore");
        Assert.Equal(HttpStatusCode.SeeOther, led.StatusCode);
        Assert.Equal("/stacks/demo/versions/1", led.Headers.Location!.OriginalString);
        Assert.Contains("action=\"/stacks/demo/versions/1/restore\"", one);
        Assert.Contains("name=\"_token\"", one);

        rig.Compose.Config("{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"registry.example.com/demo/web:0.9\"},\"db\":{\"image\":\"postgres:18\"}}}");
        rig.Compose.Effect("up", 1, ("demo-web-1", "registry.example.com/demo/web:0.9"));
        var (_, done) = await rig.PostAsync("/stacks/demo/versions/1/restore");
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        Assert.Equal("/stacks/demo?tab=versions", done.Headers.Location!.OriginalString);
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        var (after, _) = await rig.GetAsync("/stacks/demo?tab=versions");
        Assert.Contains("Back to version 1", after);
    }
}
