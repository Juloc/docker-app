using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Deploy;
using DockerApp.Machine;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// Slice 8 (decision 76): what a model may do through the base's tool door <c>POST /api/mcp/v1</c> with an access token, against the stand-in engine. The token claims nothing, so the door gives it "freed" for a write: a freed ROUTINE tool runs (the
/// owner's "auto"), a tool that is not freed asks (<c>approval_needed</c>, nothing is done), a DANGEROUS tool asks even when a row frees it, and what only a person may do is no tool at all. The modes "only this time" and "for this chat" need the
/// hub's signed statement, which the base tests with its own signer (<c>ToolStatementTests</c>); here their gate is the danger each tool declares, which these tests pin. Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class ToolDoorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("backup").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }

    private sealed class World : IAsyncDisposable
    {
        public required Folder Folder;
        public required FakeEngine Engine;
        public required AppKit Kit;
        public required Guid Person;
        public required string Session, Token;

        public static async Task<World> StartAsync()
        {
            var folder = new Folder();
            var engine = new FakeEngine();
            var kit = await AppKit.StartAsync(background: false, more: b =>
            {
                b.Configuration["DOCKER_SOCKET"] = engine.Path;
                b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
                b.Configuration["DOCKER_PROTECTED"] = "caddy";
                b.Configuration["DOCKER_BACKUP_DIR"] = folder.Path;
                b.Configuration["DOCKER_BACKUP_HOST_DIR"] = folder.Path;
            });
            var owner = await kit.AddPersonAsync("Test Owner", "owner");
            await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(Ct);
            var data = kit.App.Services.GetRequiredService<DataSources>().Write;
            await using var tx = await SqlTx.BeginAsync(data, Ct);
            var made = (await new AccessTokenStore(data).CreateAsync(tx, owner.Id, owner.Id, "laptop", 30, false, DateTimeOffset.UtcNow, Ct))!;
            await tx.CommitAsync(Ct);
            engine.Clear();
            return new World { Folder = folder, Engine = engine, Kit = kit, Person = owner.Id, Session = owner.Token, Token = made.Token };
        }

        public async Task<JsonElement> RpcAsync(string method, object? parameters = null)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = parameters });
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
            var res = await Kit.Client.SendAsync(req, Ct);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            return JsonDocument.Parse(await res.Content.ReadAsStringAsync(Ct)).RootElement.Clone();
        }

        /// <summary>A tool call: whether it failed and the text of its answer.</summary>
        public async Task<(bool Error, string Text)> CallAsync(string tool, object? arguments = null)
        {
            var reply = await RpcAsync("tools/call", new { name = tool, arguments = arguments ?? new { } });
            if (reply.TryGetProperty("error", out var rpc)) return (true, rpc.ToString());
            var result = reply.GetProperty("result");
            return (result.GetProperty("isError").GetBoolean(), result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        /// <summary>The service save_schedule as the token's AI reaches it after a yes.</summary>
        public async Task<(bool Error, string Text)> SaveAsync(string name, string kind, string? target, int hour)
        {
            var saved = await AiCall.RunAsync<DockerApp.Schedules.SaveSchedule, DockerApp.Schedules.ScheduleInput, DockerApp.Schedules.ScheduleRow>(Kit, Session, new(null, name, kind, target, "daily", null, null, hour, 0), Base.Service.Via.Browser);
            return (!saved.Ok, saved.Ok ? "" : saved.Error!.Code);
        }

        public async Task<Dictionary<string, JsonElement>> ToolsAsync(bool all) =>
            (await RpcAsync("tools/list", new { all })).GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);

        /// <summary>The person frees a tool ("auto"): the row the page's service writes (a dangerous tool is refused there, so a test that wants one writes the row itself).</summary>
        public async Task FreeAsync(string tool, string mode = "free") =>
            await Kit.ScalarAsync($"insert into freed_tools (user_id, tool, mode, freed_at) values ('{Person}', '{tool}', '{mode}', now()) returning 1");

        public async Task<string> WaitForJobAsync(string text)
        {
            var job = JsonDocument.Parse(text).RootElement;
            var id = (job.TryGetProperty("job", out var j) ? j : job.GetProperty("id")).GetString()!;
            var runner = Kit.App.Services.GetRequiredService<ActionRunner>();
            for (var i = 0; i < 200; i++)
            {
                if (runner.Find(id) is { Done: true } view) return view.Outcome ?? "";
                await Task.Delay(50, Ct);
            }
            throw new TimeoutException("The job did not end.");
        }

        /// <summary>The job is "done" for a caller as soon as its outcome is set; the history line follows in its own transaction (ActionRunner.Closing), so a test waits for it instead of reading at once.</summary>
        public async Task<object?> WaitForScalarAsync(string sql)
        {
            object? value = null;
            for (var i = 0; i < 200; i++)
            {
                value = await Kit.ScalarAsync(sql);
                if (value is not null and not DBNull) return value;
                await Task.Delay(50, Ct);
            }
            return value;
        }

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            await Engine.DisposeAsync();
            Folder.Dispose();
        }
    }

    [Fact]
    public async Task The_list_has_every_docker_tool_marks_the_dangerous_ones_and_has_no_tool_for_what_only_a_person_may_do()
    {
        await using var w = await World.StartAsync();
        var all = await w.ToolsAsync(all: true);
        foreach (var name in new[] { "read_machine", "list_stacks", "plan_stack_update", "update_stack", "update_stack_guarded", "rollback_stack", "deploy_status", "start_container", "stop_container", "restart_container", "container_logs",
                     "remove_container", "delete_volume", "restore_volume_copy", "copy_volume", "pull_image", "remove_image", "read_stack_versions", "preview_stack_text", "save_stack_version", "restore_stack_version", "list_adoptable",
                     "read_databases", "read_catalog_apps", "read_install", "install_app", "install_status", "reinstall_app", "uninstall_app", "uninstall_app_delete_data", "connect_app", "set_stack_address", "set_stack_reach", "forget_stack", "down_stack",
                     "take_over_stack", "remove_database", "set_database_limit", "list_networks", "create_network", "remove_network", "pause_container", "unpause_container",
                     "list_schedules", "run_schedule", "set_schedule_paused", "delete_schedule", "step_back_core_stack", "read_machine_backup", "run_machine_backup", "read_backup_set", "restore_from_backup", "remove_nas_backup_target" }) Assert.Contains(name, all.Keys);

        // what the model is warned about: the ones that lose something with no copy and no undo (a network is made again by hand), and the terminal (a shell can do anything; the person is asked every time, decision 179)
        var destructive = all.Where(t => t.Value.GetProperty("annotations").GetProperty("destructiveHint").GetBoolean()).Select(t => t.Key).Order().ToArray();
        Assert.Equal(["add_app_source", "continue_without_backup", "delete_schedule", "delete_volume", "forget_stack", "grant_exception", "install_app_from_source", "open_terminal", "remove_app_source", "remove_container", "remove_database", "remove_image", "remove_nas_backup_target", "remove_network", "restore_from_backup", "rollback_stack_with_data", "run_cleanup", "save_stack_version", "set_stack_address", "set_stack_reach", "start_foreign", "step_back_core_stack", "take_over_stack", "uninstall_app", "uninstall_app_delete_data"], destructive);
        Assert.All(new[] { "read_machine", "list_stacks", "container_logs", "read_install", "list_networks", "list_schedules", "read_backup_set" }, n => Assert.True(all[n].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()));

        // the store catalog is published by a tool too (decision 204, replaces 183): routine
        Assert.Contains("publish_catalog", all.Keys);

        // no tool for: skipping a copy, the exceptions, a person's answers, a foreign program, the take-over's person-only page service, the settings of a stack, a file of a version, the history, the terminal-less page actions
        foreach (var never in new[] { "delete_volume_by_person", "restore_from_backup_by_person", "remove_nas_backup_target_by_person", "restore_way_back", "read_adoptable", "start_install", "add_foreign_app",
                     "read_stack_file", "read_stack_version", "preview_stack_form", "start_action", "read_logs", "read_container", "cleanup", "grant_database_password", "drop_database", "make_database" })
            Assert.DoesNotContain(never, all.Keys);

        // every main tool is listed without asking for all of them (decision 170; the page reads that are not main need all: true): a plain client sees what the person may use
        var main = (await w.ToolsAsync(all: false)).Keys.ToHashSet();
        Assert.All(all.Keys.Where(k => k.StartsWith("read_my", StringComparison.Ordinal) is false && k != "read_person_settings" && k != "set_person_settings" && typeof(DockerApp.Deploy.DeployDesk).Assembly.GetTypes().Any(x => Base.Service.ToolMarks.IsTool(x) && Base.Service.ToolMarks.Main(x) && Base.Service.ToolMarks.Name(x) == k)), k => Assert.Contains(k, main));
        Assert.Contains("install_app", main);
        Assert.Contains("remove_container", main);
    }

    private static readonly string[] ReadTools = ["read_containers", "read_container_facts", "read_images", "read_volumes", "read_stack_detail", "read_load", "read_action", "read_updates", "read_history", "read_exceptions", "read_cleanup"];

    [Fact]
    public async Task The_page_reads_are_tools_that_only_read_and_the_four_main_ones_are_listed_by_default()
    {
        await using var w = await World.StartAsync();
        var all = await w.ToolsAsync(all: true);
        var main = await w.ToolsAsync(all: false);
        foreach (var name in ReadTools)
        {
            Assert.Contains(name, all.Keys);
            var hints = all[name].GetProperty("annotations");
            Assert.True(hints.GetProperty("readOnlyHint").GetBoolean(), name);
            Assert.False(hints.GetProperty("destructiveHint").GetBoolean(), name);
        }
        foreach (var name in new[] { "read_containers", "read_stack_detail", "read_updates", "read_history" }) Assert.Contains(name, main.Keys);
        // the one read that holds a log stays no tool; a model has the facts without it
        Assert.DoesNotContain("read_container", all.Keys);
    }

    [Fact]
    public async Task The_answers_of_the_read_tools_never_hold_an_environment_value_a_log_line_or_the_file_of_a_stack()
    {
        await using var w = await World.StartAsync();
        const string logLine = "TEST_SECRET=not-real-log-line";
        w.Engine.LogExtra = logLine;
        const string compose = "services:\n  web:\n    image: nginx:1.27\n";
        var store = w.Kit.App.Services.GetRequiredService<DockerApp.Stacks.StackStore>();
        var db = w.Kit.App.Services.GetRequiredService<DataSources>().Write;
        await using (var tx = await SqlTx.BeginAsync(db, Ct))
        {
            var id = await store.CreateAsync(tx, new DockerApp.Stacks.NewStack("demo", "family"), default);
            await store.AddVersionAsync(tx, id, new DockerApp.Stacks.NewVersion(compose, "TEST_SECRET=not-real-env\nMODE=prod\n", "first", "adopt", "test"), default);
            await store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(Ct);
        }
        var calls = new (string, object)[] { ("read_containers", new { }), ("read_container_facts", new { name = "demo-web-1" }), ("read_images", new { }), ("read_volumes", new { }), ("read_stack_detail", new { name = "demo", withNeeds = true }),
            ("read_load", new { }), ("read_updates", new { }), ("read_history", new { }), ("read_exceptions", new { name = "demo" }), ("read_cleanup", new { }) };
        foreach (var (tool, args) in calls)
        {
            var (error, text) = await w.CallAsync(tool, args);
            Assert.False(error, tool + ": " + text);
            foreach (var secret in new[] { FakeEngine.Secret, "postgres-host-value", "not-real", "TEST_SECRET", "SECRET=", "ready <b>now</b>", "EnvNames", "ComposeLabels", "image: nginx" })
                Assert.DoesNotContain(secret, text);
        }
        // the facts are there: state, image and mounts, and a container that does not exist is not found
        var (_, facts) = await w.CallAsync("read_container_facts", new { name = "demo-web-1" });
        Assert.Contains("demo-web-1", facts);
        Assert.Contains("running", facts);
        Assert.True((await w.CallAsync("read_container_facts", new { name = "no-such-1" })).Error);
        // an action's id is found by read_action; an unknown id is not
        Assert.True((await w.CallAsync("read_action", new { id = new string('0', 32) })).Error);
    }

    [Fact]
    public async Task The_routine_write_tools_of_decision_202_are_writes_that_do_not_destroy_and_ask_when_not_freed()
    {
        await using var w = await World.StartAsync();
        var all = await w.ToolsAsync(all: true);
        foreach (var name in new[] { "check_updates", "mark_event_seen", "pull_stack", "run_backup_test", "save_schedule", "adopt_stack" })
        {
            Assert.Contains(name, all.Keys);
            var hints = all[name].GetProperty("annotations");
            Assert.False(hints.GetProperty("readOnlyHint").GetBoolean(), name);
            Assert.False(hints.GetProperty("destructiveHint").GetBoolean(), name);
        }
        var (error, text) = await w.CallAsync("pull_stack", new { stack = "demo" });
        Assert.True(error);
        Assert.Contains("approval_needed", text);
        Assert.Empty(w.Engine.Writes());
    }

    [Fact]
    public async Task A_schedule_made_by_the_AI_must_name_a_stack_the_machine_knows()
    {
        await using var w = await World.StartAsync();
        // save_schedule may plan an update, so it asks even when a row frees it (decision 234); what it then does is the service's
        await w.FreeAsync("save_schedule");
        var (asked, askedText) = await w.CallAsync("save_schedule", new { name = "night", kind = "restart_stack", target = "demo", freq = "daily", hour = 3, minute = 0 });
        Assert.True(asked);
        Assert.Contains("approval_needed", askedText);
        var (unknown, unknownText) = await w.SaveAsync("night", "restart_stack", "no-such-stack", 3);
        Assert.True(unknown);
        Assert.Contains("schedule_target", unknownText);
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from schedules"));
        var (ok, okText) = await w.SaveAsync("night", "restart_stack", "demo", 3);
        Assert.False(ok, okText);
        Assert.Equal(1L, await w.Kit.ScalarAsync("select count(*) from schedules"));
        var (again, againText) = await w.SaveAsync("night", "check_updates", null, 4);
        Assert.True(again);
        Assert.Contains("schedule_name_taken", againText);
    }

    [Fact]
    public async Task The_stack_tools_are_routine_and_the_exception_and_cleanup_tools_are_marked_as_decision_202_says()
    {
        await using var w = await World.StartAsync();
        var all = await w.ToolsAsync(all: true);
        foreach (var name in new[] { "start_stack", "stop_stack", "restart_stack", "remove_exception", "check_updates", "mark_event_seen", "pull_stack", "run_backup_test", "save_schedule", "adopt_stack" })
        {
            var hints = all[name].GetProperty("annotations");
            Assert.False(hints.GetProperty("readOnlyHint").GetBoolean(), name);
            Assert.False(hints.GetProperty("destructiveHint").GetBoolean(), name);
        }
        foreach (var name in new[] { "run_cleanup", "grant_exception" })
        {
            var hints = all[name].GetProperty("annotations");
            Assert.False(hints.GetProperty("readOnlyHint").GetBoolean(), name);
            Assert.True(hints.GetProperty("destructiveHint").GetBoolean(), name);
            // the door's one question is the only one: no input of the tool asks again
            Assert.DoesNotContain(all[name].GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name), n => n.StartsWith("confirm", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Start_stop_and_restart_stack_refuse_a_core_stack_and_the_app_itself_even_when_freed()
    {
        await using var w = await World.StartAsync();
        foreach (var tool in new[] { "start_stack", "stop_stack", "restart_stack" }) await w.FreeAsync(tool);
        // stopping asks, whatever the row says (decision 234)
        var (stopping, stoppingText) = await w.CallAsync("stop_stack", new { stack = "caddy" });
        Assert.True(stopping);
        Assert.Contains("approval_needed", stoppingText);
        foreach (var tool in new[] { "start_stack", "restart_stack" })
            foreach (var stack in new[] { "caddy", "docker-app" })
            {
                var (error, text) = await w.CallAsync(tool, new { stack });
                Assert.True(error, tool + " " + stack);
                Assert.False(text.Contains("approval_needed"), tool + ": " + text);
                Assert.Contains("protected", text);
            }
        Assert.Empty(w.Engine.Writes());
        // a stack of the family runs as a job
        var (ok, okText) = await w.CallAsync("restart_stack", new { stack = "demo" });
        Assert.False(ok, okText);
        Assert.Equal("ok", await w.WaitForJobAsync(okText));
        // and a name that is no stack is invalid
        Assert.True((await w.CallAsync("restart_stack", new { stack = "../etc" })).Error);
    }

    [Fact]
    public async Task Run_cleanup_through_the_door_asks_the_person_even_when_a_row_frees_it_and_removes_nothing()
    {
        await using var w = await World.StartAsync();
        await w.FreeAsync("run_cleanup");
        await w.FreeAsync("grant_exception");
        var (error, text) = await w.CallAsync("run_cleanup", new { groups = new[] { "images", "cache" } });
        Assert.True(error);
        Assert.Contains("approval_needed", text);
        var (gError, gText) = await w.CallAsync("grant_exception", new { stack = "demo", kind = "port", value = "8080", target = "", readOnly = false, below = false, note = "" });
        Assert.True(gError);
        Assert.Contains("approval_needed", gText);
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from stack_exceptions"));
        Assert.True(w.Engine.HasImage(FakeEngine.DanglingId));
        Assert.Empty(w.Engine.Writes());
    }

    [Fact]
    public async Task The_labels_read_machine_backup_and_preview_stack_text_are_reads_and_forget_stack_is_destructive()
    {
        await using var w = await World.StartAsync();
        var all = await w.ToolsAsync(all: true);
        foreach (var read in new[] { "read_machine_backup", "preview_stack_text" })
        {
            Assert.True(all[read].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean(), read);
            Assert.False(all[read].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean(), read);
        }
        Assert.True(all["forget_stack"].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        Assert.False(all["forget_stack"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        // a read of the backup is no longer asked for approval
        var (error, text) = await w.CallAsync("read_machine_backup");
        Assert.False(error, text);
    }

    [Fact]
    public async Task A_tool_that_deletes_or_overwrites_is_never_routine_except_the_named_ones_that_keep_the_state_and_name_an_undo()
    {
        await using var w = await World.StartAsync();
        var all = await w.ToolsAsync(all: true);
        // decision 205 (the owner, 22 Dec): what overwrites but keeps the state before and has a one-button way back is routine with an undo; the rest stays dangerous
        string[] withUndo = ["restore_stack_version", "rollback_stack", "down_stack"];
        var risky = all.Keys.Where(n => new[] { "delete_", "remove_", "forget_", "uninstall_", "rollback_" }.Any(p => n.StartsWith(p, StringComparison.Ordinal)) || n == "restore_stack_version" || n == "continue_without_backup").Where(n => n != "remove_exception" && !withUndo.Contains(n)).ToList();   // remove_exception narrows what a stack may do: routine (decision 202)
        Assert.NotEmpty(risky);
        Assert.All(risky, n => Assert.True(all[n].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean(), n));
        Assert.Contains("rollback_stack_with_data", risky);
        Assert.Contains("continue_without_backup", risky);
        // the three routine ones name the same undo, a tool that changes something and takes one id
        Assert.All(withUndo, n => Assert.False(all[n].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean(), n));
        var services = w.Kit.App.Services;
        Assert.Equal(typeof(DockerApp.Deploy.UndoStackChange), services.GetRequiredService<DockerApp.Versions.RestoreStackVersion>().Info.Undo);
        Assert.Equal(typeof(DockerApp.Deploy.UndoStackChange), services.GetRequiredService<DockerApp.Deploy.RollbackStack>().Info.Undo);
        Assert.Equal(typeof(DockerApp.Deploy.UndoStackChange), services.GetRequiredService<DockerApp.Deploy.DownStack>().Info.Undo);
        Assert.Null(services.GetRequiredService<DockerApp.Install.UninstallApp>().Info.Undo);          // installing it again would not give the state before: dangerous, no undo
        Assert.Contains("undo_stack_change", all.Keys);
        // the restore_volume_copy stays routine: it only fills a free name
        Assert.False(all["restore_volume_copy"].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        // remove_app_source has no confirm input of its own
        Assert.DoesNotContain("confirm", all["remove_app_source"].GetProperty("inputSchema").GetProperty("properties").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task The_connect_page_offers_the_right_to_install_among_the_rights_of_the_hub()
    {
        await using var w = await World.StartAsync();
        var admin = await w.Kit.AddPersonAsync("Test Admin", "admin");
        var page = await w.Kit.Client.SendAsync(w.Kit.Get("/settings/connect", admin.Token), Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.Contains("want_hub_install", html);
        Assert.Contains("Apps aus dem Store installieren und verbinden", html);
    }

    [Fact]
    public async Task A_write_that_is_not_freed_asks_and_does_nothing_and_a_read_runs()
    {
        await using var w = await World.StartAsync();
        foreach (var (tool, args) in new (string, object)[] { ("restart_container", new { name = "demo-web-1" }), ("stop_container", new { name = "demo-web-1" }), ("start_container", new { name = "shop-api-1" }),
                     ("pull_image", new { id = FakeEngine.ImageId(1)[7..] }), ("copy_volume", new { name = "orphan" }), ("delete_volume", new { name = "orphan" }), ("update_stack", new { stack = "demo" }) })
        {
            var (error, text) = await w.CallAsync(tool, args);
            Assert.True(error, tool);
            Assert.Contains("approval_needed", text);
        }
        Assert.Empty(w.Engine.Writes());
        Assert.True(w.Engine.HasVolume("orphan"));
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from history"));
        Assert.False((await w.CallAsync("read_machine")).Error);
    }

    [Fact]
    public async Task A_freed_routine_tool_runs_without_a_statement_and_its_history_line_names_the_AI()
    {
        await using var w = await World.StartAsync();
        await w.FreeAsync("restart_container");
        var (error, text) = await w.CallAsync("restart_container", new { name = "demo-web-1" });
        Assert.False(error, text);
        Assert.Equal("ok", await w.WaitForJobAsync(text));
        Assert.Contains(w.Engine.Writes(), r => r.Contains("/containers/", StringComparison.Ordinal));

        Assert.Equal("ai", await w.Kit.ScalarAsync("select who_kind from history where action like 'container.%' order by id limit 1"));
        Assert.Equal("laptop", await w.Kit.ScalarAsync("select chat from history where action like 'container.%' order by id limit 1"));         // the client of the token
        var door = await w.Kit.AuditAsync("tool.call");
        Assert.Contains(door, l => l.Detail.Contains("tool=restart_container", StringComparison.Ordinal) && l.Detail.Contains("mode=freed", StringComparison.Ordinal) && l.Detail.Contains("result=ok", StringComparison.Ordinal));
        Assert.DoesNotContain(door, l => l.Detail.Contains("demo-web-1", StringComparison.Ordinal));                                      // never a value

        // what the person sees of it and may undo is on the base's page
        var page = await w.Kit.Client.SendAsync(w.Kit.Get("/settings/ai-activity", w.Session), Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Einen Container neu starten", html);                                                                  // the title of the tool (aitool.restart_container.title), the client and the result
        Assert.Contains("laptop", html);
        // and the history page shows it with the AI as the actor
        var history = await w.Kit.Client.SendAsync(w.Kit.Get("/history", w.Session), Ct);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
    }

    [Fact]
    public async Task A_dangerous_tool_is_not_freed_by_a_row_and_a_protected_target_is_refused_even_for_a_freed_routine_tool()
    {
        await using var w = await World.StartAsync();
        foreach (var tool in new[] { "remove_container", "remove_image" }) await w.FreeAsync(tool);                       // the page's service would refuse; the gate must not run it either
        var (rc, rcText) = await w.CallAsync("remove_container", new { name = "shop-api-1" });
        Assert.True(rc);
        Assert.Contains("approval_needed", rcText);
        var (ri, riText) = await w.CallAsync("remove_image", new { id = FakeEngine.DanglingId[7..] });
        Assert.True(ri);
        Assert.Contains("approval_needed", riText);
        // the tools that delete an app's data or database for good ask even when a row frees them, and nothing starts
        foreach (var tool in new[] { "remove_database", "uninstall_app_delete_data" }) await w.FreeAsync(tool);
        foreach (var tool in new[] { "remove_database", "uninstall_app_delete_data" })
        {
            var (error, text) = await w.CallAsync(tool, new { app = "demo" });
            Assert.True(error, tool);
            Assert.Contains("approval_needed", text);
        }
        // the one way a tool puts a core stack back asks even when a row frees it
        await w.FreeAsync("step_back_core_stack");
        var (back, backText) = await w.CallAsync("step_back_core_stack", new { stack = "caddy", version = 1 });
        Assert.True(back);
        Assert.Contains("approval_needed", backText);
        Assert.True(w.Engine.HasContainer("shop-api-1"));
        Assert.True(w.Engine.HasImage(FakeEngine.DanglingId));
        Assert.Empty(w.Engine.Writes());

        // the store catalog is a routine tool now (decision 204): not freed, the door asks
        var (pub, pubText) = await w.CallAsync("publish_catalog", new { dryRun = true });
        Assert.True(pub);
        Assert.Contains("approval_needed", pubText);
        Assert.Empty(w.Engine.Writes());

        // what sends something out, gives an app an address or starts a program from a text nobody reviewed asks too, even when a row frees it (decision 209)
        foreach (var (tool, args) in new (string, object)[] { ("save_stack_version", new { stack = "demo", compose = "services: {}" }), ("add_app_source", new { name = "n", url = "https://git.example.com/t/p" }),
                     ("set_stack_reach", new { stack = "demo", reach = "internet" }), ("set_stack_address", new { stack = "demo" }), ("install_app_from_source", new { app = "demo" }) })
        {
            await w.FreeAsync(tool);
            var (error, text) = await w.CallAsync(tool, args);
            Assert.True(error, tool);
            Assert.Contains("approval_needed", text);
        }
        Assert.Empty(w.Engine.Writes());

        // the core: freed tools still never touch it
        foreach (var tool in new[] { "update_stack", "update_stack_guarded", "stop_container", "restart_container", "start_container", "rollback_stack", "restore_stack_version" }) await w.FreeAsync(tool);
        // what takes another image or stops something asks first (decision 234), even when freed
        foreach (var (tool, args) in new (string, object)[] { ("update_stack", new { stack = "caddy" }), ("update_stack_guarded", new { stack = "caddy" }),
                     ("stop_container", new { name = "caddy-caddy-1" }), ("restore_stack_version", new { stack = "caddy", version = 1 }) })
        {
            var (error, text) = await w.CallAsync(tool, args);
            Assert.True(error, tool);
            Assert.Contains("approval_needed", text);
        }
        foreach (var (tool, args) in new (string, object)[] { ("restart_container", new { name = "caddy-caddy-1" }), ("start_container", new { name = "docker-app-app-1" }),
                     ("rollback_stack", new { stack = "caddy" }) })
        {
            var (error, text) = await w.CallAsync(tool, args);
            Assert.True(error, tool);
            Assert.False(text.Contains("approval_needed"), tool + ": " + text);
            Assert.True(text.Contains("protected") || text.Contains("back_needs_person"), tool + ": " + text);          // a way back of a core stack is a person's (decision 183)
        }
        // rollback and restore are routine with an undo now (decision 205): freed, the rules refuse the core. The way back WITH the data is dangerous: a row does not free it, the door asks first
        foreach (var (tool, args) in new (string, object)[] { ("rollback_stack_with_data", new { stack = "caddy" }) })
        {
            await w.FreeAsync(tool);
            var (error, text) = await w.CallAsync(tool, args);
            Assert.True(error, tool);
            Assert.Contains("approval_needed", text);
        }
        Assert.Empty(w.Engine.Writes());
    }

    [Fact]
    public async Task A_volume_is_never_deleted_without_its_copy_the_call_has_no_way_to_ask_for_that_and_the_door_asks_the_person()
    {
        await using var w = await World.StartAsync();
        await w.FreeAsync("delete_volume", "do_and_tell");

        // no field to go without the copy: the name is refused before anything runs
        var (skip, skipText) = await w.CallAsync("delete_volume", new { name = "orphan", copy = false });
        Assert.True(skip);
        Assert.Contains("invalid_arguments", skipText);
        Assert.True(w.Engine.HasVolume("orphan"));
        Assert.Empty(w.Engine.Writes());

        // deleting is dangerous: a row does not free it (not even do_and_tell), the door asks the person and nothing is done; restore_volume_copy stays routine
        var (error, text) = await w.CallAsync("delete_volume", new { name = "orphan" });
        Assert.True(error);
        Assert.Contains("approval_needed", text);
        Assert.True(w.Engine.HasVolume("orphan"));
        Assert.Empty(w.Engine.Writes());
    }

    [Fact]
    public async Task What_a_tool_shows_has_the_secrets_of_the_stack_hidden_and_says_how_many_while_the_persons_page_shows_the_text()
    {
        await using var w = await World.StartAsync();
        const string pass = "correct-horse-battery";
        var store = w.Kit.App.Services.GetRequiredService<DockerApp.Stacks.StackStore>();
        var db = w.Kit.App.Services.GetRequiredService<DataSources>().Write;
        const string compose = "services:\n  web:\n    image: nginx:1.27\n    command: serve --login " + pass + "\n";
        await using (var tx = await SqlTx.BeginAsync(db, Ct))
        {
            var id = await store.CreateAsync(tx, new DockerApp.Stacks.NewStack("demo", "family"), default);
            await store.AddVersionAsync(tx, id, new DockerApp.Stacks.NewVersion(compose, "ADMIN_LOGIN=" + pass + "\nMODE=prod\n", "first", "adopt", "test"), default);
            await store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(Ct);
        }
        w.Engine.LogExtra = "started with " + pass + " and TOKEN=abcdef123456";
        await w.FreeAsync("preview_stack_text");

        var (logsError, logs) = await w.CallAsync("container_logs", new { name = "demo-web-1", lines = 50 });
        Assert.False(logsError, logs);
        Assert.DoesNotContain(pass, logs);
        Assert.DoesNotContain("abcdef123456", logs);
        Assert.Contains("started with *** and TOKEN ***", logs);
        Assert.Equal(2, JsonDocument.Parse(logs).RootElement.GetProperty("masked").GetInt32());

        var (previewError, preview) = await w.CallAsync("preview_stack_text", new { stack = "demo", compose = compose + "    environment:\n      - API_KEY=zzzzzz-key-1\n" });
        Assert.False(previewError, preview);
        Assert.DoesNotContain(pass, preview);
        Assert.DoesNotContain("zzzzzz-key-1", preview);
        Assert.Contains("serve --login ***", preview);
        Assert.True(JsonDocument.Parse(preview).RootElement.GetProperty("masked").GetInt32() > 0);

        // the person's own call shows the text as it is, with no count
        await using var scope = w.Kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<Base.Service.RequestScope>();
        request.Enter();
        await request.ResolveCallerAsync(w.Session, Ct);
        var own = await request.Run(scope.ServiceProvider.GetRequiredService<DockerApp.Versions.PreviewStackText>(), new DockerApp.Deploy.StackTextInput("demo", compose), Ct);
        Assert.True(own.Ok, own.Error?.Code);
        Assert.Contains(pass, own.Value!.Compose);
        Assert.Null(own.Value.Masked);
    }

    [Fact]
    public async Task A_model_cannot_read_a_secret_through_the_tools()
    {
        await using var w = await World.StartAsync();
        foreach (var (tool, args) in new (string, object)[] { ("read_machine", new { }), ("container_logs", new { name = "demo-web-1", lines = 50 }), ("list_stacks", new { }), ("read_databases", new { }) })
        {
            var (error, text) = await w.CallAsync(tool, args);
            Assert.DoesNotContain(FakeEngine.Secret, text);
            Assert.DoesNotContain("postgres-host-value", text);                                                               // not even an environment value that is no secret: only names exist in the app's memory
            if (tool != "read_databases") Assert.False(error, tool + ": " + text);
        }
        // the logs of a protected container are never given to a tool
        var (denied, deniedText) = await w.CallAsync("container_logs", new { name = "caddy-caddy-1", lines = 5 });
        Assert.True(denied);
        Assert.Contains("protected", deniedText);
    }

    [Fact]
    public async Task What_only_a_person_may_do_is_unknown_to_the_door_even_when_asked_by_name()
    {
        await using var w = await World.StartAsync();
        foreach (var name in new[] { "delete_volume_by_person", "start_action" })
        {
            var (error, text) = await w.CallAsync(name, new { });
            Assert.True(error, name);
            Assert.Contains("unknown_tool", text);
        }
        Assert.Empty(w.Engine.Writes());
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from stack_exceptions"));
    }
}
