using Base.Core;
using Base.Data;
using DockerApp.Deploy;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>The wall against another database major (decision 221), the way back that finds its way (decisions 222, 223) and the saved version that is rolled out whoever left (decision 225).</summary>
public partial class DeployTests
{
    private const string Compose19 = "services:\n  web:\n    image: " + Old + "\n  db:\n    image: postgres:19\n";

    private static string RenderedDb(string web, string db) => "{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + web + "\"},\"db\":{\"image\":\"" + db + "\"}}}";

    private static readonly Actor Clicking = new("person", "Test Owner", null);

    private static void DatabaseKeepsData(Rig rig)
    {
        rig.Engine.SetImage("demo-db-1", "postgres:18");
        rig.Engine.MountsOf["demo-db-1"] = [("demo_pg", "/var/lib/postgresql", null, false)];
        rig.Engine.AddVolume("demo_pg", "demo", "pg");
        rig.Engine.VolumesInUse.Clear();
    }

    [Fact]
    public async Task A_roll_out_that_moves_a_database_to_another_major_is_refused_before_anything_is_pulled_or_stopped_and_says_so_in_the_history()
    {
        await using var rig = await StartAsync(backup: Backup());
        await rig.SeedAsync(versions: 1);
        DatabaseKeepsData(rig);
        rig.Compose.Config(RenderedDb(Old, "postgres:19"));
        var saved = await rig.Desk.SaveAsync(Clicking, null, "demo", Compose19, null, "the major", null, true, "stack.edit", TestContext.Current.CancellationToken);
        Assert.True(saved.Ok, saved.Error?.Code);
        Assert.Equal("database_major", saved.Value!.DeployError);
        Assert.DoesNotContain("pull", rig.Compose.ComposeCommands());
        Assert.DoesNotContain("up", rig.Compose.ComposeCommands());
        Assert.DoesNotContain(rig.Engine.Writes(), w => w.Contains("/stop"));
        Assert.Equal("failed:database_major|version 2", await rig.ScalarAsync("select result || '|' || target from history where action = 'stack.update'"));
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        // the plain update of that version is refused the same way, by a tool too
        Assert.Equal("database_major", (await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2))).Error?.Code);
    }

    [Fact]
    public async Task After_a_wrong_major_step_the_earlier_version_goes_back_by_a_copy_of_the_folder()
    {
        await using var rig = await StartAsync(backup: Backup());
        await rig.SeedAsync(versions: 1);
        DatabaseKeepsData(rig);
        rig.Engine.BrokenImages.Add("postgres:19");
        rig.Kit.App.Services.GetRequiredService<MajorWall>().Off = true;                        // the wrong step, as the app made it before there was a wall
        rig.Compose.Config(RenderedDb(Old, "postgres:19"));
        rig.Compose.Effect("up", 1, ("demo-db-1", "postgres:19"));
        var step = await rig.Desk.SaveAsync(Clicking, null, "demo", Compose19, null, "the major", null, true, "stack.edit", TestContext.Current.CancellationToken, wait: true);
        Assert.Equal("not_running", step.Value!.DeployError);
        rig.Kit.App.Services.GetRequiredService<MajorWall>().Off = false;

        rig.Compose.Config(RenderedDb(Old, "postgres:18"));
        rig.Compose.Effect("up", 2, ("demo-db-1", "postgres:18"));
        var back = await rig.Desk.RestoreAsync(Clicking, null, "demo", 1, true, TestContext.Current.CancellationToken, wait: true);
        Assert.True(back.Ok && back.Value!.DeployError is null, back.Error?.Code ?? back.Value?.DeployError);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from update_point_files where kind = 'volume' and name = 'demo_pg' and engine = 'postgres'"));      // the folder as it is, marked raw
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Contains(rig.Engine.Writes(), w => w.Contains("/stop"));
        Assert.Equal("running", rig.Engine.StateOf("demo-web-1"));
    }

    [Fact]
    public async Task A_way_back_whose_dump_and_copy_both_fail_stops_with_the_containers_as_they_were_and_a_person_may_go_on()
    {
        await using var rig = await StartAsync(backup: Backup());
        await rig.SeedAsync(current: 2);
        DatabaseKeepsData(rig);
        rig.Engine.SetImage("demo-web-1", New);
        rig.Compose.Config(Rendered(Old));
        rig.Compose.FailExec(1);                        // the dump
        rig.Engine.HelperFails = true;                  // the copy
        var back = await rig.Desk.RestoreAsync(Clicking, null, "demo", 1, true, TestContext.Current.CancellationToken);
        Assert.True(back.Ok, back.Error?.Code);
        var job = back.Value!.Deploy!.Job;
        Assert.Equal("failed", await rig.FinishedAsync(job));
        Assert.Equal("cold_copy_failed", rig.Desk.View(job)!.Outcome);
        Assert.True(rig.Desk.View(job)!.WithoutBackup);
        Assert.DoesNotContain("up", rig.Compose.ComposeCommands());
        Assert.Equal("running", rig.Engine.StateOf("demo-web-1"));
        Assert.Equal("running", rig.Engine.StateOf("demo-db-1"));
    }

    /// <summary>The way back the app takes by itself after an update that just failed: the call <c>UpdateDesk</c> makes.</summary>
    private static Task<Result<SaveResult>> TakeBackAsync(Rig rig) => rig.Desk.RestoreAsync(Clicking, null, "demo", 1, false, TestContext.Current.CancellationToken, stepBack: true, wayBack: true);

    private static async Task ForwardAsync(Rig rig)
    {
        await rig.SeedAsync();
        DatabaseKeepsData(rig);
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var forward = await rig.CallAsync<UpdateStack, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("ok", await rig.FinishedAsync(forward.Value!.Job));
        rig.Compose.Config(Rendered(Old));
        rig.Engine.Clear();
    }

    /// <summary>The name of the dump the point before the update 1 to 2 holds.</summary>
    private static async Task<string> DumpBeforeTheUpdateAsync(Rig rig) =>
        Path.GetFileName(await rig.ScalarAsync("select f.path from update_point_files f join update_points p on p.id = f.point_id where p.version_before = 1 and p.version_after = 2 and f.kind = 'db_own'"));

    private static void NothingWasPutBack(Rig rig)
    {
        Assert.DoesNotContain("down", rig.Compose.ComposeCommands());
        Assert.DoesNotContain(rig.Compose.Calls(), a => a[0] == "exec" && a.Contains("-i"));                        // no dump restored
        Assert.DoesNotContain(rig.Engine.Requests(), r => r.StartsWith("DELETE") && r.Contains("/volumes/"));       // no volume taken away
    }

    [Fact]
    public async Task The_automatic_way_back_puts_the_data_from_before_the_update_back_once_and_a_second_failure_names_the_copies()
    {
        await using var rig = await StartAsync(backup: Backup());
        await ForwardAsync(rig);                                                             // up 2 changes nothing: the old version is not there
        var back = await TakeBackAsync(rig);
        var job = back.Value!.Deploy!.Job;
        Assert.Equal("failed", await rig.FinishedAsync(job));
        Assert.Contains("down", rig.Compose.ComposeCommands());
        Assert.Contains(rig.Compose.Calls(), a => a[0] == "exec" && a.Contains("-i"));      // the dump from before the update was restored
        var view = rig.Desk.View(job)!;
        Assert.NotNull(view.BackAt);
        Assert.NotNull(view.Kept);
        Assert.Contains(await DumpBeforeTheUpdateAsync(rig), view.Kept);
        Assert.Contains("vol-", view.Kept);
        Assert.Equal(view.Kept[..Math.Min(200, view.Kept.Length)], await rig.ScalarAsync("select target from history where action = 'stack.data_kept'"));
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from update_points"));          // the present state was kept first, and nothing was removed
    }

    [Fact]
    public async Task A_persons_earlier_version_that_is_not_good_leaves_the_data_as_it_is_and_names_the_copies()
    {
        await using var rig = await StartAsync(backup: Backup());
        await ForwardAsync(rig);
        var back = await rig.Desk.RestoreAsync(Clicking, null, "demo", 1, true, TestContext.Current.CancellationToken);
        var job = back.Value!.Deploy!.Job;
        Assert.Equal("failed", await rig.FinishedAsync(job));
        var view = rig.Desk.View(job)!;
        Assert.Equal("not_running", rig.Desk.Status(job).Value!.Code);
        NothingWasPutBack(rig);
        Assert.Null(view.BackAt);
        Assert.Contains(await DumpBeforeTheUpdateAsync(rig), view.Kept);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from history where action = 'stack.data_kept'"));
    }

    [Fact]
    public async Task A_persons_earlier_version_under_the_guard_leaves_the_data_as_it_is_and_names_the_copies()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        await ForwardAsync(rig);                                                             // the new image stays: the earlier version is never good
        var back = await rig.Desk.RestoreAsync(Clicking, null, "demo", 1, true, TestContext.Current.CancellationToken);
        var job = back.Value!.Deploy!.Job;
        Assert.Equal("rolled_back", await rig.FinishedAsync(job));                            // the version that was left runs again, as the guard always did
        NothingWasPutBack(rig);
        var view = rig.Desk.View(job)!;
        Assert.Null(view.BackAt);
        Assert.Contains(await DumpBeforeTheUpdateAsync(rig), view.Kept);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
    }

    [Fact]
    public async Task The_data_from_before_the_update_brings_the_guarded_automatic_way_back_up()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        await ForwardAsync(rig);
        rig.Compose.Effect("up", 4, ("demo-web-1", Old));            // not before the way back's own `up` (2): only once the data goes back
        var back = await TakeBackAsync(rig);
        var job = back.Value!.Deploy!.Job;
        Assert.Equal("ok", await rig.FinishedAsync(job));
        Assert.Contains(rig.Desk.Status(job).Value!.Log, l => l.Contains("from_before_the_update"));
        Assert.Equal("3", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
    }

    [Fact]
    public async Task A_version_stored_for_a_caller_that_left_is_rolled_out_all_the_same()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync(versions: 1);
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        // the save waits at its line of the security history, which comes right after the version is stored: the caller leaves there
        var key = Random.Shared.NextInt64(1, long.MaxValue);
        await using var held = await rig.Db.OpenConnectionAsync(TestContext.Current.CancellationToken);
        async Task HoldAsync(string sql) { await using var cmd = held.CreateCommand(); cmd.CommandText = sql; await cmd.ExecuteNonQueryAsync(TestContext.Current.CancellationToken); }
        await HoldAsync($"select pg_advisory_lock({key})");
        await rig.Db.ExecAsync($"create function hold_saved() returns trigger language plpgsql as $$ begin if new.event = 'deploy.version_saved' then perform pg_advisory_xact_lock({key}); end if; return new; end $$", default);
        await rig.Db.ExecAsync("create trigger hold_saved before insert on account_audit for each row execute function hold_saved()", default);
        using var caller = new CancellationTokenSource();
        var save = rig.Desk.SaveAsync(Clicking, null, "demo", ComposeNew, null, "the new image", null, true, "stack.edit", caller.Token);
        for (var i = 0; i < 400 && await rig.ScalarAsync("select count(*) from stack_versions") != "2"; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        caller.Cancel();
        await HoldAsync($"select pg_advisory_unlock({key})");
        var saved = await save;
        Assert.True(saved.Ok, saved.Error?.Code);
        Assert.NotNull(saved.Value!.Deploy);
        Assert.Equal("ok", await rig.FinishedAsync(saved.Value.Deploy!.Job));
        Assert.Equal("ok", await rig.ScalarAsync("select result from history where action = 'stack.update'"));
    }
}
