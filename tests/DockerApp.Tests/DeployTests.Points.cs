using Base.Core;
using Base.Data;
using DockerApp.Copies;
using DockerApp.Deploy;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>The backup before every update and the way back with the data (decision 187), on the stand-in engine, the stand-in `docker` and a backup folder of its own.</summary>
public partial class DeployTests
{
    private static string Backup() => Directory.CreateTempSubdirectory("pointsbackup").FullName;

    /// <summary>A guarded update 1 to 2 of "demo" whose new version is never good until the old one runs again.</summary>
    private static async Task<(string Job, string State)> BadUpdateAsync(Rig rig)
    {
        await rig.SeedAsync();
        rig.Engine.VolumesInUse.Clear();                                                            // the stack is taken down before the data goes back
        rig.Engine.SetImage("demo-db-1", "postgres:18");
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Compose.Effect("up", 3, ("demo-web-1", Old));
        rig.Probe.Answer = () => rig.Engine.ImageNow("demo-web-1") == Old;
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.True(result.Error is null, result.Error?.Code);
        return (result.Value!.Job, await rig.FinishedAsync(result.Value.Job));
    }

    [Fact]
    public async Task A_guarded_update_takes_a_point_with_a_dump_and_a_volume_copy_before_the_new_images_start()
    {
        var folder = Backup();
        await using var rig = await StartAsync(Health, backup: folder);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("ok", await rig.FinishedAsync(result.Value!.Job));
        var calls = rig.Compose.Calls();
        var dump = calls.FindIndex(a => a[0] == "exec");
        var up = calls.FindIndex(a => a[0] == "compose" && a.Contains("up"));
        Assert.InRange(dump, 0, up - 1);                                                         // the dump is made before the new images start
        Assert.Equal(["exec", "-u", "postgres", "demo-db-1", "sh", "-c"], calls[dump][..6]);       // as the system user postgres: a server whose local socket trusts only it (peer) lets it in
        Assert.Contains("pg_dump -Fc", calls[dump][6]);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from update_points where stack = 'demo' and version_before = 1 and version_after = 2"));
        Assert.Equal("db_own|db,volume|demo_data", await rig.ScalarAsync("select string_agg(kind || '|' || name, ',' order by kind) from update_point_files"));
        var file = await rig.ScalarAsync("select path from update_point_files where kind = 'db_own'");
        Assert.Equal("DUMP-1", File.ReadAllText(file));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes("DUMP-1"))), await rig.ScalarAsync("select sha256 from update_point_files where kind = 'db_own'"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from copies where target = 'demo_data'"));
        var view = rig.Desk.View(result.Value.Job)!;
        Assert.Contains("backup", view.Steps.Select(s => s.Key));
        Assert.NotNull(view.PointAt);
    }

    [Fact]
    public async Task A_bad_update_puts_the_volumes_and_the_database_back_starts_the_old_version_and_says_so_in_the_job()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        var (job, state) = await BadUpdateAsync(rig);
        Assert.True(state == "rolled_back", string.Join(" ", rig.Desk.Status(job).Value!.Log));
        Assert.Equal(["config", "pull", "up", "down", "up", "up", "up"], rig.Compose.ComposeCommands());
        Assert.Equal("up -d --no-deps db", string.Join(' ', rig.Compose.Calls().Where(a => a[0] == "compose").ElementAt(4)[^4..]));      // only the database of the old version first
        var lines = rig.Desk.Status(job).Value!.Log;
        Assert.Contains(lines, l => l.Contains("\"data\": \"back\"") && l.Contains("\"from\""));
        Assert.Contains(lines, l => l.Contains("bad_update"));
        var restore = rig.Compose.Calls().FindIndex(a => a[0] == "exec" && a.Contains("-i"));
        Assert.True(restore > 0);
        Assert.Contains("pg_restore", rig.Compose.Calls()[restore].Last());
        Assert.Equal("DUMP-1", rig.Compose.ExecInput(3));                                           // dump (1), ready (2), restore (3)
        Assert.True(rig.Engine.HasVolume("demo_data"));                                             // taken away and made again from the copy
        Assert.Contains(rig.Engine.Requests(), r => r.StartsWith("DELETE") && r.Contains("/volumes/demo_data"));
        Assert.NotNull(rig.Desk.View(job)!.BackAt);
        Assert.Equal("1", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
    }

    [Fact]
    public async Task A_copy_changed_on_disk_is_found_before_any_volume_is_removed_and_the_job_says_so()
    {
        var folder = Backup();
        await using var rig = await StartAsync(Health, backup: folder);
        var changed = false;
        await rig.SeedAsync();
        rig.Engine.VolumesInUse.Clear();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Probe.Answer = () =>
        {
            if (!changed) { changed = true; foreach (var f in Directory.GetFiles(folder, "vol-*.tar.gz")) File.AppendAllText(f, "tampered"); }
            return false;
        };
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("rollback_failed", await rig.FinishedAsync(result.Value!.Job));
        Assert.DoesNotContain(rig.Engine.Requests(), r => r.StartsWith("DELETE") && r.Contains("/volumes/"));       // nothing was removed
        Assert.True(rig.Engine.HasVolume("demo_data"));
        Assert.Contains(rig.Desk.Status(result.Value.Job).Value!.Log, l => l.Contains("volume_changed"));
        Assert.DoesNotContain("up", rig.Compose.ComposeCommands().Skip(4));                                           // config pull up down, and nothing more
    }

    [Fact]
    public async Task A_database_that_cannot_be_put_back_leaves_the_stack_stopped_with_a_line_and_a_hub_notice()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        rig.Compose.FailExec(3);                                                                    // the restore
        var (job, state) = await BadUpdateAsync(rig);
        Assert.Equal("rollback_failed", state);
        Assert.Equal(["config", "pull", "up", "down", "up"], rig.Compose.ComposeCommands());      // the old version is never started on half-restored data
        Assert.Contains(rig.Desk.Status(job).Value!.Log, l => l.Contains("\"stack\": \"stopped\""));
        Assert.Contains(rig.Desk.Status(job).Value!.Log, l => l.Contains("\"step\": \"db_restore\"") && l.Contains("\"reason\": \"boom\""));   // why it failed: the last line the program wrote to its errors
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'data_back_failed'"));
    }

    [Fact]
    public async Task Without_a_backup_folder_or_room_a_tool_is_refused_backup_space_and_a_person_may_go_on_without_the_point()
    {
        await using var rig = await StartAsync(Health, backup: Path.Combine(Path.GetTempPath(), "no-such-backup-folder-" + Guid.NewGuid().ToString("N")));
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var tool = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("backup_space", tool.Error!.Code);
        Assert.DoesNotContain("up", rig.Compose.ComposeCommands());
        var person = new Actor("person", "Test Owner", null);
        Assert.Equal("backup_space", (await rig.Desk.UpdateAsync(person, null, "demo", 2, true, default)).Error!.Code);        // a person is asked first
        var go = await rig.Desk.UpdateAsync(person, null, "demo", 2, true, default, noPoint: true);
        Assert.Equal("ok", await rig.FinishedAsync(go.Value!.Job));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_points"));
    }

    [Fact]
    public async Task A_failed_point_offers_a_person_to_go_on_without_a_backup_and_the_same_roll_out_runs_with_no_point_and_a_tool_cannot()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Compose.FailExec(1);                                                                   // the dump of the point fails
        var person = new Actor("person", "Test Owner", null);
        var first = await rig.Desk.UpdateAsync(person, null, "demo", 2, true, default);
        Assert.True(first.Ok, first.Error?.Code);
        Assert.Equal("failed", await rig.FinishedAsync(first.Value!.Job));
        Assert.Equal("backup_failed", rig.Desk.View(first.Value.Job)!.Outcome);
        Assert.DoesNotContain("up", rig.Compose.ComposeCommands());
        var view = rig.Desk.View(first.Value.Job)!;
        Assert.True(view.WithoutBackup);
        var page = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/actions/" + first.Value.Job, rig.Owner), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("/actions/" + first.Value.Job + "/without-backup", page);
        var question = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/actions/" + first.Value.Job + "/without-backup", rig.Owner), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("without-backup", question);

        // a tool cannot skip, and its own backup_failed shows no button
        Assert.Equal("needs_person", (await rig.Desk.ContinueWithoutBackupAsync(new Actor("tool", "t", null), null, first.Value.Job, false, default)).Error!.Code);

        var again = await rig.Kit.Client.SendAsync(rig.Kit.Post("/actions/" + first.Value.Job + "/without-backup", rig.Owner), TestContext.Current.CancellationToken);
        Assert.True((int)again.StatusCode < 400, again.StatusCode.ToString());
        var next = rig.Desk.View(first.Value.Job)!;
        Assert.False(next.WithoutBackup);                                                          // continued once
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_points"));
        for (var i = 0; i < 200 && !rig.Compose.ComposeCommands().Contains("up"); i++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.Contains("up", rig.Compose.ComposeCommands());
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_points"));
    }

    [Fact]
    public async Task A_tools_failed_point_stays_a_failure_without_a_button()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.FailExec(1);
        var tool = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("failed", await rig.FinishedAsync(tool.Value!.Job));
        Assert.Equal("backup_failed", rig.Desk.View(tool.Value.Job)!.Outcome);
        Assert.False(rig.Desk.View(tool.Value.Job)!.WithoutBackup);
        Assert.Equal("not_continuable", (await rig.Desk.ContinueWithoutBackupAsync(new Actor("person", "Test Owner", null), null, tool.Value.Job, true, default)).Error!.Code);
    }

    [Fact]
    public async Task A_point_is_removed_with_its_dump_after_its_days()
    {
        var folder = Backup();
        await using var rig = await StartAsync(Health, backup: folder);
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("ok", await rig.FinishedAsync(result.Value!.Job));
        var dump = await rig.ScalarAsync("select path from update_point_files where kind = 'db_own'");
        var points = rig.Kit.App.Services.GetRequiredService<PointDesk>();
        Assert.Equal(7, (long)Math.Round((DateTimeOffset.Parse(await rig.ScalarAsync("select expires_at from update_points")) - DateTimeOffset.Parse(await rig.ScalarAsync("select created_at from update_points"))).TotalDays));
        Assert.Equal(0, await points.RemoveExpiredAsync(default));                                  // not yet
        Assert.True(File.Exists(dump));
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default)) { await tx.ExecAsync("update update_points set created_at = created_at - interval '8 days', expires_at = expires_at - interval '8 days'", default); await tx.CommitAsync(default); }
        Assert.Equal(1, await points.RemoveExpiredAsync(default));
        Assert.False(File.Exists(dump));
        Assert.NotEqual("", await rig.ScalarAsync("select removed_at from update_points"));
        Assert.Null(await points.ForStepAsync("demo", 1, 2, default));                              // an old point offers no way back with data
    }

    [Fact]
    public async Task A_way_back_by_hand_takes_the_data_only_when_it_is_asked_for_and_a_point_for_that_step_exists()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        await rig.SeedAsync();
        rig.Engine.VolumesInUse.Clear();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Compose.Effect("up", 3, ("demo-web-1", Old));
        var forward = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("ok", await rig.FinishedAsync(forward.Value!.Job));                          // makes the point of 1 to 2
        rig.Compose.Config(Rendered(Old));
        var back = await rig.CallAsync<RollbackStack, RollbackInput, DeployStarted>(new("demo", true));
        Assert.True(back.Error is null, back.Error?.Code);
        Assert.Equal("ok", await rig.FinishedAsync(back.Value!.Job));
        Assert.Contains("down", rig.Compose.ComposeCommands());
        Assert.Contains(rig.Compose.Calls(), a => a[0] == "exec" && a.Contains("-i"));          // the dump was restored
        Assert.NotNull(rig.Desk.View(back.Value.Job)!.BackAt);
        // without a point for that step the choice is refused, and nothing is touched
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default)) { await tx.ExecAsync("delete from update_points where version_before = 1 and version_after = 2", default); await tx.CommitAsync(default); }
        await using (var tx = await SqlTx.BeginAsync(rig.Db, default)) { await tx.ExecAsync("update stacks set current_version = 2 where name = 'demo'", default); await tx.CommitAsync(default); }
        var calls = rig.Compose.Calls().Count;
        Assert.Equal("no_point", (await rig.CallAsync<RollbackStack, RollbackInput, DeployStarted>(new("demo", true))).Error?.Code);
        Assert.Equal(calls, rig.Compose.Calls().Count);
    }

    [Fact]
    public void The_shared_server_dump_and_restore_name_only_the_apps_own_database_as_an_argument()
    {
        var dump = PointDesk.SharedDumpCommand("app_shop_g1");
        Assert.Equal(["sh", "-c", PointDesk.PgUser + "exec pg_dump -Fc -U \"$U\" -d \"$0\"", "app_shop_g1"], dump);
        Assert.DoesNotContain("app_shop", dump[2]);                                                 // the name only as an argument
        var restore = PointDesk.SharedRestoreCommand("app_shop_g1", "app_shop");
        Assert.Equal(["app_shop_g1", "app_shop"], restore[3..]);
        Assert.DoesNotContain("app_shop", restore[2]);                                              // no name in the shell line itself
        Assert.DoesNotContain("--all", string.Join(' ', dump));
        // an own postgres is restored into a fresh database: dropped, then made again by --create from template1 (and never in one transaction)
        var own = PointDesk.RestoreCommand("postgres")[2];
        Assert.Contains("dropdb --if-exists", own);
        Assert.Contains("pg_restore --create", own);
        Assert.Contains("template1", own);
        Assert.DoesNotContain("--single-transaction", own);
        Assert.DoesNotContain("--clean", own);
        Assert.Contains("--add-drop-database", PointDesk.DumpCommand("mariadb")[2]);
        Assert.True(PointDesk.Excluded("docker-app") && PointDesk.Excluded("db") && !PointDesk.Excluded("demo"));
    }

    [Fact]
    public async Task The_pages_ask_the_short_question_when_there_is_no_room_and_the_yes_goes_on_without_the_point_and_a_tool_cannot_say_it()
    {
        await using var rig = await StartAsync(Health, backup: Path.Combine(Path.GetTempPath(), "no-such-backup-folder-" + Guid.NewGuid().ToString("N")));
        await rig.SeedAsync("demo", current: 2);
        rig.Compose.Config(Rendered(New));                                                          // what runs (the old image) differs from the file, so there is a roll-out and a point
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        async Task<(System.Net.HttpStatusCode Status, string Body)> PostAsync(string url, params (string, string)[] fields)
        {
            var response = await rig.Kit.Client.SendAsync(rig.Kit.Post(url, rig.Owner, fields), TestContext.Current.CancellationToken);
            return (response.StatusCode, response.Headers.Location + await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
        // the stack page: the question, with the yes posting skip=1 for the same action
        var asked = await PostAsync("/stacks/demo", ("do", "update"));
        Assert.Contains("Trotzdem ohne Sicherung aktualisieren?", asked.Body);
        Assert.Contains("name=\"skip\"", asked.Body);
        Assert.Contains("name=\"do\"", asked.Body);
        Assert.DoesNotContain("up", rig.Compose.ComposeCommands());
        // the version page: the same question for the put-back
        var back = await PostAsync("/stacks/demo/versions/1/restore");
        Assert.Contains("Trotzdem ohne Sicherung aktualisieren?", back.Body);
        Assert.Contains("name=\"skip\"", back.Body);
        // a tool cannot skip it, a person's yes goes on
        var tool = await rig.Desk.UpdateAsync(new Actor("tool", "t", null), null, "demo", 1, false, default, noPoint: true);
        Assert.Equal("backup_space", tool.Error?.Code);
        var yes = await PostAsync("/stacks/demo", ("do", "update"), ("skip", "1"));
        Assert.True((int)yes.Status is 302 or 303, yes.Status.ToString());
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_points"));
    }

    [Fact]
    public async Task The_version_list_marks_the_versions_that_a_point_leads_back_to_so_the_row_menu_can_offer_the_data()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        await rig.SeedAsync();
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.Equal("ok", await rig.FinishedAsync(result.Value!.Job));
        var list = await rig.CallAsync<DockerApp.Versions.ReadStackVersions, DockerApp.Machine.StackName, DockerApp.Versions.VersionList>(new("demo"));
        Assert.Equal([true, false], list.Value!.Rows.OrderBy(r => r.Version).Select(r => r.Point));
        var html = (await rig.Kit.Client.SendAsync(rig.Kit.Get("/stacks/demo?tab=versions", rig.Owner), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("mit den Daten vom Punkt", await html);
    }
}
