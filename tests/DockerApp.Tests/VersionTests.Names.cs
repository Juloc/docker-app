using Base.Data;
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

    private static string Marked(string mark) => "# config: " + mark + "\nservices:\n  web:\n    image: " + Web1 + "\n";

    /// <summary>Version 1 ran with a volume under an older project name, version 2 runs without it, version 3 names another stack's volume and was only saved.</summary>
    private static async Task SeedHistoryAsync(Rig rig)
    {
        rig.Engine.AddVolume("old_data", "older", "data");
        rig.Engine.AddVolume("school_data", "school", "data");
        rig.Compose.ConfigMarked("first", Uses("old_data"));
        rig.Compose.ConfigMarked("second", "{\"name\":\"x\",\"services\":{\"web\":{\"image\":\"" + Web1 + "\"}}}");
        rig.Compose.ConfigMarked("saved", Uses("school_data"));
        await using var tx = await SqlTx.BeginAsync(rig.Db, TestContext.Current.CancellationToken);
        var id = await rig.Store.CreateAsync(tx, new NewStack("demo", "family"), default);
        foreach (var mark in new[] { "first", "second", "saved" }) await rig.Store.AddVersionAsync(tx, id, new NewVersion(Marked(mark), "", mark, "person", "Test Owner"), default);
        await rig.Store.SetCurrentAsync(tx, id, 1, default);
        await rig.Store.SetCurrentAsync(tx, id, 2, default);
        await tx.CommitAsync(default);
    }

    [Fact]
    public async Task What_any_version_that_ran_declared_is_not_new_and_what_was_only_saved_is()
    {
        await using var rig = await StartAsync();
        await SeedHistoryAsync(rig);
        Assert.Empty(await RefusedAsync(rig, "demo", Uses("old_data")));                                    // version 1 ran with it
        Assert.Equal(["data:volume_foreign"], await RefusedAsync(rig, "demo", Uses("school_data")));          // only a version that never ran names it
    }

    [Fact]
    public async Task The_way_back_to_an_older_version_is_open_and_the_automatic_one_is_not_refused_by_the_new_rules()
    {
        await using var rig = await StartAsync();
        await SeedHistoryAsync(rig);
        var ct = TestContext.Current.CancellationToken;
        var desk = rig.Service<DeployDesk>();
        var person = new Actor("person", "Test Owner", null);
        var refused = await desk.RestoreAsync(person, null, "demo", 3, true, ct);
        Assert.Equal("unsafe_compose", refused.Error!.Code);
        var back = await desk.RestoreAsync(person, null, "demo", 1, true, ct, wait: true);
        Assert.True(back.Ok, back.Error?.Code);
        Assert.Null(back.Value!.DeployError);
        await rig.SettleAsync();
        // the automatic way back after a bad update: not even a version that never ran is refused for what decision 209 added
        var automatic = await desk.RestoreAsync(person, null, "demo", 3, true, ct, wait: true, wayBack: true);
        Assert.True(automatic.Ok, automatic.Error?.Code);
        Assert.Null(automatic.Value!.DeployError);
    }
}
