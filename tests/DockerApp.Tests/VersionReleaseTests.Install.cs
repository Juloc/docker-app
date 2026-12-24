using DockerApp.Install;

namespace DockerApp.Tests;

public partial class InstallTests
{
    /// <summary>(decision 253) An app whose only version is held is installed by nobody, and the store's list offers none.</summary>
    [Fact]
    public async Task A_held_version_is_not_installed_and_the_list_offers_none()
    {
        await using var rig = await StartAsync(Catalog());
        var held = await rig.CallAsync<HoldAppVersion, VersionMarkInput, VersionMarkDone>(new(App, ["1.0.0"], "it loses the settings"));
        Assert.True(held.Ok, held.Error?.Code);
        rig.Engine.Clear();
        var (id, error) = await rig.Desk.StartAsync(rig.Person, null, new InstallRequest(App, null, null, null, false), true, default);
        Assert.Null(id);
        Assert.Equal("not_released", error?.Code);
        Assert.Null(rig.Desk.List(new HashSet<string>(), false).Apps.Single(a => a.Id == App).Version);
        Assert.Empty(rig.Engine.Writes());
    }
}
