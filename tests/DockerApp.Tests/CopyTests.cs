using System.Net;
using Base.Core;
using Base.Service;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Deploy;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// Slice 3a (decision 69) against the stand-in engine: a copy is made by a throw-away helper container (its calls are the engine's record), a deletion needs its copy and only a person may go without it, a volume in use and a running container
/// are refused, a restore is the undo, an expired copy is removed, the history pages and the questions work without script. Needs the test database (BASE_TEST_DB).
/// </summary>
public class CopyTests
{
    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("backup").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }

    private static async Task<AppKit> StartAsync(FakeEngine engine, Folder folder, string? hostDir = null) =>
        await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
            b.Configuration["DOCKER_BACKUP_DIR"] = folder.Path;
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = hostDir ?? folder.Path;
        });

    private static async Task LookAsync(AppKit kit) => await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

    /// <summary>Runs a service the way a request does; <paramref name="via"/> makes the caller what a tool call is.</summary>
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

    private static T Service<T>(AppKit kit) where T : notnull => kit.App.Services.GetRequiredService<T>();

    private static async Task<ActionView> DeleteAsync(AppKit kit, string token, string volume, bool copy, Via via = Via.Browser)
    {
        var started = await RunAsync(kit, token, Service<DeleteVolumeByPerson>(kit), new DeleteVolumeInput(volume, copy), via);
        Assert.True(started.Ok, started.Error?.Code);
        return await WaitAsync(kit, started.Value.Job);
    }

    private static string[] Files(Folder folder) => [.. Directory.GetFiles(folder.Path).Select(System.IO.Path.GetFileName).Order(StringComparer.Ordinal)!];

    [Fact]
    public async Task A_deletion_makes_its_copy_with_a_helper_container_first_and_keeps_it_for_the_days_of_the_setting()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        var job = await DeleteAsync(kit, owner.Token, "orphan", copy: true);
        Assert.Equal("ok", job.Outcome);
        Assert.NotNull(job.CopyId);

        // the helper: made, started, waited for and removed, from the pinned image, with no network and a root file system that cannot be written
        var helper = Assert.Single(engine.Made);
        Assert.Equal(VolumeCopies.ImageRef, helper.Image);
        Assert.True(helper.NoNetwork);
        Assert.True(helper.ReadonlyRootfs);
        Assert.Contains(("volume", "orphan", "/vol", true), helper.Mounts);                     // the volume is read only
        Assert.Contains(("bind", folder.Path, "/backup", false), helper.Mounts);
        Assert.Contains("umask 077;", helper.Cmd[2]);                                           // the archive and its fingerprint file are for the owner of the folder only (STORAGE-1)
        Assert.StartsWith("vol-orphan-", helper.Cmd[^1]);                                       // the file name is an argument, never part of the line
        Assert.DoesNotContain("vol-orphan", helper.Cmd[2]);
        var writes = engine.Requests().Where(r => !r.StartsWith("GET")).Select(r => r.Split('?')[0]).ToList();
        var order = new[] { "POST /v1.47/images/create", "POST /v1.47/containers/create", "/start", "/wait", "DELETE /v1.47/containers/", "DELETE /v1.47/volumes/orphan" };
        var at = -1;
        foreach (var step in order) { var next = writes.FindIndex(at + 1, w => w.Contains(step, StringComparison.Ordinal)); Assert.True(next > at, "in order: " + step); at = next; }
        Assert.False(engine.HasVolume("orphan"));

        // the file, its fingerprint and the row
        Assert.Equal(2, Files(folder).Length);
        Assert.Contains(Files(folder), f => f.EndsWith(".tar.gz.sha256", StringComparison.Ordinal));
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from copies where target = 'orphan' and removed_at is null and sha256 ~ '^[0-9a-f]{64}$'"));
        var days = Convert.ToDouble(await kit.ScalarAsync("select extract(epoch from expires_at - created_at) / 86400 from copies"));
        Assert.InRange(days, 6.99, 7.01);
        Assert.Equal("available", await kit.ScalarAsync("select undo_state from history where action = 'volume.delete'"));
    }

    [Fact]
    public async Task A_copy_that_does_not_fit_the_disk_is_refused_with_a_code_and_nothing_is_touched()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { OrphanSize = long.MaxValue / 4 };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();
        var job = await DeleteAsync(kit, owner.Token, "orphan", copy: true);
        Assert.Equal("disk_full", job.Outcome);
        Assert.Empty(engine.Made);
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("DELETE"));
        Assert.True(engine.HasVolume("orphan"));
        Assert.Empty(Files(folder));
    }

    [Fact]
    public async Task Without_a_backup_folder_a_deletion_with_a_copy_is_refused()
    {
        await using var engine = new FakeEngine();
        await using var kit = await AppKit.StartAsync(background: false, more: b => { b.Configuration["DOCKER_SOCKET"] = engine.Path; b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId; });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        Assert.Equal("no_backup_dir", (await DeleteAsync(kit, owner.Token, "orphan", copy: true)).Outcome);
        Assert.True(engine.HasVolume("orphan"));
    }

    [Fact]
    public async Task A_failed_copy_keeps_the_volume_and_leaves_no_file()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { HelperFails = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        Assert.Equal("copy_failed", (await DeleteAsync(kit, owner.Token, "orphan", copy: true)).Outcome);
        Assert.True(engine.HasVolume("orphan"));
        Assert.Empty(Files(folder));
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from copies"));
        Assert.Single(engine.Made);
        Assert.Contains(engine.Requests(), r => r.StartsWith("DELETE /v1.47/containers/"));        // the helper went away all the same
    }

    [Fact]
    public async Task Only_a_person_in_the_browser_may_go_without_the_copy_and_a_tool_always_copies()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        // an AI (a token) asks to go without: refused before anything starts
        var refused = await RunAsync(kit, owner.Token, Service<DeleteVolumeByPerson>(kit), new DeleteVolumeInput("orphan", false), Via.Token);
        Assert.False(refused.Ok);
        Assert.Equal("copy_required", refused.Error!.Code);
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("DELETE") || r.StartsWith("POST"));
        Assert.True(engine.HasVolume("orphan"));

        // the tool has no field for it and copies, whoever calls it
        var tool = await RunAsync(kit, owner.Token, Service<DeleteVolume>(kit), new VolumeName("orphan"), Via.Token);
        Assert.True(tool.Ok, tool.Error?.Code);
        Assert.Equal("ok", (await WaitAsync(kit, tool.Value.Job)).Outcome);
        Assert.Single(engine.Made);
        Assert.NotEqual(Guid.Empty, tool.Value.Id);
        Assert.Equal("ai", await kit.ScalarAsync("select who_kind from history where action = 'volume.delete'"));
        Assert.Equal(Base.Service.Danger.Dangerous, Service<DeleteVolume>(kit).Info.Danger);          // an Undo needs Routine, so the way back is the tool restore_volume_copy

        // a person who unticks the box: no copy, no helper, and the line says so
        engine.AddVolume("scratch");
        await LookAsync(kit);
        engine.Clear();
        var plain = await DeleteAsync(kit, owner.Token, "scratch", copy: false);
        Assert.Equal("ok", plain.Outcome);
        Assert.Null(plain.CopyId);
        Assert.Single(engine.Made);                                                              // still only the first helper
        Assert.False(engine.HasVolume("scratch"));
        Assert.Contains(await kit.AuditAsync("docker.action"), l => l.Detail.Contains("(no copy)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_volume_a_container_uses_is_not_deleted_and_a_running_container_is_not_removed()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        Assert.Equal("in_use", (await DeleteAsync(kit, owner.Token, "demo_data", copy: true)).Outcome);
        Assert.Empty(engine.Made);
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("DELETE"));
        Assert.True(engine.HasVolume("demo_data"));

        var running = await RunAsync(kit, owner.Token, Service<RemoveContainer>(kit), new ContainerInput("demo-db-1"));
        Assert.Equal("container_running", (await WaitAsync(kit, running.Value.Id)).Outcome);
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("DELETE"));
        Assert.True(engine.HasContainer("demo-db-1"));

        var protectedOne = await RunAsync(kit, owner.Token, Service<RemoveContainer>(kit), new ContainerInput("caddy-caddy-1"));
        Assert.True(protectedOne.Error is null, protectedOne.Error?.Code);                           // the guard asks nothing any more (decision 165; the dialog of the page is the question): a job, which a running container still refuses
        Assert.Equal("container_running", (await WaitAsync(kit, protectedOne.Value.Id)).Outcome);
        Assert.True(engine.HasContainer("caddy-caddy-1"));

        var stopped = await RunAsync(kit, owner.Token, Service<RemoveContainer>(kit), new ContainerInput("shop-api-1"));
        Assert.Equal("ok", (await WaitAsync(kit, stopped.Value.Id)).Outcome);
        Assert.False(engine.HasContainer("shop-api-1"));
        Assert.Equal("ok", await kit.ScalarAsync("select result from history where action = 'container.remove' and target = 'shop-api-1'"));
        Assert.Equal("container_running", await kit.ScalarAsync("select result from history where action = 'container.remove' and target = 'demo-db-1'"));
    }

    [Fact]
    public async Task A_restore_puts_the_volume_back_once_and_an_expired_copy_is_removed_by_the_worker()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var job = await DeleteAsync(kit, owner.Token, "orphan", copy: true);
        var copy = job.CopyId!.Value;
        engine.Clear();

        var restore = await RunAsync(kit, owner.Token, Service<RestoreVolumeCopy>(kit), copy);
        Assert.True(restore.Ok, restore.Error?.Code);
        Assert.Equal("ok", (await WaitAsync(kit, restore.Value.Job)).Outcome);
        Assert.True(engine.HasVolume("orphan"));
        Assert.Contains(engine.Made, h => h.Cmd[2].Contains("sha256sum -c", StringComparison.Ordinal) && h.Cmd[2].Contains("tar xzf", StringComparison.Ordinal));
        var checker = engine.Made.Last(h => h.Cmd[2].Contains("tar xzf", StringComparison.Ordinal));
        Assert.Contains("echo \"$1  /backup/$0\" | sha256sum -c -", checker.Cmd[2]);               // the fingerprint of the row is checked, not the side file alone (STORAGE-4)
        Assert.Equal((string)(await kit.ScalarAsync("select sha256 from copies where id = '" + copy + "'"))!, checker.Cmd[^1]);
        Assert.DoesNotContain(".sha256", checker.Cmd[2]);
        Assert.Equal("done", await kit.ScalarAsync("select undo_state from history where action = 'volume.delete'"));

        // the volume is there again: a second restore touches nothing
        engine.Clear();
        var twice = await RunAsync(kit, owner.Token, Service<RestoreVolumeCopy>(kit), copy);
        Assert.Equal("exists", (await WaitAsync(kit, twice.Value.Job)).Outcome);
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("POST /v1.47/volumes/create"));

        // a second deletion, then time is over for both: the worker's step removes the files, marks the rows and the lines (a line that was undone stays undone)
        Assert.Equal("ok", (await DeleteAsync(kit, owner.Token, "orphan", copy: true)).Outcome);
        var second = (Guid)(await kit.ScalarAsync("select id from copies order by created_at desc limit 1"))!;
        await kit.ScalarAsync("update copies set created_at = now() - interval '9 days', expires_at = now() - interval '2 days'");
        Assert.Equal(2, await Service<StorageDesk>(kit).RemoveExpiredAsync(TestContext.Current.CancellationToken));
        Assert.Empty(Files(folder));
        Assert.Equal(2L, await kit.ScalarAsync("select count(*) from copies where removed_at is not null"));
        Assert.Equal("done,expired", await kit.ScalarAsync("select string_agg(undo_state, ',' order by id) from history where action = 'volume.delete'"));
        Assert.Equal(0, await Service<StorageDesk>(kit).RemoveExpiredAsync(TestContext.Current.CancellationToken));
        var late = await RunAsync(kit, owner.Token, Service<RestoreVolumeCopy>(kit), second);
        Assert.Equal("expired", (await WaitAsync(kit, late.Value.Job)).Outcome);
    }

    [Fact]
    public async Task A_restored_volume_gets_the_compose_labels_of_the_volume_the_copy_was_made_of()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        engine.AddVolume("shop_data", "shop", "data");
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var copy = (await DeleteAsync(kit, owner.Token, "shop_data", copy: true)).CopyId!.Value;
        Assert.False(engine.HasVolume("shop_data"));
        Assert.Equal("shop/data", await kit.ScalarAsync("select stack_project || '/' || stack_volume from copies"));

        var restore = await RunAsync(kit, owner.Token, Service<RestoreVolumeCopy>(kit), copy);
        Assert.Equal("ok", (await WaitAsync(kit, restore.Value.Job)).Outcome);
        var labels = engine.VolumeLabels("shop_data");
        Assert.Equal("shop", labels["com.docker.compose.project"]);
        Assert.Equal("data", labels["com.docker.compose.volume"]);
    }

    [Fact]
    public async Task A_volume_without_labels_is_restored_without_labels_and_an_old_row_without_the_columns_still_restores()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var copy = (await DeleteAsync(kit, owner.Token, "orphan", copy: true)).CopyId!.Value;
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from copies where stack_project is null and stack_volume is null"));
        var restore = await RunAsync(kit, owner.Token, Service<RestoreVolumeCopy>(kit), copy);
        Assert.Equal("ok", (await WaitAsync(kit, restore.Value.Job)).Outcome);
        Assert.Empty(engine.VolumeLabels("orphan"));
    }

    [Fact]
    public async Task A_copy_without_a_fingerprint_in_its_row_is_not_restored()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var copy = (await DeleteAsync(kit, owner.Token, "orphan", copy: true)).CopyId!.Value;
        await kit.ScalarAsync("update copies set sha256 = null");
        engine.Clear();

        var restore = await RunAsync(kit, owner.Token, Service<RestoreVolumeCopy>(kit), copy);
        Assert.Equal("restore_failed", (await WaitAsync(kit, restore.Value.Job)).Outcome);
        Assert.False(engine.HasVolume("orphan"));
        Assert.DoesNotContain(engine.Made, h => h.Cmd[2].Contains("tar xzf", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_copy_past_its_time_is_refused_even_before_the_worker_removed_it()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var copy = (await DeleteAsync(kit, owner.Token, "orphan", copy: true)).CopyId!.Value;
        await kit.ScalarAsync("update copies set created_at = now() - interval '9 days', expires_at = now() - interval '2 days'");
        engine.Clear();

        var late = await RunAsync(kit, owner.Token, Service<RestoreVolumeCopy>(kit), copy);
        Assert.Equal("expired", (await WaitAsync(kit, late.Value.Job)).Outcome);
        Assert.False(engine.HasVolume("orphan"));
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("POST /v1.47/volumes/create"));
    }

    [Fact]
    public void A_copy_is_usable_until_its_time_is_over_or_its_file_is_removed()
    {
        var now = DateTimeOffset.Parse("2026-12-13T12:00:00Z");
        CopyRow Row(DateTimeOffset expires, DateTimeOffset? removed) => new(Guid.NewGuid(), "volume", "data", "/b/x.tar.gz", 1, "x", now.AddDays(-7), expires, removed);
        Assert.True(Row(now.AddMinutes(1), null).Usable(now));
        Assert.False(Row(now, null).Usable(now));
        Assert.False(Row(now.AddDays(-1), null).Usable(now));
        Assert.False(Row(now.AddDays(1), now.AddHours(-1)).Usable(now));
    }

    [Fact]
    public async Task The_cleanup_page_gives_its_boxes_no_raw_key_as_a_name()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var html = await (await kit.Client.SendAsync(kit.Get("/cleanup", owner.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("value=\"images\"", html);
        Assert.DoesNotContain("aria-label=\"cleanup.", html);
    }

    [Fact]
    public void A_step_of_the_cleanup_counts_only_what_was_dealt_with_in_its_own_group()
    {
        Assert.Equal("0 / 4", DockerApp.Cleanup.CleanupPlan.Progress(0, 4));
        Assert.Equal("3 / 4", DockerApp.Cleanup.CleanupPlan.Progress(4 - 1, 4));
    }

    [Fact]
    public async Task The_questions_work_without_script_and_the_box_decides_the_copy()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var ask = await kit.Client.SendAsync(kit.Get("/volumes/orphan/confirm/delete", owner.Token), TestContext.Current.CancellationToken);
        var html = await ask.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ask.StatusCode);
        Assert.Contains("name=\"copy\"", html);
        Assert.Contains("checked", html);
        Assert.Contains("action=\"/volumes/orphan/confirm/delete\"", html);

        var used = await kit.Client.SendAsync(kit.Get("/volumes/demo_data/confirm/delete", owner.Token), TestContext.Current.CancellationToken);
        var usedHtml = await used.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("name=\"copy\"", usedHtml);                                       // a volume in use has no button and no box
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/volumes/nope/confirm/delete", owner.Token), TestContext.Current.CancellationToken)).StatusCode);

        // box ticked: a job with a copy
        var done = await kit.Client.SendAsync(kit.Post("/volumes/orphan/confirm/delete", owner.Token, ("copy", "1")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        var job = "/actions/" + Jobs.IdOf(done);                                                // the person stays on the volumes (a note with the job's link)
        Assert.Equal("/volumes", done.Headers.Location!.OriginalString);
        Assert.Equal("ok", (await WaitAsync(kit, job["/actions/".Length..])).Outcome);
        Assert.Single(engine.Made);
        var page = await kit.Client.SendAsync(kit.Get(job, owner.Token), TestContext.Current.CancellationToken);
        Assert.Contains("/copies/", await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));    // the undo link

        // the restore is a post that acts at once (a get leads to the history)
        var copy = (Guid)(await kit.ScalarAsync("select id from copies"))!;
        var back = await kit.Client.SendAsync(kit.Get("/copies/" + copy + "/restore", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, back.StatusCode);
        Assert.Equal("/history", back.Headers.Location!.OriginalString);
        var restored = await kit.Client.SendAsync(kit.Post("/copies/" + copy + "/restore", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, restored.StatusCode);
        Assert.Equal("ok", (await WaitAsync(kit, Jobs.IdOf(restored))).Outcome);
        Assert.True(engine.HasVolume("orphan"));

        // box unticked: no copy
        engine.Clear();
        var helpers = engine.Made.Count;
        var plain = await kit.Client.SendAsync(kit.Post("/volumes/orphan/confirm/delete", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal("ok", (await WaitAsync(kit, Jobs.IdOf(plain))).Outcome);
        Assert.Equal(helpers, engine.Made.Count);

        // the container: a running one is refused on its page, a stopped one is removed by the form
        var runningAsk = await kit.Client.SendAsync(kit.Get("/containers/demo-db-1/confirm/remove", owner.Token), TestContext.Current.CancellationToken);
        Assert.DoesNotContain("action=\"/containers/demo-db-1/confirm/remove\"", await runningAsk.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));      // a running container: the reason, no form
        var removeAsk = await kit.Client.SendAsync(kit.Get("/containers/shop-api-1/confirm/remove", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, removeAsk.StatusCode);
        var removed = await kit.Client.SendAsync(kit.Post("/containers/shop-api-1/confirm/remove", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, removed.StatusCode);
        Assert.Equal("ok", (await WaitAsync(kit, Jobs.IdOf(removed))).Outcome);
        Assert.False(engine.HasContainer("shop-api-1"));

        // a person who may only read has none of these pages
        var reader = await kit.AddPersonAsync("Test Reader", "member");
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Get("/volumes/orphan/confirm/delete", reader.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Post("/volumes/orphan/confirm/delete", reader.Token), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_history_pages_by_cursor_filters_and_shows_the_undo_only_while_it_can_be_done()
    {
        using var folder = new Folder();
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, folder);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        await kit.ScalarAsync("insert into history (at, who_kind, who_id, action, stack, target, result) select now() - make_interval(mins => n), 'person', 'x', case when n % 10 = 0 then 'container.remove' else 'container.start' end, 'demo', 'demo-web-1', case when n % 10 = 0 then 'container_running' else 'ok' end from generate_series(1, 120) n");
        await DeleteAsync(kit, owner.Token, "orphan", copy: true);

        var first = await kit.Client.SendAsync(kit.Get("/history", owner.Token), TestContext.Current.CancellationToken);
        var html = await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("orphan", html);
        // the undo of the deletion just made stands in the panel of its line (a click on the row; the title's link writes it without script)
        var undoOffered = false;
        foreach (System.Text.RegularExpressions.Match line in System.Text.RegularExpressions.Regex.Matches(html, "href=\"(/history\\?panel=[0-9a-f-]+)\"").Take(6))
            undoOffered |= (await (await kit.Client.SendAsync(kit.Get(line.Groups[1].Value, owner.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Contains("/copies/", StringComparison.Ordinal);
        Assert.True(undoOffered, "the newest line has its undo in the panel");
        var next = System.Text.RegularExpressions.Regex.Match(html, "href=\"(/history\\?[^\"]*c=[^\"]+)\"");
        Assert.True(next.Success, "a long list has a way to the next page");
        var second = await kit.Client.SendAsync(kit.Get(System.Net.WebUtility.HtmlDecode(next.Groups[1].Value), owner.Token), TestContext.Current.CancellationToken);
        var secondHtml = await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.DoesNotContain("/copies/", secondHtml);                                            // older lines only

        var errors = await (await kit.Client.SendAsync(kit.Get("/history?f=errors", owner.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("/copies/", errors);
        var rows = System.Text.RegularExpressions.Regex.Count(errors, "demo-web-1");
        Assert.InRange(rows, 1, System.Text.RegularExpressions.Regex.Count(html, "demo-web-1") - 1);        // only the failed lines
        Assert.Equal(HttpStatusCode.OK, (await kit.Client.SendAsync(kit.Get("/history?f=nonsense&c=!!", owner.Token), TestContext.Current.CancellationToken)).StatusCode);   // a wrong filter or cursor is the first page, not a failure
        Assert.Contains("tab=history", await (await kit.Client.SendAsync(kit.Get("/stacks/demo?tab=history", owner.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.OK, (await kit.Client.SendAsync(kit.Get("/stacks/demo?tab=history", owner.Token), TestContext.Current.CancellationToken)).StatusCode);
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Get("/settings/copies", owner.Token), TestContext.Current.CancellationToken)).StatusCode);         // the settings are the administrator's
        Assert.Equal(HttpStatusCode.OK, (await kit.Client.SendAsync(kit.Get("/settings/copies", admin.Token), TestContext.Current.CancellationToken)).StatusCode);
    }
}
