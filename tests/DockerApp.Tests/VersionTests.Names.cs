using DockerApp.Deploy;
using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>Decision 209 through the deploy desk: what the stand-in machine holds (volume and network labels, what containers mount) reaches the check.</summary>
public partial class VersionTests
{
    private static string Uses(string volume) => "{\"name\":\"x\",\"services\":{\"web\":{\"image\":\"" + Web1 + "\",\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}},\"volumes\":{\"data\":{\"name\":\"" + volume + "\"}}}";

    private static string Joins(string network) => "{\"name\":\"x\",\"services\":{\"web\":{\"image\":\"" + Web1 + "\",\"networks\":{\"n\":null}}},\"networks\":{\"n\":{\"name\":\"" + network + "\"}}}";

    private static async Task<string[]> RefusedAsync(Rig rig, string stack, string config)
    {
        rig.Compose.Config(config);
        var checkedFile = await rig.Service<DeployDesk>().CheckTextAsync(stack, "services: {}\n", "", TestContext.Current.CancellationToken);
        Assert.True(checkedFile.Ok);
        return [.. checkedFile.Value.Check.Refusals.Select(f => f.Code)];
    }

    [Fact]
    public async Task The_volumes_and_networks_the_machine_has_of_another_stack_are_refused_and_the_stacks_own_pass()
    {
        await using var rig = await StartAsync();
        // demo_data carries the label of "demo" and demo-web-1 mounts it
        Assert.Empty(await RefusedAsync(rig, "demo", Uses("demo_data")));
        Assert.Equal(["data:volume_foreign"], await RefusedAsync(rig, "other", Uses("demo_data")));
        Assert.Empty(await RefusedAsync(rig, "other", Uses("orphan")));                  // no label, nobody uses it
        Assert.Empty(await RefusedAsync(rig, "other", Uses("other_data")));              // not there yet
        Assert.Empty(await RefusedAsync(rig, "shop", Joins("shop_default")));
        Assert.Equal(["n:network_foreign"], await RefusedAsync(rig, "other", Joins("shop_default")));

        // a label of an older project name: the containers that mount it make it theirs
        rig.Engine.AddProject("notes", "web", "running");
        rig.Engine.AddVolume("media", "oldname", "media");
        rig.Engine.MountsOf["notes-web-1"] = [("media", "/data", null, false)];
        Assert.Empty(await RefusedAsync(rig, "notes", Uses("media")));
        Assert.Equal(["data:volume_foreign"], await RefusedAsync(rig, "other", Uses("media")));
    }

    [Fact]
    public async Task A_stack_that_is_down_keeps_the_volume_the_version_that_runs_names()
    {
        await using var rig = await StartAsync();
        await rig.SeedAsync("kept");
        rig.Engine.AddVolume("old_data", "older", "data");
        Assert.Empty(await RefusedAsync(rig, "kept", Uses("old_data")));                  // the version that runs renders the same: it has always used it
        Assert.Equal(["data:volume_foreign"], await RefusedAsync(rig, "fresh", Uses("old_data")));
    }

    private static string OnProxy(string service, string? host = null) => "{\"name\":\"x\",\"services\":{\"" + service + "\":{\"image\":\"" + Web1 + "\",\"networks\":{\"proxy\":null}"
        + (host is null ? "" : ",\"hostname\":\"" + host + "\"") + "}},\"networks\":{\"proxy\":{\"name\":\"proxy\",\"external\":true}}}";

    [Fact]
    public async Task On_the_proxy_network_what_runs_stays_and_a_new_name_of_another_stack_is_refused()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddNetwork("proxy");
        foreach (var (project, service) in new[] { ("finance", "app"), ("todo", "app"), ("vaultwarden", "server") })
        {
            var name = rig.Engine.AddProject(project, service, "running");
            rig.Engine.NamesOn[name] = new() { ["proxy"] = [name, service], [project + "_default"] = [name, service, "backend"] };
        }
        var cloud = rig.Engine.AddProject("cloud", "app", "running");
        rig.Engine.NamesOn[cloud] = new() { ["proxy"] = [cloud, "app", "cloud", "files.example.com"] };

        Assert.Empty(await RefusedAsync(rig, "new", OnProxy("app")));                                       // many stacks have a service of this name
        Assert.Empty(await RefusedAsync(rig, "new", OnProxy("web", "cloud2")));                             // free
        Assert.Empty(await RefusedAsync(rig, "new", OnProxy("web", "backend")));                            // a name another has on its own network only
        Assert.Equal(["vaultwarden:service_name_shared"], await RefusedAsync(rig, "new", OnProxy("vaultwarden")));
        Assert.Equal(["web:hostname_shared"], await RefusedAsync(rig, "new", OnProxy("web", "vaultwarden")));
        Assert.Equal(["web:hostname_shared"], await RefusedAsync(rig, "new", OnProxy("web", "files.example.com")));
        // the running containers say what is not new
        Assert.Empty(await RefusedAsync(rig, "cloud", OnProxy("app", "cloud")));
        Assert.Empty(await RefusedAsync(rig, "cloud", OnProxy("app", "files.example.com")));
    }

    [Fact]
    public async Task A_stack_that_is_down_keeps_the_names_the_version_that_runs_declares()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddNetwork("proxy");
        rig.Engine.AddProject("vaultwarden", "server", "running");
        await rig.SeedAsync("kept");
        Assert.Empty(await RefusedAsync(rig, "kept", OnProxy("web", "vaultwarden")));                       // the version that runs renders the same
        Assert.Equal(["web:hostname_shared"], await RefusedAsync(rig, "fresh", OnProxy("web", "vaultwarden")));
    }
}
