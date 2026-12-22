using System.Net;
using Base.Web.Desk;
using DockerApp.Events;
using DockerApp.Backup;
using Base.Data;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Decision 207: the messages of a nearly full disk (once, with its numbers, again only after the disk was under the lower mark), the app's source of the base's search (names only, the page's permission) and the widget "Docker".
/// The message of a failed update is asserted where an update fails (DeployTests, UpdateDeskTests). Needs BASE_TEST_DB except for the pure rules.
/// </summary>
public class NoticeSearchWidgetTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Fact]
    public void The_disk_is_told_past_85_and_again_only_after_it_was_under_80()
    {
        Assert.Equal((false, false), EventRules.Disk(100, 15, false));      // 85 %: not past it
        Assert.Equal((true, true), EventRules.Disk(100, 14, false));
        Assert.Equal((false, true), EventRules.Disk(100, 5, true));
        Assert.Equal((false, true), EventRules.Disk(100, 20, true));        // 80 % is not yet under it
        Assert.Equal((false, false), EventRules.Disk(100, 21, true));
        Assert.Equal((false, false), EventRules.Disk(100, 18, false));      // 82 % between the marks, nothing sent yet
        Assert.Equal((false, true), EventRules.Disk(0, 0, true));           // an unreadable disk says and forgets nothing
    }

    [Fact]
    public async Task A_full_disk_is_one_message_with_the_numbers_and_the_switch_holds_it_back()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var notices = kit.App.Services.GetRequiredService<Notices>();
        var settings = kit.App.Services.GetRequiredService<Base.Web.Settings.SettingsStore>();
        var ct = TestContext.Current.CancellationToken;
        async Task<string> Count() => (await kit.ScalarAsync("select count(*)::text from hub_messages where kind = 'disk_low'"))!.ToString()!;

        await settings.SetInstanceAsync(EventRules.PushDiskKey, "false", ct);
        await notices.DiskAsync(100 * Gb, 10 * Gb, ct);
        Assert.Equal("0", await Count());
        await settings.SetInstanceAsync(EventRules.PushDiskKey, "true", ct);
        await notices.DiskAsync(100 * Gb, 10 * Gb, ct);
        await notices.DiskAsync(100 * Gb, 9 * Gb, ct);
        Assert.Equal("1", await Count());
        Assert.Equal("Die Platte, auf der Docker liegt, ist zu 90 % voll, 10,0 GB frei.|/volumes", await kit.ScalarAsync("select body || '|' || href from hub_messages"));
        // sent: the next one waits for under 80 %
        await kit.ScalarAsync("delete from hub_messages");       // as if it had gone out
        await notices.DiskAsync(100 * Gb, 18 * Gb, ct);
        await notices.DiskAsync(100 * Gb, 8 * Gb, ct);
        Assert.Equal("0", await Count());
        await notices.DiskAsync(100 * Gb, 30 * Gb, ct);
        await notices.DiskAsync(100 * Gb, 8 * Gb, ct);
        Assert.Equal("1", await Count());
    }
}
