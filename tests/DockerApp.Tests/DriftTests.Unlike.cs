using System.Net.Http;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// What runs has something no file says and the image is the stored one (decision 248): no update is rolled out over it, by a click, the window or a tool; a person's own edit is; and the lists and pages offer no "update now" for such a stack.
/// </summary>
public partial class DriftTests
{
    private static void Differ(Rig rig, string kind)
    {
        const string box = "dr-web-1";
        switch (kind)
        {
            case "ports": rig.Engine.HostOf[box] = new() { ["PortBindings"] = new Dictionary<string, object[]> { ["80/tcp"] = [new { HostIp = "127.0.0.1", HostPort = "8081" }], ["9000/tcp"] = [new { HostIp = "127.0.0.1", HostPort = "9000" }] } }; break;
            case "volumes": rig.Engine.MountsOf[box] = [("dr_data", "/data", null, false), ("dr_extra", "/extra", null, false)]; break;
            case "networks": rig.Engine.NamesOn[box] = new() { ["dr_default"] = [box, "web"], ["other"] = [box, "web"] }; break;
            case "group_add": rig.Engine.HostOf[box] = new() { ["GroupAdd"] = new[] { "999" } }; break;
            case "devices": rig.Engine.HostOf[box] = new() { ["Devices"] = new[] { new { PathOnHost = "/dev/x", PathInContainer = "/dev/x", CgroupPermissions = "rwm" } } }; break;
            case "security_opt": rig.Engine.HostOf[box] = new() { ["SecurityOpt"] = new[] { "apparmor=unconfined" } }; break;
            case "mem_limit": rig.Engine.HostOf[box] = new() { ["Memory"] = 268435456L }; break;
            default: rig.Engine.EnvOf[box] = ["TOKEN=" + FakeEngine.Secret, "MODE=prod", "PATH=/usr/bin", "EXTRA=hidden-value"]; break;
        }
    }

    // a file whose settings are written in one line: nothing can be drawn into it, so a setting it does not name is one no file says
    private static string OneLine() => Full.Replace("    environment:\n      TOKEN: " + FakeEngine.Secret + "\n      MODE: prod\n", "    environment: {\"TOKEN\": \"" + FakeEngine.Secret + "\", \"MODE\": \"prod\"}\n", StringComparison.Ordinal);

    private static UpdateCandidate Newer() => new("dr", "family", "web", Old, "registry.example.com/dr/web:1.1", "1.0", "1.1", "registry", "minor", null, null, null, false, true, false, true);

    [Theory]
    [InlineData("ports")]
    [InlineData("volumes")]
    [InlineData("networks")]
    [InlineData("group_add")]
    [InlineData("devices")]
    [InlineData("security_opt")]
    [InlineData("mem_limit")]
    [InlineData("env EXTRA")]
    public async Task Something_that_runs_and_no_file_says_refuses_every_update_with_an_equal_image(string kind)
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: Old);
        await rig.SeedAsync("dr", compose: kind.StartsWith("env", StringComparison.Ordinal) ? OneLine() : Full);
        Differ(rig, kind);
        var ct = TestContext.Current.CancellationToken;
        rig.Engine.Clear();
        foreach (var byClick in new[] { true, false })
        {
            var refused = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", null, byClick, ct);
            Assert.Equal("runs_unlike_stored", refused.Error?.Code);
            Assert.Contains("web " + kind, refused.Error!.Message);
            Assert.DoesNotContain("hidden-value", refused.Error.Message);
        }
        var window = await rig.Kit.App.Services.GetRequiredService<UpdateDesk>().UpdateStackAsync(UpdateDesk.Window, null, "dr", true, (_, _, _) => { }, ct, [Newer()]);
        Assert.Equal("runs_unlike_stored", window.Code);
        // a tool's edit and a tool's way back are no person's
        var edit = await rig.Desk.SaveAsync(Rig.Person, null, "dr", Full + "# a tool\n", null, "edit", 1, false, "stack.edit", ct);
        Assert.Equal("runs_unlike_stored", edit.Error?.Code);
        NothingTouched(rig);
        Assert.Empty(rig.Engine.Writes());
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
        // what a person writes is rolled out on purpose
        var own = await rig.Desk.SaveAsync(Rig.Person, null, "dr", Full + "# on purpose\n", null, "edit", 1, true, "stack.edit", ct, wait: true);
        Assert.True(own.Error is null, own.Error?.Code);
        Assert.Null(own.Value!.DeployError);
    }

    [Theory]
    [InlineData("runs_unlike_stored")]
    [InlineData("side_file_missing")]
    [InlineData("runs_other")]
    public async Task A_row_that_no_update_is_offered_for_has_no_update_key(string state)
    {
        await using var rig = await StartAsync();
        rig.Registry.Tags["dr/web"] = ["1.0", "1.1", "2.0", "2.1"];
        rig.Engine.AddProject("dr", "web", "running", image: state == "runs_other" ? New : Old);
        if (state == "side_file_missing") { await rig.SeedAsync("dr", compose: Profiled()); await GrantProfileAsync(rig); }
        else
        {
            await rig.SeedAsync("dr", compose: Full);
            rig.Engine.HostOf["dr-web-1"] = new() { ["GroupAdd"] = new[] { "999" } };
        }
        var ct = TestContext.Current.CancellationToken;
        await rig.Kit.App.Services.GetRequiredService<UpdateScanner>().ScanAsync(true, ct);
        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        async Task<string> PageAsync(string path) => await (await rig.Kit.Client.SendAsync(rig.Kit.Get(path, admin.Token), ct)).Content.ReadAsStringAsync(ct);
        var updates = await PageAsync("/updates");
        Assert.Contains("hand", RowWords.Of(updates, "dr"));                 // the row's way on is its settings
        Assert.Contains("/go/{id}/settings", updates);
        Assert.DoesNotContain("start", RowWords.Of(updates, "dr"));
        var stack = await PageAsync("/stacks/dr");
        Assert.DoesNotContain("value=\"update\"", stack);
        Assert.DoesNotContain("/updates/run?t=dr", stack);
    }
}

/// <summary>The list of stacks over the access layer with a one-time start container (decision 247).</summary>
public partial class DriftTests
{
    [Fact]
    public async Task The_list_of_stacks_leaves_a_finished_init_out_of_its_counts()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "init", "exited");
        rig.Engine.AddProject("dr", "web", "running", new() { ["com.docker.compose.depends_on"] = "init:service_completed_successfully:false" });
        var ct = TestContext.Current.CancellationToken;
        await rig.Kit.App.Services.GetRequiredService<DockerApp.MachineSnapshot>().RefreshAsync(ct);
        var listed = await rig.Desk.ListAsync([], ct);
        var stack = listed.Value!.Stacks.Single(s => s.Name == "dr");
        Assert.Equal((1, 1, "running"), (stack.Running, stack.Containers, stack.State));
    }
}
