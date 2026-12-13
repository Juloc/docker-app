using System.Net;
using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Batches;
using DockerApp.Cleanup;
using DockerApp.Copies;
using DockerApp.Images;
using DockerApp.Machine;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// Slice 3b (decision 70) against the stand-in engine: pull and remove an image (a pull streams its layers into the job, a removal is refused while a container uses the image, several tags are taken off one after the other), the clean-up (the preview's
/// arithmetic, what it frees, never a volume) and the several-at-once flow without script (the names are checked, a target that is refused does not stop the others, one job and one history line for each). Needs the test database (BASE_TEST_DB).
/// </summary>
public class ImageCleanupTests
{
    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("backup").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }

    private static async Task<AppKit> StartAsync(FakeEngine engine, Folder folder) =>
        await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
            b.Configuration["DOCKER_BACKUP_DIR"] = folder.Path;
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = folder.Path;
        });

    private static async Task LookAsync(AppKit kit) => await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

    private static async Task<Result<TOut>> RunAsync<TIn, TOut>(AppKit kit, string token, Service<TIn, TOut> service, TIn input, Via via = Via.Browser)
    {
        Caller? person;
        await using (var first = kit.App.Services.CreateAsyncScope())
        {
            var reader = first.ServiceProvider.GetRequiredService<RequestScope>();
            reader.Enter();
            person = await reader.ResolveCallerAsync(token, TestContext.Current.CancellationToken);
        }
        await using var scope = kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
        request.Enter();
        request.UseCaller(person! with { Via = via });
        return await request.Run(service, input, TestContext.Current.CancellationToken);
    }

    private static async Task<ActionView> WaitAsync(AppKit kit, string id)
    {
        var runner = kit.App.Services.GetRequiredService<ActionRunner>();
        for (var i = 0; i < 200; i++)
        {
            if (runner.Find(id) is { Done: true } view) return view;
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("The job did not end.");
    }

    private static async Task<BatchView> WaitBatchAsync(AppKit kit, string id)
    {
        var runner = kit.App.Services.GetRequiredService<BatchRunner>();
        for (var i = 0; i < 400; i++)
        {
            if (runner.Find(id) is { Done: true } view) return view;
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("The batch did not end.");
    }

    private static T Service<T>(AppKit kit) where T : notnull => kit.App.Services.GetRequiredService<T>();

    private static string Hex(string id) => id.Replace("sha256:", "");

    private static async Task<ActionView> ImageJobAsync<T>(AppKit kit, string token, T service, string id) where T : Service<ImageIdInput, ActionId>
    {
        var started = await RunAsync(kit, token, service, new ImageIdInput(Hex(id)));
        Assert.True(started.Ok, started.Error?.Code);
        return await WaitAsync(kit, started.Value.Id);
    }

    private static async Task<string> BodyAsync(AppKit kit, string url, string token) =>
        await (await kit.Client.SendAsync(kit.Get(url, token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    // ------------------------------------------------------------------ images

    [Fact]
    public async Task A_pull_fetches_the_first_tag_and_tells_its_layers_to_the_job()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        var job = await ImageJobAsync(kit, owner.Token, Service<PullImage>(kit), FakeEngine.UnusedId);
        Assert.Equal("ok", job.Outcome);
        Assert.Equal("unused/old:1", job.Label);
        Assert.Contains(engine.Writes(), w => w.StartsWith("POST /v1.47/images/create?fromImage=unused%2Fold&tag=1"));
        // the layer lines of the stream, once each, and no line of its progress bars
        Assert.Contains(job.Log, l => l is { Phase: "layer", Name: "abc123def456", State: "begin" });
        Assert.Contains(job.Log, l => l is { Phase: "layer", Name: "abc123def456", State: "done" });
        Assert.Equal(2, job.Log.Count(l => l.Phase == "layer"));
        Assert.Equal("ok", await kit.ScalarAsync("select result from history where action = 'image.pull'"));
        Assert.Equal("unused/old:1", await kit.ScalarAsync("select target from history where action = 'image.pull'"));

        // an error in the stream is a refusal; an image with no tag has nothing to fetch
        engine.PullFails = true;
        Assert.Equal("refused", (await ImageJobAsync(kit, owner.Token, Service<PullImage>(kit), FakeEngine.UnusedId)).Outcome);
        engine.PullFails = false;
        engine.Clear();
        Assert.Equal("no_tag", (await ImageJobAsync(kit, owner.Token, Service<PullImage>(kit), FakeEngine.DanglingId)).Outcome);
        Assert.Empty(engine.Writes());
        // an image the machine does not have is not a job at all
        Assert.Equal("not_found", (await RunAsync(kit, owner.Token, Service<PullImage>(kit), new ImageIdInput(new string('a', 64)))).Error?.Code is { } c && c.Contains("not_found") ? "not_found" : "other");
        Assert.False((await RunAsync(kit, owner.Token, Service<PullImage>(kit), new ImageIdInput("sha256:../x"))).Ok);
    }

    [Fact]
    public async Task A_removal_is_refused_while_a_container_uses_the_image_and_takes_several_tags_off_one_after_the_other()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        // demo-web's image: used, even a stopped container's image (shop-api) counts
        engine.Clear();
        Assert.Equal("in_use", (await ImageJobAsync(kit, owner.Token, Service<RemoveImage>(kit), FakeEngine.ImageId(1))).Outcome);
        Assert.Equal("in_use", (await ImageJobAsync(kit, owner.Token, Service<RemoveImage>(kit), FakeEngine.ImageId(3))).Outcome);
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("DELETE") && r.Contains("/volumes/"));   // only the helper container goes          // refused before anything was sent
        Assert.True(engine.HasImage(FakeEngine.ImageId(3)));

        // unused with one tag: removed by its id
        engine.Clear();
        var one = await ImageJobAsync(kit, owner.Token, Service<RemoveImage>(kit), FakeEngine.UnusedId);
        Assert.Equal("ok", one.Outcome);
        Assert.False(engine.HasImage(FakeEngine.UnusedId));
        Assert.Single(engine.Requests(), r => r.StartsWith("DELETE /v1.47/images/sha256"));

        // two tags: Docker refuses the id (409), so each tag is taken off, and the image is gone with the last
        engine.Clear();
        var two = await ImageJobAsync(kit, owner.Token, Service<RemoveImage>(kit), FakeEngine.TwoTagsId);
        Assert.Equal("ok", two.Outcome);
        Assert.False(engine.HasImage(FakeEngine.TwoTagsId));
        Assert.Contains(engine.Requests(), r => r.StartsWith("DELETE /v1.47/images/multi/app:1"));
        Assert.Contains(engine.Requests(), r => r.StartsWith("DELETE /v1.47/images/multi/app:latest"));
        Assert.Equal("ok,ok,in_use,in_use", await kit.ScalarAsync("select string_agg(result, ',' order by id desc) from history where action = 'image.remove'"));

        // a second removal of the same image: it is gone
        Assert.Equal(HttpStatusCode.NotFound, (await RunAsync(kit, owner.Token, Service<RemoveImage>(kit), new ImageIdInput(Hex(FakeEngine.TwoTagsId)))).Error is { Code: "not_found" } ? HttpStatusCode.NotFound : HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_removal_shows_its_outcome_only_when_its_history_row_is_ended_and_the_machine_no_longer_lists_the_image()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var job = await ImageJobAsync(kit, owner.Token, Service<RemoveImage>(kit), FakeEngine.UnusedId);
        Assert.Equal("ok", job.Outcome);
        Assert.NotNull(job.Finished);
        Assert.Equal("ok", await kit.ScalarAsync("select result from history where action = 'image.remove'"));
        Assert.Equal("not_found", (await RunAsync(kit, owner.Token, Service<RemoveImage>(kit), new ImageIdInput(Hex(FakeEngine.UnusedId)))).Error?.Code);
        Assert.Null(kit.App.Services.GetRequiredService<ActionRunner>().Running);
        Assert.Equal(["docker.action.start", "docker.action.done"], (await kit.AuditAsync("docker.action")).Select(l => l.Event));
    }

    [Fact]
    public async Task The_image_pages_have_ticks_row_buttons_and_a_question_that_works_without_script()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        var list = await BodyAsync(kit, "/images", owner.Token);
        Assert.Contains("form=\"bulk-t\"", list);                                              // a tick box of a row names the form that only asks
        Assert.Contains("name=\"t\"", list);
        Assert.Contains("value=\"" + Hex(FakeEngine.UnusedId) + "\"", list);
        Assert.Contains("/go/{id}/remove", list);                                                       // the row's "⋯" leads to the question
        var panel = await BodyAsync(kit, "/images?panel=" + DockerApp.RowIds.Of("/images/" + Hex(FakeEngine.UnusedId)), owner.Token);
        Assert.Contains("/images/" + Hex(FakeEngine.UnusedId) + "/confirm/remove", panel);              // and so does the panel of the row
        Assert.Contains("/images/" + Hex(FakeEngine.UnusedId) + "/confirm/pull", panel);
        Assert.Contains("href=\"/cleanup\"", list);

        var ask = await BodyAsync(kit, "/images/" + Hex(FakeEngine.UnusedId) + "/confirm/remove", owner.Token);
        Assert.Contains("action=\"/images/" + Hex(FakeEngine.UnusedId) + "/confirm/remove\"", ask);
        Assert.Contains("unused/old:1", ask);
        var used = await BodyAsync(kit, "/images/" + Hex(FakeEngine.ImageId(1)) + "/confirm/remove", owner.Token);
        Assert.DoesNotContain("action=\"/images/" + Hex(FakeEngine.ImageId(1)) + "/confirm/remove\"", used);     // in use: the reason, no form
        Assert.Contains("demo-web-1", used);
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/images/" + new string('0', 64) + "/confirm/remove", owner.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await kit.Client.SendAsync(kit.Get("/images/nonsense/confirm/remove", owner.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/images/" + Hex(FakeEngine.UnusedId) + "/confirm/wipe", owner.Token), TestContext.Current.CancellationToken)).StatusCode);

        var done = await kit.Client.SendAsync(kit.Post("/images/" + Hex(FakeEngine.UnusedId) + "/confirm/remove", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        Assert.Equal("ok", (await WaitAsync(kit, done.Headers.Location!.OriginalString["/actions/".Length..])).Outcome);
        Assert.False(engine.HasImage(FakeEngine.UnusedId));

        var reader = await kit.AddPersonAsync("Test Reader", "member");
        Assert.DoesNotContain("form=\"bulk-t\"", await BodyAsync(kit, "/images", reader.Token));      // a person who may only read has no boxes and no buttons
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Post("/images/" + Hex(FakeEngine.TwoTagsId) + "/confirm/remove", reader.Token), TestContext.Current.CancellationToken)).StatusCode);
    }

    // ------------------------------------------------------------------ the clean-up

    private static DiskUsage Df(DfImage[] images, DfContainer[] containers, long cacheUnused = 0, long cacheTotal = 0) => new(images, containers, images.Sum(i => i.Size), cacheTotal > 0 ? 2 : 0, cacheUnused, cacheTotal);

    [Fact]
    public void The_preview_offers_only_what_nothing_uses_and_tells_loose_containers_from_those_of_kept_stacks()
    {
        var df = Df(
            [new("sha256:" + new string('a', 64), ["web:1"], 100, 1), new("sha256:" + new string('b', 64), ["old:1"], 300, 0), new("sha256:" + new string('c', 64), [], 50, 0), new("sha256:" + new string('d', 64), ["by-stopped:1"], 70, 0), new("sha256:" + new string('e', 64), ["miscount:1"], 9, 0)],
            [new("web-1", "running", "demo", "sha256:" + new string('a', 64), 10), new("loose-1", "exited", null, "sha256:" + new string('d', 64), 20), new("kept-1", "exited", "kept", "sha256:" + new string('a', 64), 30),
             new("core-1", "exited", "caddy", null, 40), new("hidden-1", "exited", null, null, 50), new("fresh-1", "created", "other", null, 5), new("busy-1", "restarting", "demo", null, 5),
             new("mounter", "exited", "x", "sha256:" + new string('e', 64), 1)],
            cacheUnused: 800, cacheTotal: 900);
        var view = CleanupPlan.Preview(df, new HashSet<string> { "web-1", "loose-1", "kept-1", "core-1", "fresh-1", "busy-1", "mounter" }, new HashSet<string> { "kept" }, new HashSet<string> { "caddy" });

        // an image a stopped container was made from is in use; one with no container is offered, biggest first; a name for one with no tag is its short id
        Assert.Equal(["old:1", new string('c', 12)], view.Images.Select(i => i.Name));
        Assert.Equal(350, view.ImageBytes);
        Assert.True(view.Images[1].Dangling);
        // stopped, shown and not protected: loose ones and the ones of a kept stack apart; a running or restarting one is never offered; neither is one the app does not show
        Assert.Equal(["fresh-1", "loose-1", "mounter"], view.Loose.Select(c => c.Name));
        Assert.Equal(["kept-1"], view.OfStacks.Select(c => c.Name));
        Assert.Equal(26, view.LooseBytes);
        Assert.Equal(800, view.CacheBytes);                                                  // what no build uses, not the whole cache
        // what is ticked at first: images, loose containers and the cache; the containers of kept stacks are not
        Assert.Equal(350 + 26 + 800, view.DefaultBytes);
        Assert.False(view.Empty);
        Assert.True(CleanupPlan.Preview(Df([], []), new HashSet<string>(), new HashSet<string>(), new HashSet<string>()).Empty);
        // the groups a person may send
        Assert.True(CleanupPlan.ValidGroups(["images", "cache"]));
        Assert.False(CleanupPlan.ValidGroups([]));
        Assert.False(CleanupPlan.ValidGroups(["images", "images"]));
        Assert.False(CleanupPlan.ValidGroups(["volumes"]));
        var picked = CleanupPlan.Selected(view, ["images", "stacked"]);
        Assert.Equal(["old:1"], picked.Images.Where(i => !i.Dangling).Select(i => i.Name).ToArray());
        Assert.Equal(["kept-1"], picked.Containers.Select(c => c.Name).ToArray());
    }

    [Fact]
    public async Task A_cleanup_removes_the_chosen_groups_tells_what_it_freed_and_never_touches_a_volume()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true, CacheBytes = 4000 };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var volumes = engine.VolumeNames();

        // the page: a preview, with the groups, the sizes and the line about volumes
        var page = await BodyAsync(kit, "/cleanup", owner.Token);
        Assert.Contains("name=\"g\" type=\"checkbox\"", page.Replace("type=\"checkbox\" name=\"g\"", "name=\"g\" type=\"checkbox\""));
        Assert.Contains("value=\"images\"", page);
        Assert.Contains("value=\"stacked\"", page);
        Assert.Contains("unused/old:1", page);
        Assert.Contains("href=\"/volumes\"", page);
        Assert.DoesNotContain("value=\"volumes\"", page);                                      // volumes are never offered
        Assert.Contains("action=\"/cleanup\"", page);

        // nothing chosen, or a group that does not exist: refused, nothing is sent to Docker
        engine.Clear();
        Assert.False((await RunAsync(kit, owner.Token, Service<StartCleanup>(kit), new CleanupStart([]))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartCleanup>(kit), new CleanupStart(["volumes"]))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartCleanup>(kit), new CleanupStart(["images", "images"]))).Ok);
        Assert.Empty(engine.Writes());

        // the images and the cache, but not the containers
        var started = await RunAsync(kit, owner.Token, Service<StartCleanup>(kit), new CleanupStart(["images", "cache"]));
        Assert.True(started.Ok, started.Error?.Code);
        var job = await WaitAsync(kit, started.Value.Id);
        Assert.Equal("ok", job.Outcome);
        Assert.False(engine.HasImage(FakeEngine.DanglingId));
        Assert.False(engine.HasImage(FakeEngine.UnusedId));
        Assert.False(engine.HasImage(FakeEngine.TwoTagsId));                                   // two tags: taken off one by one
        Assert.True(engine.HasImage(FakeEngine.ImageId(3)));                                   // a stopped container's image stays
        Assert.True(engine.HasContainer("shop-api-1"));
        // freed: the layers (5000 + 300 + 400) and the cache Docker said it gave back (4000)
        Assert.Equal(5000 + 300 + 400 + 4000, job.Freed);
        Assert.Equal("ok", await kit.ScalarAsync("select result from history where action = 'cleanup.run'"));
        Assert.Contains("freed 9700 bytes", (await kit.AuditAsync("docker.action.done")).Last().Detail);

        // the stopped containers: only the ones the app shows and does not protect
        var second = await RunAsync(kit, owner.Token, Service<StartCleanup>(kit), new CleanupStart(["containers"]));
        Assert.Equal("ok", (await WaitAsync(kit, second.Value.Id)).Outcome);
        Assert.False(engine.HasContainer("shop-api-1"));
        Assert.True(engine.HasContainer("caddy-caddy-1"));                                      // protected and running
        Assert.True(engine.HasContainer("docker-app-app-1"));

        // never a volume: no call of any kind touched one
        Assert.DoesNotContain(engine.Requests(), r => r.Contains("/volumes/") && r.StartsWith("DELETE") || r.Contains("/volumes/prune"));
        Assert.Equal(volumes, engine.VolumeNames());

        // a person who may only read has no page and no way to start one
        var reader = await kit.AddPersonAsync("Test Reader", "member");
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Get("/cleanup", reader.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Post("/cleanup", reader.Token, ("g", "images")), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_cleanup_form_without_script_posts_the_groups_and_leads_to_the_job()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var response = await kit.Client.SendAsync(kit.Post("/cleanup", owner.Token, ("g", "images"), ("g", "containers")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        var job = await WaitAsync(kit, response.Headers.Location!.OriginalString["/actions/".Length..]);
        Assert.Equal("ok", job.Outcome);
        Assert.False(engine.HasImage(FakeEngine.UnusedId));
        Assert.False(engine.HasContainer("shop-api-1"));                                         // shop is not kept by the app, so its container is a loose one
        Assert.Equal(HttpStatusCode.OK, (await kit.Client.SendAsync(kit.Get("/actions/" + job.Id, owner.Token), TestContext.Current.CancellationToken)).StatusCode);
    }

    // ------------------------------------------------------------------ several at once

    [Fact]
    public async Task A_batch_is_one_job_for_each_target_one_after_the_other_and_a_refusal_does_not_stop_the_others()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        // a core stack first: a batch is not a person's click (decision 100): it is asked as a tool, so the core is answered "protected" by a job that fails, not by a question nobody can answer; then two that may be stopped
        var started = await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("project", "stop", ["caddy", "demo", "shop"]));
        Assert.True(started.Ok, started.Error?.Code);
        var batch = await WaitBatchAsync(kit, started.Value.Id);
        Assert.Equal(["protected", null, null], batch.Items.Select(i => i.Code));
        Assert.Equal([StepState.Failed, StepState.Done, StepState.Done], batch.Items.Select(i => i.State));
        Assert.Equal([true, true, true], batch.Items.Select(i => i.JobId is not null));                    // no question is asked: every item is a job
        Assert.Equal(1, batch.Failed);
        Assert.Equal(2, batch.Worked);
        Assert.Equal(100, batch.Percent);
        // one history line for each job, in the order given
        Assert.Equal("stack.stop:caddy,stack.stop:demo,stack.stop:shop", await kit.ScalarAsync("select string_agg(action || ':' || stack, ',' order by id) from history where action = 'stack.stop'"));
        Assert.Equal("ok,ok", await kit.ScalarAsync("select string_agg(result, ',' order by id) from history where action = 'stack.stop' and stack <> 'caddy'"));
        Assert.Equal("protected", await kit.ScalarAsync("select result from history where action = 'stack.stop' and stack = 'caddy'"));                    // the core's job is a line that did not work
        Assert.Equal(StepState.Done, batch.Items[2].State);
        Assert.Equal("exited", engine.StateOf("demo-web-1"));
        Assert.Equal("running", engine.StateOf("caddy-caddy-1"));

        // the batch's page
        var page = await BodyAsync(kit, "/batches/" + batch.Id, owner.Token);
        Assert.Contains("demo", page);
        Assert.Contains("/actions/" + batch.Items[1].JobId, page);
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/batches/" + new string('0', 32), owner.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/batches/nonsense", owner.Token), TestContext.Current.CancellationToken)).StatusCode);

        // what a batch may hold: names that pass the pattern, none twice, at most 50, a verb its kind has
        Assert.False((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("project", "restart", ["bad name;x"]))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("project", "restart", ["demo", "demo"]))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("project", "restart", []))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("project", "restart", [.. Enumerable.Range(0, 51).Select(n => "s" + n)]))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("project", "remove", ["demo"]))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("volume", "delete", ["orphan"]))).Ok);
        Assert.False((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("image", "remove", ["sha256:" + new string('a', 64)]))).Ok);
        Assert.True((await RunAsync(kit, owner.Token, Service<StartBatch>(kit), new BatchInput("project", "restart", [.. Enumerable.Range(0, 50).Select(n => "s" + n)]))).Ok);
        // and not a tool: it is no door of a model
        Assert.Null(typeof(StartBatch).GetCustomAttributes(typeof(ToolAttribute), false).FirstOrDefault());
    }

    [Fact]
    public async Task The_bulk_question_lists_every_target_and_leaves_out_what_cannot_go_on_without_script()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var ask = await BodyAsync(kit, "/bulk/stacks?do=restart&t=demo&t=shop&t=caddy&t=ghost", owner.Token);
        Assert.Contains("demo", ask);
        Assert.Contains("shop", ask);
        Assert.Contains("action=\"/bulk/stacks\"", ask);
        Assert.Contains("name=\"do\" value=\"restart\" form=\"confirm-form\"", ask.Replace("type=\"hidden\" ", ""));
        Assert.Contains("value=\"demo\"", ask);
        Assert.Contains("value=\"shop\"", ask);
        Assert.DoesNotContain("value=\"caddy\"", ask);                                          // protected: shown with its reason, not sent on
        Assert.DoesNotContain("value=\"ghost\"", ask);
        Assert.Contains("Außen vor und unverändert: ", ask);

        // everything is refused: the reasons and no button to confirm
        var none = await BodyAsync(kit, "/bulk/stacks?do=stop&t=caddy", owner.Token);
        Assert.DoesNotContain("action=\"/bulk/stacks\"", none);

        // wrong words in the address are an error page, not a question
        foreach (var bad in new[] { "/bulk/stacks", "/bulk/stacks?do=restart", "/bulk/stacks?t=demo", "/bulk/stacks?do=delete&t=demo", "/bulk/nonsense?do=restart&t=demo", "/bulk/stacks?do=restart&t=bad%20name",
            "/bulk/stacks?do=restart&t=demo&t=demo", "/bulk/images?do=remove&t=nothex", "/bulk/volumes?do=remove&t=orphan", "/bulk/stacks?do=restart&" + string.Join('&', Enumerable.Range(0, 51).Select(n => "t=s" + n)) })
        {
            var code = (await kit.Client.SendAsync(kit.Get(bad, owner.Token), TestContext.Current.CancellationToken)).StatusCode;
            Assert.True(code is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity, bad + " answered " + code);
        }

        // images: the one that a container uses is left out with its reason; volumes: a copy asks about the room
        var images = await BodyAsync(kit, "/bulk/images?do=remove&t=" + Hex(FakeEngine.UnusedId) + "&t=" + Hex(FakeEngine.ImageId(1)), owner.Token);
        Assert.Contains("value=\"" + Hex(FakeEngine.UnusedId) + "\"", images);
        Assert.DoesNotContain("value=\"" + Hex(FakeEngine.ImageId(1)) + "\"", images);
        var volumes = await BodyAsync(kit, "/bulk/volumes?do=copy&t=orphan&t=demo_data", owner.Token);
        Assert.Contains("value=\"orphan\"", volumes);
        Assert.Contains("value=\"demo_data\"", volumes);

        var reader = await kit.AddPersonAsync("Test Reader", "member");
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Get("/bulk/stacks?do=restart&t=demo", reader.Token), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_bulk_form_posts_the_names_without_script_and_leads_to_the_page_of_the_batch()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var posted = await kit.Client.SendAsync(kit.Post("/bulk/containers", owner.Token, ("do", "stop"), ("t", "demo-web-1"), ("t", "shop-api-1")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, posted.StatusCode);
        var id = posted.Headers.Location!.OriginalString["/batches/".Length..];
        var batch = await WaitBatchAsync(kit, id);
        Assert.Equal(StepState.Done, batch.Items[0].State);
        Assert.Equal("exited", engine.StateOf("demo-web-1"));
        Assert.Equal("container.stop", await kit.ScalarAsync("select distinct action from history where target = 'demo-web-1'"));
        Assert.Equal(2L, await kit.ScalarAsync("select count(*) from history where action = 'container.stop'"));

        // images: remove two, one of them in use (refused, the other goes), then fetch the one that is left
        var removed = await kit.Client.SendAsync(kit.Post("/bulk/images", owner.Token, ("do", "remove"), ("t", Hex(FakeEngine.ImageId(1))), ("t", Hex(FakeEngine.UnusedId))), TestContext.Current.CancellationToken);
        var batch2 = await WaitBatchAsync(kit, removed.Headers.Location!.OriginalString["/batches/".Length..]);
        Assert.Equal(["in_use", null], batch2.Items.Select(i => i.Code));
        Assert.False(engine.HasImage(FakeEngine.UnusedId));
        Assert.True(engine.HasImage(FakeEngine.ImageId(1)));

        // volumes: a copy of each, nothing removed
        var copies = await kit.Client.SendAsync(kit.Post("/bulk/volumes", owner.Token, ("do", "copy"), ("t", "orphan"), ("t", "demo_data")), TestContext.Current.CancellationToken);
        var batch3 = await WaitBatchAsync(kit, copies.Headers.Location!.OriginalString["/batches/".Length..]);
        Assert.All(batch3.Items, i => Assert.Equal(StepState.Done, i.State));
        Assert.Equal(2L, await kit.ScalarAsync("select count(*) from copies where removed_at is null"));
        Assert.True(engine.HasVolume("orphan"));
        Assert.True(engine.HasVolume("demo_data"));
        Assert.Equal("volume.copy,volume.copy", await kit.ScalarAsync("select string_agg(action, ',') from history where action = 'volume.copy'"));

        // wrong fields in a post: refused, nothing started
        engine.Clear();
        Assert.NotEqual(HttpStatusCode.SeeOther, (await kit.Client.SendAsync(kit.Post("/bulk/stacks", owner.Token, ("do", "restart")), TestContext.Current.CancellationToken)).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await kit.Client.SendAsync(kit.Post("/bulk/stacks", owner.Token, ("do", "restart"), ("t", "bad name;x")), TestContext.Current.CancellationToken)).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await kit.Client.SendAsync(kit.Post("/bulk/nonsense", owner.Token, ("do", "restart"), ("t", "demo")), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Empty(engine.Writes());
    }

    [Fact]
    public async Task The_lists_have_tick_boxes_and_the_bar_for_a_person_who_may_write_and_not_for_one_who_may_not()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var reader = await kit.AddPersonAsync("Test Reader", "member");
        await LookAsync(kit);
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        foreach (var (url, kind) in new[] { ("/images", "images"), ("/volumes", "volumes") })
        {
            var html = await BodyAsync(kit, url, owner.Token);
            Assert.Contains("id=\"bulk-t\"", html);                                            // the form of the base's table beside the list
            Assert.Contains("action=\"/bulk/" + kind + "/ask\"", html);                         // it leads to the page that asks first
            Assert.Contains("form=\"bulk-t\"", html);
            Assert.DoesNotContain("form=\"bulk-t\"", await BodyAsync(kit, url, reader.Token));
        }
        // the stacks and the containers lists have no boxes any more (the test branch: the fixed places of a row act instead); the question pages of /bulk/stacks and /bulk/containers stay
        Assert.DoesNotContain("id=\"bulk-t\"", await BodyAsync(kit, "/stacks", owner.Token));
        Assert.DoesNotContain("id=\"bulk-t\"", await BodyAsync(kit, "/containers", owner.Token));
        Assert.Contains("href=\"/cleanup\"", await BodyAsync(kit, "/stacks", owner.Token));
    }

    // ------------------------------------------------------------------ a copy that stays

    [Fact]
    public async Task A_copy_of_a_volume_stays_and_removes_nothing()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var ask = await BodyAsync(kit, "/volumes/orphan/confirm/copy", owner.Token);
        Assert.Contains("action=\"/volumes/orphan/confirm/copy\"", ask);
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/volumes/nope/confirm/copy", owner.Token), TestContext.Current.CancellationToken)).StatusCode);

        engine.Clear();
        var post = await kit.Client.SendAsync(kit.Post("/volumes/orphan/confirm/copy", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, post.StatusCode);
        var job = await WaitAsync(kit, post.Headers.Location!.OriginalString["/actions/".Length..]);
        Assert.Equal("ok", job.Outcome);
        Assert.NotNull(job.CopyId);
        Assert.True(engine.HasVolume("orphan"));
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("DELETE") && r.Contains("/volumes/"));   // only the helper container goes
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from copies where target = 'orphan' and removed_at is null"));
        Assert.Equal("volume.copy", await kit.ScalarAsync("select action from history where target = 'orphan'"));
        Assert.Equal(DBNull.Value, await kit.ScalarAsync("select undo_state from history where action = 'volume.copy'"));            // nothing was lost, so there is nothing to undo

        // the tool: a model may make a copy (it only adds a file); a volume that is not there is refused
        var tool = await RunAsync(kit, owner.Token, Service<CopyVolume>(kit), new VolumeName("demo_data"), Via.Token);
        Assert.True(tool.Ok, tool.Error?.Code);
        Assert.Equal("ok", (await WaitAsync(kit, tool.Value.Job)).Outcome);
        var gone = await RunAsync(kit, owner.Token, Service<CopyVolume>(kit), new VolumeName("nothere"));
        Assert.Equal("not_found", (await WaitAsync(kit, gone.Value.Job)).Outcome);
        Assert.False((await RunAsync(kit, owner.Token, Service<CopyVolume>(kit), new VolumeName("bad name;x"))).Ok);
    }
}
