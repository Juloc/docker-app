using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using DockerApp.Images;
using DockerApp.Install;
using DockerApp.Stacks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>Image builds against the stand-in engine (decision 208). Needs the test database (BASE_TEST_DB).</summary>
public class ImageBuildTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Made = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    /// <summary>The build calls of the engine, answered by the test: a build waits for <see cref="Go"/> when it is held.</summary>
    private sealed class Builder
    {
        public readonly ConcurrentQueue<string> Calls = new();
        public readonly ConcurrentDictionary<string, string> Tags = new();
        public TaskCompletionSource? Go;
        public bool CanLimit = true;
        public int Running, Most;

        public async Task<bool> HandleAsync(HttpContext c, string path)
        {
            var query = c.Request.Query;
            var method = c.Request.Method;
            if (method == "GET" && path == "/info") { await Json(c, new { NCPU = 4, MemTotal = 8L << 30, MemoryLimit = CanLimit }); return true; }
            if (method == "GET" && path.StartsWith("/images/") && path.EndsWith("/json") && path != "/images/json" && !path.StartsWith("/images/sha256"))
            {
                var reference = Uri.UnescapeDataString(path["/images/".Length..^"/json".Length]);
                if (Tags.TryGetValue(reference, out var id)) await Json(c, new { Id = id, Size = 1234 });
                else await Json(c, new { message = "no such image" }, 404);
                return true;
            }
            if (method == "POST" && path == "/build")
            {
                Calls.Enqueue("build " + c.Request.QueryString);
                await c.Request.Body.CopyToAsync(Stream.Null);
                var now = Interlocked.Increment(ref Running);
                Most = Math.Max(Most, now);
                try
                {
                    c.Response.ContentType = "application/json";
                    await Line(c, new { stream = "Step 1/3 : FROM scratch\n" });
                    await Line(c, new { stream = "Step 2/3 : LABEL x\n" });
                    await Line(c, new { stream = "Step 3/3 : RUN echo\nAPI_KEY=abcdef123456\n" });
                    if (Go is { } hold) await hold.Task.WaitAsync(c.RequestAborted);
                    await Line(c, new { aux = new { ID = Made } });
                }
                catch (OperationCanceledException) { Calls.Enqueue("gone"); }
                finally { Interlocked.Decrement(ref Running); }
                return true;
            }
            if (method == "POST" && path.EndsWith("/tag")) { Calls.Enqueue("tag " + query["repo"] + ":" + query["tag"]); Tags[query["repo"] + ":" + query["tag"]] = Made; c.Response.StatusCode = 201; return true; }
            if (method == "GET" && path == "/containers/json" && query.ContainsKey("filters")) { Calls.Enqueue("sweep " + query["filters"]); await Json(c, new[] { new { Id = new string('b', 64) } }); return true; }
            if (method == "GET" && path == "/images/json" && query.ContainsKey("filters")) { await Json(c, Array.Empty<object>()); return true; }
            if (method == "DELETE" && path.StartsWith("/containers/" + new string('b', 64))) { Calls.Enqueue("removed"); c.Response.StatusCode = 204; return true; }
            return false;
        }

        private static async Task Line(HttpContext c, object o)
        {
            await c.Response.WriteAsync(JsonSerializer.Serialize(o) + "\n");
            await c.Response.Body.FlushAsync();
        }

        private static Task Json(HttpContext c, object body, int status = 200)
        {
            c.Response.StatusCode = status;
            c.Response.ContentType = "application/json";
            return c.Response.WriteAsync(JsonSerializer.Serialize(body));
        }
    }

    private sealed class World : IAsyncDisposable
    {
        public required FakeEngine Engine;
        public required Builder Builder;
        public required AppKit Kit;
        public required Guid Person;
        public required string Token, Data;

        public BuildDesk Desk => Kit.App.Services.GetRequiredService<BuildDesk>();
        public BuildStore Store => Kit.App.Services.GetRequiredService<BuildStore>();

        public static async Task<World> StartAsync(TimeSpan? time = null, FakeForge? forge = null)
        {
            var data = Directory.CreateTempSubdirectory("builds").FullName;
            var engine = new FakeEngine();
            var builder = new Builder();
            engine.Extra = builder.HandleAsync;
            var kit = await AppKit.StartAsync(background: false, more: b =>
            {
                b.Configuration["DOCKER_SOCKET"] = engine.Path;
                b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
                b.Configuration["DOCKER_PROTECTED"] = "caddy";
                b.Configuration["BASE_DATA"] = data;
                if (time is { } t) b.Services.AddSingleton(BuildLimits.Default with { Time = t });
                if (forge is not null)
                {
                    b.Services.AddSingleton<IHttpClientFactory>(forge);
                    b.Services.AddSingleton<ISourceResolver>(new FakeResolver());
                }
            });
            var owner = await kit.AddPersonAsync("Test Owner", "owner");
            var db = kit.App.Services.GetRequiredService<DataSources>().Write;
            await using var tx = await SqlTx.BeginAsync(db, Ct);
            var made = (await new AccessTokenStore(db).CreateAsync(tx, owner.Id, owner.Id, "laptop", 30, false, DateTimeOffset.UtcNow, Ct))!;
            await tx.CommitAsync(Ct);
            return new World { Engine = engine, Builder = builder, Kit = kit, Person = owner.Id, Token = made.Token, Data = data };
        }

        public Task<RecipeRow> RecipeAsync(string name, string dockerfile = "FROM scratch\nRUN echo\n") => RecipeAsync(new RecipeInput(name, "text", Dockerfile: dockerfile));

        public async Task<RecipeRow> RecipeAsync(RecipeInput input)
        {
            var db = Kit.App.Services.GetRequiredService<DataSources>().Write;
            await using var tx = await SqlTx.BeginAsync(db, Ct);
            var id = await Store.InsertAsync(tx, BuildRules.Check(input).Value!, "Test Owner", "person", Ct);
            var row = (await Store.FindAsync(tx, id, Ct))!;
            await tx.CommitAsync(Ct);
            return row;
        }

        public Task<Base.Core.Result<BuildStarted>> BuildAsync(RecipeRow r, string? revision = null) =>
            Desk.StartAsync(new Actor("person", "Test Owner", null), Person, r.Id, revision ?? BuildRules.Revision(r), Ct);

        public async Task<(BuildRow Build, string Log)> LastAsync(RecipeRow r)
        {
            var db = Kit.App.Services.GetRequiredService<DataSources>().Write;
            await using var tx = await SqlTx.BeginAsync(db, Ct);
            var build = (await Store.LastAsync(tx, r.Id, Ct))!;
            return (build, string.Join('\n', (await Store.LogAsync(tx, build.Id, Ct)).Select(l => l.Text)));
        }

        public async Task UntilAsync(Func<bool> ready)
        {
            for (var i = 0; i < 200 && !ready(); i++) await Task.Delay(25, Ct);
            Assert.True(ready());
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

        public async Task<(bool Error, string Text)> CallAsync(string tool, object arguments)
        {
            var result = (await RpcAsync("tools/call", new { name = tool, arguments })).GetProperty("result");
            return (result.GetProperty("isError").GetBoolean(), result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        public async ValueTask DisposeAsync()
        {
            Builder.Go?.TrySetResult();
            await Desk.Idle.WaitAsync(TimeSpan.FromSeconds(20), CancellationToken.None);
            await Kit.DisposeAsync();
            await Engine.DisposeAsync();
            Directory.Delete(Data, true);
        }
    }

    [Fact]
    public async Task Builds_run_one_at_a_time_in_order_under_limits_and_are_tagged_at_the_end()
    {
        await using var w = await World.StartAsync();
        var one = await w.RecipeAsync("one-tool");
        var two = await w.RecipeAsync("two-tool");
        w.Builder.Go = new();
        var first = await w.BuildAsync(one);
        Assert.Equal("running", first.Value.State);
        await w.UntilAsync(() => w.Builder.Running == 1);
        Assert.Equal("queued", (await w.BuildAsync(two)).Value.State);
        Assert.Equal("build_running", (await w.BuildAsync(one)).Error!.Code);
        Assert.Equal("queued", (await w.LastAsync(two)).Build.State);
        w.Builder.Go.SetResult();
        await w.Desk.Idle;

        Assert.Equal(1, w.Builder.Most);
        var (build, log) = await w.LastAsync(one);
        Assert.Equal(("ok", Made, 1234L), (build.State, build.ImageId, build.Size));
        Assert.Equal("ok", (await w.LastAsync(two)).Build.State);
        Assert.Equal(["tag one-tool:latest", "tag two-tool:latest"], w.Builder.Calls.Where(c => c.StartsWith("tag")));
        var query = w.Builder.Calls.First(c => c.StartsWith("build"));
        foreach (var part in new[] { "version=1", "memory=2147483648", "memswap=2147483648", "cpushares=256", "forcerm=1", "networkmode=bridge" }) Assert.Contains(part, query);
        Assert.DoesNotContain("buildargs", query);
        Assert.DoesNotContain("abcdef123456", log);
        Assert.Contains("Step 2/2 : RUN echo", log);
        Assert.Empty(Directory.GetFiles(Path.Combine(w.Data, "builds")));
        Assert.Equal("ok", await w.Kit.ScalarAsync($"select outcome from job_runs where id = {build.Job}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_build_that_is_stopped_or_takes_too_long_leaves_nothing(bool timeout)
    {
        await using var w = await World.StartAsync(timeout ? TimeSpan.FromSeconds(2) : null);
        var r = await w.RecipeAsync("slow-tool");
        w.Builder.Go = new();
        await w.BuildAsync(r);
        if (!timeout)
        {
            await w.UntilAsync(() => w.Builder.Running == 1);
            Assert.Equal("stopping", (await w.Desk.StopAsync(r.Id, Ct)).Value.State);
        }
        await w.Desk.Idle.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        var build = (await w.LastAsync(r)).Build;
        Assert.Equal(timeout ? ("failed", "timeout", "build") : ("stopped", null, "build"), (build.State, build.Code, build.Step));
        await w.UntilAsync(() => w.Builder.Calls.Contains("gone"));
        Assert.Contains("removed", w.Builder.Calls);
        Assert.Contains(w.Builder.Calls, c => c.StartsWith("sweep") && c.Contains("io.juloc.docker.build=" + build.Id));
        Assert.DoesNotContain(w.Builder.Calls, c => c.StartsWith("tag"));
        Assert.Equal("build_not_running", (await w.Desk.StopAsync(r.Id, Ct)).Error!.Code);
    }

    [Fact]
    public async Task A_tag_that_something_else_uses_is_refused_until_the_image_there_is_the_recipes_own()
    {
        await using var w = await World.StartAsync();
        w.Engine.AddProject("web", "app", "running", image: "web-tool:latest");
        var used = await w.RecipeAsync("web-tool");
        Assert.Equal("tag_in_use", (await w.BuildAsync(used)).Error!.Code);
        Assert.Equal("tag_protected", (await w.BuildAsync(await w.RecipeAsync("docker-app-app"))).Error!.Code);

        // a kept stack names it, though nothing runs it
        await w.Kit.ScalarAsync("""
            with s as (insert into stacks (id, name, kind) values (gen_random_uuid(), 'kept', 'foreign') returning id),
                 v as (insert into stack_versions (id, stack_id, version, compose, note, author_kind, author_id) select gen_random_uuid(), id, 1, E'services:\n  a:\n    image: kept-tool\n', '', 'person', 'x' from s returning stack_id)
            update stacks set current_version = 1 where id = (select stack_id from v) returning 1
            """);
        await w.Kit.ScalarAsync("update stacks set current_version = 1 where name = 'kept' returning 1");
        var kept = await w.RecipeAsync("kept-tool");
        Assert.Equal("tag_in_use", (await w.BuildAsync(kept)).Error!.Code);

        // built once by the recipe itself: the next build may write it again, though a container runs it
        var own = await w.RecipeAsync("own-tool");
        await w.BuildAsync(own);
        await w.Desk.Idle;
        w.Engine.AddProject("mine", "app", "running", image: "own-tool:latest");
        Assert.True((await w.BuildAsync(own)).Ok);
        await w.Desk.Idle;
        w.Builder.Tags["own-tool:latest"] = "sha256:" + new string('c', 64);
        Assert.Equal("tag_in_use", (await w.BuildAsync(own)).Error!.Code);

        Assert.Equal("recipe_changed", (await w.BuildAsync(own, "0000000000000000")).Error!.Code);

        // a deleted recipe that is put back still knows which image came from it
        var db = w.Kit.App.Services.GetRequiredService<DataSources>().Write;
        await using (var tx = await SqlTx.BeginAsync(db, Ct))
        {
            var built = await w.Store.BuiltAsync(tx, own.Id, Ct);
            await w.Store.DeleteAsync(tx, own.Id, Ct);
            await w.Store.RestoreAsync(tx, own, built, Ct);
            Assert.Equal(built.Count, (await w.Store.BuiltAsync(tx, own.Id, Ct)).Count);
            await tx.CommitAsync(Ct);
        }
        w.Builder.CanLimit = false;
        Assert.Equal("build_no_limits", (await w.BuildAsync(await w.RecipeAsync("free-tool"))).Error!.Code);
    }

    [Fact]
    public async Task A_build_found_running_at_the_start_is_interrupted_and_its_leftovers_removed()
    {
        await using var w = await World.StartAsync();
        var r = await w.RecipeAsync("left-tool");
        await w.Kit.ScalarAsync($"insert into image_builds (recipe_id, image, state, actor_kind, actor) values ('{r.Id}', 'left-tool:latest', 'running', 'person', 'x') returning 1");

        var left = await w.Desk.MarkInterruptedAsync(Ct);
        await w.Desk.SweepAsync(left, Ct);

        Assert.Equal(("interrupted", "interrupted"), ((await w.LastAsync(r)).Build.State, (await w.LastAsync(r)).Build.Code));
        Assert.Contains("removed", w.Builder.Calls);
    }

    [Fact]
    public async Task A_recipe_of_a_github_folder_fetches_it_without_a_token_and_the_question_names_its_base_image()
    {
        var forge = new FakeForge();
        forge.Zip("https://github.com/example/tools/archive/refs/heads/main.zip", ("tools-main/box/Dockerfile", "FROM alpine:3\nCOPY run.sh /\n"), ("tools-main/box/run.sh", "echo"));
        forge.Routes["https://raw.githubusercontent.com/example/tools/main/box/Dockerfile"] = () => FakeForge.Ok("FROM alpine:3\n"u8.ToArray());
        await using var w = await World.StartAsync(forge: forge);
        var saved = await w.RecipeAsync(new RecipeInput("box-tool", "github", Url: "https://github.com/example/tools", Folder: "box"));

        var asked = await w.CallAsync("build_image", new { id = saved.Id, revision = BuildRules.Revision(saved) });
        Assert.Contains("approval_needed", asked.Text);
        Assert.Contains("alpine:3", asked.Text);
        Assert.Contains("github.com/example/tools", asked.Text);

        Assert.True((await w.BuildAsync(saved)).Ok);
        await w.Desk.Idle;
        var (build, log) = await w.LastAsync(saved);
        Assert.Equal("ok", build.State);
        Assert.Contains("Fetching https://github.com/example/tools (branch main, folder box)", log);
        Assert.All(forge.Requests, r => Assert.Equal("", r.Auth));

        var gone = await w.RecipeAsync(new RecipeInput("gone-tool", "github", Url: "https://github.com/example/gone"));
        await w.BuildAsync(gone);
        await w.Desk.Idle;
        Assert.Equal(("failed", "fetch_failed", "fetch"), ((await w.LastAsync(gone)).Build.State, (await w.LastAsync(gone)).Build.Code, (await w.LastAsync(gone)).Build.Step));
    }

    [Fact]
    public async Task The_tools_are_marked_an_ai_recipe_says_so_and_a_build_through_the_door_asks_first()
    {
        await using var w = await World.StartAsync();
        var tools = (await w.RpcAsync("tools/list", new { all = true })).GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
        bool Hint(string tool, string hint) => tools[tool].GetProperty("annotations").GetProperty(hint).GetBoolean();
        foreach (var read in new[] { "read_image_recipes", "read_image_build" }) Assert.True(Hint(read, "readOnlyHint"));
        foreach (var routine in new[] { "save_image_recipe", "stop_image_build" }) Assert.False(Hint(routine, "readOnlyHint") || Hint(routine, "destructiveHint"));
        foreach (var dangerous in new[] { "build_image", "delete_image_recipe" }) Assert.True(Hint(dangerous, "destructiveHint"));
        Assert.DoesNotContain("preview_build_image", tools.Keys);
        Assert.DoesNotContain("restore_image_recipe", tools.Keys);

        await w.Kit.ScalarAsync($"insert into freed_tools (user_id, tool, mode, freed_at) values ('{w.Person}', 'save_image_recipe', 'free', now()) returning 1");
        var saved = await w.CallAsync("save_image_recipe", new { name = "ai-tool", source = "text", dockerfile = "FROM debian:13-slim\nENV API_KEY=abcdef123456\n" });
        Assert.False(saved.Error, saved.Text);
        var recipe = JsonDocument.Parse(saved.Text).RootElement;
        var list = await w.CallAsync("read_image_recipes", new { });
        Assert.Contains("\"madeByAi\":true", list.Text);
        Assert.DoesNotContain("abcdef123456", list.Text);

        var asked = await w.CallAsync("build_image", new { id = recipe.GetProperty("id").GetString(), revision = recipe.GetProperty("revision").GetString() });
        Assert.True(asked.Error);
        Assert.Contains("approval_needed", asked.Text);
        Assert.Contains("debian:13-slim", asked.Text);
        Assert.Empty(w.Builder.Calls);
    }
}
