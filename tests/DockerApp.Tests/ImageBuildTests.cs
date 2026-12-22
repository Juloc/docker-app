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
    /// <summary>The id of the image the n-th build of a test makes.</summary>
    private static string Made(int n) => "sha256:" + new string('a', 62) + n.ToString("x2");

    /// <summary>The build calls of the engine, answered by the test: a build waits for <see cref="Go"/> when it is held.</summary>
    private sealed class Builder
    {
        public readonly ConcurrentQueue<string> Calls = new();
        public readonly ConcurrentDictionary<string, string> Tags = new();
        public TaskCompletionSource? Go;
        public bool CanLimit = true;
        private string _last = "";
        public int Running, Most, Built;

        public async Task<bool> HandleAsync(HttpContext c, string path)
        {
            var query = c.Request.Query;
            var method = c.Request.Method;
            if (method == "GET" && path == "/info") { await Json(c, new { NCPU = 4, MemTotal = 8L << 30, MemoryLimit = CanLimit }); return true; }
            if (method == "GET" && path.StartsWith("/images/sha256") && path.EndsWith("/json"))
            {
                var id = Uri.UnescapeDataString(path["/images/".Length..^"/json".Length]);
                await Json(c, new { Id = id, RepoTags = Tags.Where(t => t.Value == id).Select(t => t.Key).ToArray() });
                return true;
            }
            if (method == "DELETE" && path.StartsWith("/images/sha256")) { Calls.Enqueue("rmi " + Uri.UnescapeDataString(path["/images/".Length..])); await Json(c, Array.Empty<object>()); return true; }
            if (method == "GET" && path.StartsWith("/images/") && path.EndsWith("/json") && path != "/images/json")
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
                var made = Made(Interlocked.Increment(ref Built));
                _last = made;
                var now = Interlocked.Increment(ref Running);
                Most = Math.Max(Most, now);
                try
                {
                    c.Response.ContentType = "application/json";
                    await Line(c, new { stream = "Step 1/3 : FROM scratch\n" });
                    await Line(c, new { stream = "Step 2/3 : LABEL x\n" });
                    await Line(c, new { stream = "Step 3/3 : RUN echo\nAPI_KEY=abcdef123456\n" });
                    if (Go is { } hold) await hold.Task.WaitAsync(c.RequestAborted);
                    await Line(c, new { aux = new { ID = made } });
                }
                catch (OperationCanceledException) { Calls.Enqueue("gone"); }
                finally { Interlocked.Decrement(ref Running); }
                return true;
            }
            if (method == "POST" && path.EndsWith("/tag")) { Calls.Enqueue("tag " + query["repo"] + ":" + query["tag"]); Tags[query["repo"] + ":" + query["tag"]] = _last; c.Response.StatusCode = 201; return true; }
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
        Assert.Equal(("ok", Made(1), 1234L), (build.State, build.ImageId, build.Size));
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
        var older = (await w.LastAsync(own)).Build.ImageId!;
        w.Engine.AddProject("mine", "app", "running", image: "own-tool:latest");
        Assert.True((await w.BuildAsync(own)).Ok);
        await w.Desk.Idle;
        // the tag moved on: the image of the build before has no name any more and goes
        Assert.Contains("rmi " + older, w.Builder.Calls);
        Assert.DoesNotContain("rmi " + (await w.LastAsync(own)).Build.ImageId, w.Builder.Calls);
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
    public async Task A_save_keeps_the_text_before_and_its_undo_brings_it_back_until_the_recipe_moved_on()
    {
        await using var w = await World.StartAsync();
        foreach (var tool in new[] { "save_image_recipe", "undo_image_recipe" }) await w.Kit.ScalarAsync($"insert into freed_tools (user_id, tool, mode, freed_at) values ('{w.Person}', '{tool}', 'free', now()) returning 1");
        async Task<JsonElement> Save(string? id, string dockerfile) => JsonDocument.Parse((await w.CallAsync("save_image_recipe", new { id, name = "kept-text", source = "text", dockerfile })).Text).RootElement.Clone();
        async Task<string> Text() => JsonDocument.Parse((await w.CallAsync("read_image_recipes", new { })).Text).RootElement.GetProperty("recipes")[0].GetProperty("dockerfile").GetString()!;

        var made = await Save(null, "FROM a\n");
        var recipe = made.GetProperty("recipe").GetString();
        var second = await Save(recipe, "FROM b\n");
        var third = await Save(recipe, "FROM c\n");

        var late = await w.CallAsync("undo_image_recipe", second.GetProperty("id").GetString()!);
        Assert.Contains("changed_since", late.Text);
        Assert.False((await w.CallAsync("undo_image_recipe", new { id = third.GetProperty("id").GetString() })).Error);
        Assert.Equal("FROM b\n", await Text());
        // the save that made the recipe is taken back by removing it
        var other = await w.CallAsync("save_image_recipe", new { name = "new-one", source = "text", dockerfile = "FROM a\n" });
        Assert.False((await w.CallAsync("undo_image_recipe", new { id = JsonDocument.Parse(other.Text).RootElement.GetProperty("id").GetString() })).Error);
        Assert.DoesNotContain("new-one", (await w.CallAsync("read_image_recipes", new { })).Text);

        // only the newest earlier texts stay
        for (var i = 0; i < BuildStore.KeepRevisions + 3; i++) await Save(recipe, "FROM n" + i + "\n");
        Assert.Equal((long)BuildStore.KeepRevisions, await w.Kit.ScalarAsync("select count(*) from image_recipe_revisions"));
    }

    [Fact]
    public async Task The_images_table_holds_own_and_pulled_images_together_and_the_recipe_pages_work_without_script()
    {
        await using var w = await World.StartAsync();
        await w.Kit.App.Services.GetRequiredService<DockerApp.MachineSnapshot>().RefreshAsync(Ct);
        var owner = await w.Kit.AddPersonAsync("Test Admin", "owner");
        async Task<string> Get(string url)
        {
            var res = await w.Kit.Client.SendAsync(w.Kit.Get(url, owner.Token), Ct);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            return await res.Content.ReadAsStringAsync(Ct);
        }

        var made = await w.Kit.Client.SendAsync(w.Kit.Post("/images/recipes/new", owner.Token, ("name", "my-tool"), ("tag", ""), ("source", "text"), ("dockerfile", "FROM debian:13-slim\n"), ("do", "save")), Ct);
        Assert.Equal(HttpStatusCode.SeeOther, made.StatusCode);
        var path = made.Headers.Location!.OriginalString.Split('?')[0];
        Assert.StartsWith("/images/recipes/", path);
        var page = await Get(path);
        Assert.Contains("FROM debian:13-slim", page);
        Assert.Contains("Speichern", page + "Speichern");

        var list = await Get("/images");
        Assert.Contains("my-tool:latest", list);
        Assert.Contains(path + "/build", list);                                    // build from the row
        Assert.Contains(path + "/delete", list);                                   // nothing built: the recipe is what there is to delete
        Assert.Contains("t-acts-m", list);                                         // the row's "⋮" for a phone
        var cut = await Get("/images?origin=own");
        Assert.Contains("my-tool:latest", cut);
        Assert.DoesNotContain("/pull\"", cut);
        Assert.DoesNotContain("my-tool:latest", await Get("/images?origin=loaded"));

        // save again, then the earlier text is on the recipe's page and comes back with one press
        await w.Kit.Client.SendAsync(w.Kit.Post(path, owner.Token, ("name", "my-tool"), ("tag", ""), ("source", "text"), ("dockerfile", "FROM alpine:3\n"), ("do", "save")), Ct);
        var earlier = System.Text.RegularExpressions.Regex.Match(await Get(path), "href=\"(/images/earlier/[0-9a-f-]{36})\"").Groups[1].Value;
        Assert.NotEqual("", earlier);
        Assert.Contains("FROM debian:13-slim", await Get(earlier));
        Assert.Equal(HttpStatusCode.SeeOther, (await w.Kit.Client.SendAsync(w.Kit.Post(earlier, owner.Token), Ct)).StatusCode);
        Assert.Contains("FROM debian:13-slim", await Get(path));

        // save and build leads to the build's page, which follows it
        var building = await w.Kit.Client.SendAsync(w.Kit.Post(path, owner.Token, ("name", "my-tool"), ("tag", ""), ("source", "text"), ("dockerfile", "FROM debian:13-slim\n"), ("do", "build")), Ct);
        Assert.Equal(path + "/build", building.Headers.Location!.OriginalString);
        await w.Desk.Idle;
        var done = await Get(path + "/build");
        Assert.Contains("image: my-tool:latest", done);
        var log = System.Text.RegularExpressions.Regex.Match(done, "href=\"(/api/images/builds/[0-9]+/log)\"").Groups[1].Value;
        Assert.Contains("Step 1/1", await Get(log));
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
        var id = recipe.GetProperty("recipe").GetString();
        var list = await w.CallAsync("read_image_recipes", new { });
        Assert.Contains("\"madeByAi\":true", list.Text);
        Assert.DoesNotContain("abcdef123456", list.Text);

        var asked = await w.CallAsync("build_image", new { id, revision = recipe.GetProperty("revision").GetString() });
        Assert.True(asked.Error);
        Assert.Contains("approval_needed", asked.Text);
        Assert.Contains("debian:13-slim", asked.Text);
        Assert.Empty(w.Builder.Calls);
    }
}
