using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The update window's look (slice 6, decision 74) with a clock that is moved by hand: it does nothing while the window is off or closed, it updates what is ready when the window is open, and a core update is asked of the core program only when JulOS says that
/// nobody uses it (no word at all counts as in use, decision 63), once a night. Needs the test database (BASE_TEST_DB).
/// </summary>
public class UpdateRunnerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static async Task OpenAsync(UpdateDeskTests.Rig rig, ManualTime clock, bool open)
    {
        var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), rig.Kit.App.Services.GetRequiredService<Zones>().Default);
        await rig.SetAsync(UpdateRules.WindowOnKey, "true");
        await rig.SetAsync(UpdateRules.WindowDaysKey, "\"all\"");
        await rig.SetAsync(UpdateRules.WindowStartKey, (open ? local.Hour : (local.Hour + 6) % 24).ToString());
        await rig.SetAsync(UpdateRules.WindowHoursKey, "2");
    }

    private static async Task ResetAsync(UpdateDeskTests.Rig rig) => await rig.Db.ExecAsync("delete from instance_settings where key like 'updates.%'", default);

    [Fact]
    public async Task While_the_window_is_off_or_closed_nothing_runs_and_when_it_is_open_what_is_ready_is_updated()
    {
        var clock = new ManualTime(Start);
        await using var rig = await UpdateDeskTests.StartAsync(clock: clock);
        try
        {
            await ResetAsync(rig);
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));                          // off by default
            await OpenAsync(rig, clock, open: false);
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));
            Assert.Empty(rig.Compose.Commands());
            await OpenAsync(rig, clock, open: true);
            rig.Compose.Config("{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"registry.example.com/demo/web:1.1\"},\"db\":{\"image\":\"postgres:18\"}}}");
            rig.Compose.Effect("up", 1, ("demo-web-1", "registry.example.com/demo/web:1.1"));
            var (run, core) = await rig.Runner.TickAsync(default);
            Assert.NotNull(run);
            Assert.Null(core);
            for (var i = 0; i < 400 && rig.Runner.Find(run)!.Finished is null; i++) await Task.Delay(25, TestContext.Current.CancellationToken);
            Assert.NotNull(rig.Runner.Find(run)!.Finished);
            Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
            Assert.Equal("window", await rig.ScalarAsync("select who_kind from history where action = 'update.run'"));
        }
        finally { await ResetAsync(rig); }
    }

    [Fact]
    public async Task A_stack_with_auto_update_off_is_left_alone_by_the_window()
    {
        var clock = new ManualTime(Start);
        await using var rig = await UpdateDeskTests.StartAsync(autoUpdate: false, clock: clock);
        try
        {
            await OpenAsync(rig, clock, open: true);
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));
            Assert.Empty(rig.Compose.Commands());
        }
        finally { await ResetAsync(rig); }
    }

    [Fact]
    public async Task A_core_update_waits_while_JulOS_is_in_use_or_unknown_and_is_asked_once_when_nobody_uses_it()
    {
        var clock = new ManualTime(Start);
        await using var rig = await UpdateDeskTests.StartAsync(autoUpdate: false, clock: clock);
        try
        {
            rig.Registry.Tags["caddy/web"] = ["1.0", "1.1"];
            await rig.AddStackAsync("caddy", "core", "services:\n  web:\n    image: registry.example.com/caddy/web:1.0\n", autoUpdate: true);
            await OpenAsync(rig, clock, open: true);
            var activity = Path.Combine(rig.Data, "core", CoreRequests.ActivityFile);
            var request = Path.Combine(rig.Data, "core", "update-caddy.request.json");
            void Said(int sessions) { Directory.CreateDirectory(Path.GetDirectoryName(activity)!); File.WriteAllText(activity, "{\"v\":1,\"active_sessions\":" + sessions + ",\"at\":\"" + clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\"}"); }

            // night 1: JulOS says nothing at all: it counts as in use, the update waits, and nothing is asked for the rest of the night
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));
            Assert.False(File.Exists(request));
            Assert.Equal("julos_in_use", await rig.ScalarAsync("select result from history where action = 'update.core_request'"));
            Said(0);
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));
            Assert.False(File.Exists(request));

            // night 2: somebody is on it
            clock.Advance(TimeSpan.FromDays(1)); await OpenAsync(rig, clock, open: true); Said(1);
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));
            Assert.False(File.Exists(request));

            // night 3: nobody: it is asked, with the stack and the versions only, and not a second time
            clock.Advance(TimeSpan.FromDays(1)); await OpenAsync(rig, clock, open: true); Said(0);
            Assert.Equal((null, "caddy"), await rig.Runner.TickAsync(default));
            Assert.True(File.Exists(request));
            Assert.Contains("\"from\":\"1.0\"", File.ReadAllText(request));
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));
            Assert.Empty(rig.Compose.Commands());                                                    // the app itself never ran Compose for a core stack
        }
        finally { await ResetAsync(rig); }
    }

    [Fact]
    public async Task A_core_stack_with_only_a_major_version_is_never_asked_for_by_the_window()
    {
        var clock = new ManualTime(Start);
        await using var rig = await UpdateDeskTests.StartAsync(autoUpdate: false, clock: clock);
        try
        {
            rig.Registry.Tags["caddy/web"] = ["1.0", "2.0"];
            await rig.AddStackAsync("caddy", "core", "services:\n  web:\n    image: registry.example.com/caddy/web:1.0\n", autoUpdate: true);
            await OpenAsync(rig, clock, open: true);
            var activity = Path.Combine(rig.Data, "core", CoreRequests.ActivityFile);
            Directory.CreateDirectory(Path.GetDirectoryName(activity)!);
            File.WriteAllText(activity, "{\"v\":1,\"active_sessions\":0,\"at\":\"" + clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\"}");
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));
            Assert.False(File.Exists(Path.Combine(rig.Data, "core", "update-caddy.request.json")));
        }
        finally { await ResetAsync(rig); }
    }

    [Fact]
    public async Task A_core_update_the_core_program_put_back_is_held_and_not_asked_again_the_next_night()
    {
        var clock = new ManualTime(Start);
        await using var rig = await UpdateDeskTests.StartAsync(autoUpdate: false, clock: clock);
        try
        {
            rig.Registry.Tags["caddy/web"] = ["1.0", "1.1"];
            await rig.AddStackAsync("caddy", "core", "services:\n  web:\n    image: registry.example.com/caddy/web:1.0\n", autoUpdate: true);
            await OpenAsync(rig, clock, open: true);
            var activity = Path.Combine(rig.Data, "core", CoreRequests.ActivityFile);
            var request = Path.Combine(rig.Data, "core", "update-caddy.request.json");
            void Said() { Directory.CreateDirectory(Path.GetDirectoryName(activity)!); File.WriteAllText(activity, "{\"v\":1,\"active_sessions\":0,\"at\":\"" + clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\"}"); }
            Said();
            Assert.Equal((null, "caddy"), await rig.Runner.TickAsync(default));
            File.WriteAllText(Path.Combine(rig.Data, "core", "update-caddy.result.json"), "{\"v\":1,\"state\":\"put_back\",\"at\":\"" + clock.GetUtcNow().AddMinutes(5).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\"}");

            clock.Advance(TimeSpan.FromDays(1)); await OpenAsync(rig, clock, open: true); Said();
            Assert.Equal((null, null), await rig.Runner.TickAsync(default));                         // the answer is settled and the target is held
            Assert.False(File.Exists(request));
            Assert.Equal("1", await rig.ScalarAsync("select count(*) from update_failures where stack = 'caddy' and result = 'put_back'"));
        }
        finally { await ResetAsync(rig); await rig.Db.ExecAsync("delete from update_failures", default); }
    }
}
