using System.Text.Json;
using DockerApp.Backup;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>The machine backup's answer to a tool stays short enough to be read whole: the sets are heads, what a set left out is read set by set.</summary>
public partial class ToolDoorTests
{
    [Fact]
    public async Task Ten_full_sets_answer_short_with_the_test_and_the_targets_and_one_set_names_what_it_left_out()
    {
        await using var w = await World.StartAsync();
        var store = w.Kit.App.Services.GetRequiredService<BackupStore>();
        var skipped = Enumerable.Range(0, 80).Select(i => new SkippedItem("container-" + i + ":/srv/some/longer/folder", "bind_mount")).ToList();
        var contents = JsonSerializer.Serialize(Enumerable.Range(0, 80).Select(i => new { kind = "volume", stack = "stack-" + i, part = "stack-" + i + "_data", size = 1234567L }), JsonSerializerOptions.Web);
        var at = new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 10; i++)
        {
            var id = Guid.NewGuid();
            await store.InsertRunAsync(id, $"set-202612{i + 1:00}-030000-daily", "daily", at.AddDays(i), null, Ct);
            await store.EndRunAsync(id, at.AddDays(i).AddMinutes(5), "ok", null, null, 123456789, 80, 1, 0, skipped, [], Ct, contents);
        }
        await store.InsertTestAsync(new TestRow(Guid.NewGuid(), at.AddDays(10), "set-20261210-030000-daily", "stack-7", "ok", "tables counted"), Ct);

        var (error, text) = await w.CallAsync("read_machine_backup");
        Assert.False(error, text);
        Assert.True(text.Length < 8000, text.Length + " characters");
        Assert.Contains("stack-7", text);                       // the last test
        Assert.Contains("\"machine\"", text);                    // the target
        Assert.Contains("set-20261201-030000-daily", text);     // all ten sets
        Assert.DoesNotContain("container-3:", text);

        var (failed, one) = await w.CallAsync("read_backup_set", new { set = "set-20261210-030000-daily" });
        Assert.False(failed, one);
        Assert.Contains("container-79:", one);
        Assert.Contains("bind_mount", one);
    }
}
