using Base.Core;
using DockerApp.Deploy;
using DockerApp.Versions;

namespace DockerApp.Tests;

/// <summary>A service behind a profile is checked like any other, also in a stored version that a way back would roll out. Real <c>docker compose config</c>, which leaves such a service out unless asked.</summary>
public partial class VersionTests
{
    private const string HiddenRight = "services:\n  web:\n    image: " + Web1 + "\n  hid:\n    image: registry.example.com/demo/tool:1.0\n    privileged: true\n    profiles: [x]\n";

    [Fact]
    public async Task A_right_behind_a_profile_is_refused_in_a_new_text_and_on_the_way_back_to_a_stored_one_with_real_compose()
    {
        Assert.SkipUnless(RealCompose(), "docker compose is not here");
        await using var rig = await StartAsync(health: "{\"demo\":{\"host\":\"app.example.com\",\"path\":\"/health\"}}", cli: "docker");
        var plain = "services:\n  web:\n    image: " + Web1 + "\n";
        await SeedSettingsAsync(rig, "", HiddenRight, plain);
        var look = await rig.RunAsync(rig.Service<PreviewStackText>(), new StackTextInput("demo", HiddenRight));
        Assert.True(look.Error is null, look.Error?.Code);
        Assert.Contains(look.Value!.Refusals, f => f.Where == "hid" && f.Rule == "privileged");
        Assert.Equal("unsafe_compose", (await rig.RunAsync(rig.Service<SaveStackVersion>(), new StackSaveInput("demo", HiddenRight.Replace("tool:1.0", "tool:2.0"), null, 2))).Error!.Code);
        var back = await rig.RunAsync(rig.Service<RollbackStack>(), new StackInput("demo"));
        Assert.Equal("unsafe_compose", back.Error!.Code);
        Assert.Contains("hid:privileged", back.Error.Message);
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
    }
}
