using Base.Data;
using DockerApp.Deploy;

namespace DockerApp.Tests;

/// <summary>The automatic way back names no service that hides behind a profile in a version the rules refuse.</summary>
public partial class DeployTests
{
    [Fact]
    public async Task The_way_back_of_a_failed_update_does_not_start_a_refused_service_behind_a_profile()
    {
        await using var rig = await StartAsync(Health);
        await rig.SeedAsync();
        // the version that runs was saved when the check did not see behind a profile
        var stored = "# config: old\n" + ComposeOld + "  hid:\n    image: registry.example.com/demo/tool:1.0\n    privileged: true\n    profiles: [x]\n";
        await rig.Db.ExecAsync("update stack_versions set compose = $1 where version = 1", default, stored);
        rig.Compose.ConfigMarked("old", Rendered(Old));
        rig.Compose.EveryMarked("old", Rendered(Old).Replace("\"db\":", "\"hid\":{\"image\":\"registry.example.com/demo/tool:1.0\",\"privileged\":true,\"profiles\":[\"x\"]},\"db\":"));
        rig.Compose.Config(Rendered(New));
        rig.Compose.FailOnce("up");
        var done = await rig.DoneAsync(await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2)));
        Assert.Equal(("failed", "rolled_back"), (done.State, done.Code));
        Assert.All(rig.Compose.Calls(), call => Assert.DoesNotContain("hid", call));
        Assert.Contains(rig.Compose.Calls(), call => string.Join(' ', call).EndsWith("up -d --force-recreate --no-deps web", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_data_restore_does_not_start_a_refused_database_service_behind_a_profile()
    {
        await using var rig = await StartAsync(Health, backup: Backup());
        await rig.SeedAsync();
        rig.Engine.VolumesInUse.Clear();
        rig.Engine.SetImage("demo-db-1", "postgres:18");
        // the version that runs was saved when the check did not see behind a profile; its database hides there
        var stored = "# config: old\n" + ComposeOld + "    profiles: [x]\n    privileged: true\n";
        await rig.Db.ExecAsync("update stack_versions set compose = $1 where version = 1", default, stored);
        var web = "{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + Old + "\"}}}";
        rig.Compose.ConfigMarked("old", web);
        rig.Compose.EveryMarked("old", web.Replace("}}}", "},\"db\":{\"image\":\"postgres:18\",\"privileged\":true,\"profiles\":[\"x\"]}}}"));
        rig.Compose.Config(Rendered(New));
        rig.Compose.Effect("up", 1, ("demo-web-1", New));
        rig.Probe.Answer = () => rig.Engine.ImageNow("demo-web-1") == Old;
        var result = await rig.CallAsync<UpdateStackGuarded, UpdateInput, DeployStarted>(new("demo", 2));
        Assert.True(result.Error is null, result.Error?.Code);
        Assert.Equal("rollback_failed", await rig.FinishedAsync(result.Value!.Job));
        Assert.DoesNotContain(rig.Compose.Calls(), call => call[0] == "compose" && call.Contains("up") && call[^1] == "db");
        Assert.Contains(rig.Desk.Status(result.Value.Job).Value!.Log, l => l.Contains("db_start"));
    }
}
