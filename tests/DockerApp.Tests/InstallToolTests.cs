using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using DockerApp.Machine;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// Slice 4b (decision 204): the AI installs, takes in and adds a foreign app like a person. What the catalogue says of each new tool (a read is read only, the two that replace or start a program are destructive), that an install's answer
/// is not found for an id nobody has, that the Dangerous ones ask at the door even when a row frees them, and that the merged log is hidden like container_logs. Needs the test database (BASE_TEST_DB).
/// </summary>
public class InstallToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class World : IAsyncDisposable
    {
        public required FakeEngine Engine;
        public required AppKit Kit;
        public required Guid Person;
        public required string Session, Token;

        public static async Task<World> StartAsync()
        {
            var engine = new FakeEngine();
            var kit = await AppKit.StartAsync(background: false, more: b =>
            {
                b.Configuration["DOCKER_SOCKET"] = engine.Path;
                b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
                b.Configuration["DOCKER_PROTECTED"] = "caddy";
            });
            var owner = await kit.AddPersonAsync("Test Owner", "owner");
            await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(Ct);
            var data = kit.App.Services.GetRequiredService<DataSources>().Write;
            await using var tx = await SqlTx.BeginAsync(data, Ct);
            var made = (await new AccessTokenStore(data).CreateAsync(tx, owner.Id, owner.Id, "laptop", 30, false, DateTimeOffset.UtcNow, Ct))!;
            await tx.CommitAsync(Ct);
            engine.Clear();
            return new World { Engine = engine, Kit = kit, Person = owner.Id, Session = owner.Token, Token = made.Token };
        }

        public async Task<(bool Error, string Text)> CallAsync(string tool, object? arguments = null)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new { name = tool, arguments = arguments ?? new { } } });
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
            var res = await Kit.Client.SendAsync(req, Ct);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var reply = JsonDocument.Parse(await res.Content.ReadAsStringAsync(Ct)).RootElement;
            if (reply.TryGetProperty("error", out var rpc)) return (true, rpc.ToString());
            var result = reply.GetProperty("result");
            return (result.GetProperty("isError").GetBoolean(), result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        public async Task<Dictionary<string, JsonElement>> ToolsAsync()
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/list", ["params"] = new { all = true } });
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
            var res = await Kit.Client.SendAsync(req, Ct);
            return JsonDocument.Parse(await res.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
        }

        public async Task FreeAsync(string tool) =>
            await Kit.ScalarAsync($"insert into freed_tools (user_id, tool, mode, freed_at) values ('{Person}', '{tool}', 'free', now()) returning 1");

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            await Engine.DisposeAsync();
        }
    }

    private static bool Hint(Dictionary<string, JsonElement> tools, string tool, string hint) => tools[tool].GetProperty("annotations").GetProperty(hint).GetBoolean();

    [Fact]
    public async Task The_catalogue_marks_the_new_reads_read_only_and_what_replaces_publishes_or_starts_a_program_as_destructive()
    {
        await using var w = await World.StartAsync();
        var tools = await w.ToolsAsync();
        foreach (var read in new[] { "read_install_plan", "read_take_in_plan", "preview_start_foreign", "read_merged_logs" })
        {
            Assert.True(tools.ContainsKey(read), read);
            Assert.True(Hint(tools, read, "readOnlyHint"), read);
            Assert.False(Hint(tools, read, "destructiveHint"), read);
        }
        foreach (var danger in new[] { "take_over_stack", "start_foreign", "install_app_from_source" })
        {
            Assert.True(Hint(tools, danger, "destructiveHint"), danger);
            Assert.False(Hint(tools, danger, "readOnlyHint"), danger);
        }
        // routine, and an execute step that is not a read: they change or spend something, so they are not marked read only
        foreach (var routine in new[] { "answer_install", "install_app", "reinstall_app", "connect_app", "publish_catalog", "review_foreign" })
        {
            Assert.True(tools.ContainsKey(routine), routine);
            Assert.False(Hint(tools, routine, "destructiveHint"), routine);
            Assert.False(Hint(tools, routine, "readOnlyHint"), routine);
        }
        // the person's own services and the duplicate of install_app are no tools; there is no second take-over tool
        foreach (var never in new[] { "start_install", "take_into_store", "answer_install_by_person", "start_foreign_by_person", "read_merged_logs_by_person" }) Assert.DoesNotContain(never, tools.Keys);
    }

    [Fact]
    public async Task An_answer_to_an_install_nobody_started_is_not_found()
    {
        await using var w = await World.StartAsync();
        await w.FreeAsync("answer_install");          // it goes out, so the door asks all the same (decision 234)
        Assert.Contains("approval_needed", (await w.CallAsync("answer_install", new { id = new string('0', 32), reach = "home" })).Text);
        var answered = await AiCall.RunAsync<DockerApp.Install.AnswerInstall, DockerApp.Install.AnswerInstallInput, Base.Service.None>(w.Kit, w.Session, new(new string('0', 32), null, "home"));
        Assert.Equal("not_found", answered.Error!.Code);
        var bad = await AiCall.RunAsync<DockerApp.Install.AnswerInstall, DockerApp.Install.AnswerInstallInput, Base.Service.None>(w.Kit, w.Session, new("nope", null, "home"));
        Assert.Equal("not_found", bad.Error!.Code);
    }

    [Fact]
    public async Task The_take_over_and_the_foreign_start_ask_at_the_door_even_when_a_row_frees_them_and_nothing_is_made()
    {
        await using var w = await World.StartAsync();
        foreach (var tool in new[] { "take_over_stack", "start_foreign" }) await w.FreeAsync(tool);
        var (taken, takenText) = await w.CallAsync("take_over_stack", new { stack = "demo" });
        Assert.True(taken);
        Assert.Contains("approval_needed", takenText);
        var (started, startedText) = await w.CallAsync("start_foreign", new { name = "other-tool", compose = "services:\n  web:\n    image: registry.example.com/other:7\n", env = "" });
        Assert.True(started);
        Assert.Contains("approval_needed", startedText);
        Assert.Contains("registry.example.com/other:7", startedText);                                                    // the question names the file's images
        Assert.Equal(0L, await w.Kit.ScalarAsync("select count(*) from stacks"));
    }

    [Fact]
    public async Task The_merged_log_hides_what_a_stack_keeps_secret_and_leaves_a_protected_container_out()
    {
        await using var w = await World.StartAsync();
        w.Engine.LogExtra = "started with not-real-env done";
        var store = w.Kit.App.Services.GetRequiredService<DockerApp.Stacks.StackStore>();
        var db = w.Kit.App.Services.GetRequiredService<DataSources>().Write;
        await using (var tx = await SqlTx.BeginAsync(db, Ct))
        {
            var id = await store.CreateAsync(tx, new DockerApp.Stacks.NewStack("demo", "family"), default);
            await store.AddVersionAsync(tx, id, new DockerApp.Stacks.NewVersion("services:\n  web:\n    image: nginx:1.27\n", "TEST_SECRET=not-real-env\nMODE=prod\n", "first", "adopt", "test"), default);
            await store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(Ct);
        }
        var (error, text) = await w.CallAsync("read_merged_logs", new { names = new[] { "demo-web-1", "demo-db-1", "caddy-caddy-1" } });
        Assert.False(error, text);
        Assert.Contains("demo-web-1", text);
        Assert.DoesNotContain("not-real-env", text);
        Assert.DoesNotContain("caddy-caddy-1", text);
        Assert.Contains("***", text);
        Assert.True((await w.CallAsync("read_merged_logs", new { names = new[] { "demo-web-1" } })).Error);                // two at least
    }
}
