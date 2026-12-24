using System.Text.Json;
using Base.Data;
using DockerApp.Adopt;
using DockerApp.Deploy;
using DockerApp.Drift;
using DockerApp.Stacks;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>A take-over of what runs never stores a file that would start something else (decisions 229 to 233): the sources in their order, the comparison in full, the first look that writes nothing, the healing of a rebuilt file, the wall and the skip.</summary>
public partial class DriftTests
{
    /// <summary>One service of a file of a person that says what an added container of the stand-in engine has, with further lines of its own.</summary>
    private static string Part(string name, string image, string extra = "") =>
        "  " + name + ":\n    image: " + image + "\n    restart: unless-stopped\n    environment:\n      TOKEN: " + FakeEngine.Secret + "\n      MODE: prod\n    ports:\n      - 127.0.0.1:8081:80\n    volumes:\n      - data:/data\n" + extra;

    private const string Proxy = "    networks:\n      - default\n      - proxy\n", ProxyOnly = "    networks:\n      - proxy\n";
    private const string Tail = "volumes:\n  data:\n", External = "networks:\n  proxy:\n    external: true\n";

    private static string Two(string header, string webImage, string webExtra) => header + "\nservices:\n" + Part("db", Old) + Part("web", webImage, webExtra) + Tail + (webExtra.Contains("proxy", StringComparison.Ordinal) ? External : "");

    /// <summary>"dr" with a web service on the default and the external network, and a database on the default one.</summary>
    private static void Runs(Rig rig, string webImage = New)
    {
        rig.Engine.AddProject("dr", "db", "running", image: Old);
        rig.Engine.AddProject("dr", "web", "running", image: webImage);
        rig.Engine.NamesOn["dr-web-1"] = new() { ["dr_default"] = ["dr-web-1", "web"], ["proxy"] = ["dr-web-1", "web"] };
    }

    private static async Task SeedVersionsAsync(Rig rig, params string[] composes)
    {
        var store = rig.Kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Db, default);
        var id = await store.CreateAsync(tx, new NewStack("dr", "family"), default);
        foreach (var compose in composes) await store.SetCurrentAsync(tx, id, await store.AddVersionAsync(tx, id, new NewVersion(compose, "", "seed", Rebuild.IsRebuilt(compose) ? "adopt" : "person", "test"), default), default);
        await tx.CommitAsync(default);
    }

    private static void Disk(Rig rig, string compose)
    {
        var folder = Path.Combine(rig.Data, "stacks", "dr");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "compose.yml"), compose);
        File.WriteAllText(Path.Combine(folder, ".env"), "");
    }

    private static Task<string> CurrentAsync(Rig rig) => rig.ScalarAsync("select v.compose from stacks s join stack_versions v on v.stack_id = s.id and v.version = s.current_version where s.name = 'dr'");

    private static Task<DriftResult> CheckAsync(Rig rig, DriftLook look = DriftLook.Act) => rig.Drift.CheckAsync(Rig.Person, "dr", TestContext.Current.CancellationToken, look);

    private static void NothingTouched(Rig rig)
    {
        Assert.DoesNotContain(rig.Compose.ComposeCommands(), c => c is "pull" or "up" or "down");
        Assert.DoesNotContain(rig.Engine.Writes(), w => w.Contains("/containers/", StringComparison.Ordinal));
    }

    // ---- what a rebuilt file writes

    private static RebuildService Service(string name, string[] networks) => new(name, "registry.example.com/dr/" + name + ":1.0", [], [], [], networks, null, null, null, [], null, [], false);

    [Theory]
    [InlineData("demo_default,proxy", "default,proxy")]
    [InlineData("demo_backend,demo_default", "backend,default")]
    [InlineData("demo_default,demo_backend,proxy", "backend,default,proxy")]
    [InlineData("demo_backend", "backend")]                                   // on a second network of its own alone, on purpose: it stays off the default one
    [InlineData("demo_default", null)]                                        // the default one alone needs no word
    public void A_rebuilt_file_writes_default_beside_any_other_network(string on, string? written)
    {
        var made = Rebuild.Build("demo", [Service("web", on.Split(','))]);
        using var doc = JsonDocument.Parse(made.ConfigJson);
        var service = doc.RootElement.GetProperty("services").GetProperty("web");
        Assert.Equal(written, service.TryGetProperty("networks", out var nets) ? string.Join(",", nets.EnumerateObject().Select(n => n.Name).Order(StringComparer.Ordinal)) : null);
        Assert.StartsWith(Rebuild.Header, made.Yaml);
    }

    // ---- what makes a rebuilt file unfaithful

    private static IReadOnlyList<string> Unsaid(string section, string field, string value, string service = "{}")
    {
        using var container = JsonDocument.Parse("{\"Id\":\"" + new string('a', 64) + "\",\"" + section + "\":{\"" + field + "\":" + value + "}}");
        var (items, unknown) = Traits.OfContainer(container.RootElement);
        using var said = JsonDocument.Parse(service);
        return Traits.Unsaid(said.RootElement, Service("web", ["demo_default"]) with { Traits = items, Unknown = unknown }, []);
    }

    [Theory]
    [InlineData("HostConfig", "GroupAdd", "[\"999\"]", "group_add")]
    [InlineData("HostConfig", "ReadonlyRootfs", "true", "read_only")]
    [InlineData("HostConfig", "Tmpfs", "{\"/run\":\"\"}", "tmpfs")]
    [InlineData("HostConfig", "CapDrop", "[\"ALL\"]", "cap_drop")]
    [InlineData("HostConfig", "CapAdd", "[\"NET_ADMIN\"]", "cap_add")]
    [InlineData("HostConfig", "SecurityOpt", "[\"no-new-privileges:true\"]", "security_opt")]
    [InlineData("HostConfig", "Devices", "[{\"PathOnHost\":\"/dev/x\",\"PathInContainer\":\"/dev/x\",\"CgroupPermissions\":\"rwm\"}]", "devices")]
    [InlineData("HostConfig", "DeviceCgroupRules", "[\"c 1:3 r\"]", "device_cgroup_rules")]
    [InlineData("HostConfig", "DeviceRequests", "[{\"Count\":-1}]", "gpus")]
    [InlineData("HostConfig", "Privileged", "true", "privileged")]
    [InlineData("HostConfig", "PidMode", "\"host\"", "pid")]
    [InlineData("HostConfig", "IpcMode", "\"host\"", "ipc")]
    [InlineData("HostConfig", "UTSMode", "\"host\"", "uts")]
    [InlineData("HostConfig", "UsernsMode", "\"host\"", "userns_mode")]
    [InlineData("HostConfig", "Sysctls", "{\"net.core.somaxconn\":\"1024\"}", "sysctls")]
    [InlineData("HostConfig", "Ulimits", "[{\"Name\":\"nofile\",\"Soft\":1024,\"Hard\":2048}]", "ulimits")]
    [InlineData("HostConfig", "Memory", "268435456", "mem_limit")]
    [InlineData("HostConfig", "MemoryReservation", "134217728", "mem_reservation")]
    [InlineData("HostConfig", "MemorySwap", "536870912", "memswap_limit")]
    [InlineData("HostConfig", "NanoCpus", "500000000", "cpus")]
    [InlineData("HostConfig", "CpuShares", "512", "cpu_shares")]
    [InlineData("HostConfig", "CpuQuota", "50000", "cpu_quota")]
    [InlineData("HostConfig", "CpusetCpus", "\"0\"", "cpuset")]
    [InlineData("HostConfig", "PidsLimit", "100", "pids_limit")]
    [InlineData("HostConfig", "ShmSize", "134217728", "shm_size")]
    [InlineData("HostConfig", "OomScoreAdj", "500", "oom_score_adj")]
    [InlineData("HostConfig", "RestartPolicy", "{\"Name\":\"always\"}", "restart")]
    [InlineData("HostConfig", "ExtraHosts", "[\"example.com:192.0.2.1\"]", "extra_hosts")]
    [InlineData("HostConfig", "Dns", "[\"192.0.2.53\"]", "dns")]
    [InlineData("HostConfig", "LogConfig", "{\"Type\":\"syslog\",\"Config\":{}}", "logging")]
    [InlineData("HostConfig", "Init", "true", "init")]
    [InlineData("HostConfig", "Runtime", "\"nvidia\"", "runtime")]
    [InlineData("HostConfig", "CgroupParent", "\"other\"", "cgroup_parent")]
    [InlineData("HostConfig", "Binds", "[\"/srv/x:/x:rshared\"]", "volume_options")]
    [InlineData("HostConfig", "SomethingNew", "\"yes\"", "SomethingNew")]     // a field the app does not know refuses; it never passes
    [InlineData("Config", "User", "\"1000\"", "user")]
    [InlineData("Config", "Cmd", "[\"serve\"]", "command")]
    [InlineData("Config", "Entrypoint", "[\"/start\"]", "entrypoint")]
    [InlineData("Config", "Healthcheck", "{\"Test\":[\"CMD\",\"true\"]}", "healthcheck")]
    [InlineData("Config", "StopSignal", "\"SIGQUIT\"", "stop_signal")]
    [InlineData("Config", "StopTimeout", "60", "stop_grace_period")]
    [InlineData("Config", "WorkingDir", "\"/srv\"", "working_dir")]
    [InlineData("Config", "Hostname", "\"named\"", "hostname")]
    [InlineData("Config", "Tty", "true", "tty")]
    [InlineData("Config", "AnotherNewOne", "{\"a\":1}", "AnotherNewOne")]
    public void Each_thing_a_container_carries_that_the_text_does_not_say_is_named(string section, string field, string value, string word) => Assert.Contains(word, Unsaid(section, field, value));

    [Theory]
    [InlineData("HostConfig", "RestartPolicy", "{\"Name\":\"unless-stopped\"}", "{\"restart\":\"unless-stopped\"}")]
    [InlineData("Config", "User", "\"1000\"", "{\"user\":\"1000\"}")]
    [InlineData("Config", "Healthcheck", "{\"Test\":[\"CMD\",\"true\"],\"Interval\":30000000000}", "{\"healthcheck\":{\"test\":[\"CMD\",\"true\"],\"interval\":\"30s\"}}")]
    [InlineData("HostConfig", "Memory", "268435456", "{\"mem_limit\":\"268435456\"}")]
    [InlineData("HostConfig", "ShmSize", "67108864", "{}")]                   // what the engine gives by itself
    [InlineData("HostConfig", "MaskedPaths", "[\"/proc/kcore\"]", "{}")]
    [InlineData("HostConfig", "IpcMode", "\"private\"", "{}")]
    [InlineData("Config", "AttachStdout", "true", "{}")]
    public void What_the_text_says_or_the_engine_gives_by_itself_is_not_named(string section, string field, string value, string service) => Assert.Empty(Unsaid(section, field, value, service));

    [Fact]
    public async Task A_rebuild_is_refused_over_a_right_the_text_does_not_say_and_nothing_is_stored()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("julos", "julos", "running");
        rig.Engine.HostOf["julos-julos-1"] = new() { ["CapDrop"] = new[] { "ALL" } };
        foreach (var known in new[] { "caddy", "docker-app", "db" }) await rig.SeedAsync(known, "core");
        Assert.Empty(await rig.Drift.AdoptAtStartAsync(default));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from stacks where name = 'julos'"));
    }

    // ---- the order of the sources

    [Fact]
    public async Task The_apps_own_file_on_the_disk_wins_when_it_says_exactly_what_runs()
    {
        await using var rig = await StartAsync();
        Runs(rig);
        await SeedVersionsAsync(rig, Two("# render", Old, Proxy));
        var disk = Two("# render\n# changed by a script", New, Proxy);
        Disk(rig, disk);
        Assert.Equal("adopted", (await CheckAsync(rig)).Code);
        Assert.Equal(disk, await CurrentAsync(rig));
        Assert.Equal("from disk", await rig.ScalarAsync("select target from history where action = 'stack.adopt'"));
        NothingTouched(rig);
    }

    [Fact]
    public async Task The_file_under_an_import_root_is_next()
    {
        var folder = Directory.CreateTempSubdirectory("importroot").FullName;
        await using var rig = await StartAsync(roots: "/srv/stacks=" + folder);
        Runs(rig);
        rig.Engine.LabelAll("dr", "com.docker.compose.project.config_files", "/srv/stacks/dr/compose.yml");
        rig.Engine.LabelAll("dr", "com.docker.compose.project.working_dir", "/srv/stacks/dr");
        Directory.CreateDirectory(Path.Combine(folder, "dr"));
        var imported = Two("# render\n# under the import root", New, Proxy);
        File.WriteAllText(Path.Combine(folder, "dr", "compose.yml"), imported);
        await SeedVersionsAsync(rig, Two("# render", Old, Proxy));
        Assert.Equal("adopted", (await CheckAsync(rig)).Code);
        Assert.Equal(imported, await CurrentAsync(rig));
        Assert.Equal("from the file", await rig.ScalarAsync("select target from history where action = 'stack.adopt'"));
    }

    [Fact]
    public async Task Else_the_stored_text_of_a_person_gets_the_running_images_and_entries_and_keeps_everything_else()
    {
        await using var rig = await StartAsync();
        Runs(rig);
        rig.Engine.EnvOf["dr-web-1"] = ["TOKEN=" + FakeEngine.Secret, "MODE=prod", "PATH=/usr/bin", "EXTRA=hidden-value"];
        var mine = Two("# render\n# my own comment", Old, Proxy);
        await SeedVersionsAsync(rig, mine);
        Assert.Equal("adopted", (await CheckAsync(rig)).Code);
        var now = await CurrentAsync(rig);
        Assert.Contains("# my own comment", now);
        Assert.Contains(New, now);
        Assert.Contains("${EXTRA}", now);
        Assert.DoesNotContain("hidden-value", now);
        Assert.Equal("from version 1", await rig.ScalarAsync("select target from history where action = 'stack.adopt'"));
    }

    [Fact]
    public async Task The_catalogs_recipe_of_the_running_version_is_a_file_too()
    {
        var catalog = "{\"apps\":[{\"id\":\"dr\",\"versions\":[{\"version\":\"2.0.0\",\"fingerprint\":\"" + FakeEngine.Digest(107) + "\"}],\"install\":{\"label\":\"Dr\",\"image\":\"registry.example.com/dr/web\","
            + "\"compose\":\"# render\\nservices:\\n  web:\\n    image: {{image}}\\n    restart: unless-stopped\\n    environment:\\n      TOKEN: " + FakeEngine.Secret + "\\n      MODE: prod\\n    ports:\\n      - 127.0.0.1:8081:80\\n    volumes:\\n      - data:/data\\nvolumes:\\n  data:\\n\",\"service\":\"web\",\"port\":80,\"database\":false,\"reach\":\"home\"}}]}";
        await using var rig = await StartAsync(catalog);
        rig.Engine.AddProject("dr", "web", "running", image: New);                // the first added container is number 107 of the engine's: its fingerprint is that one
        await SeedVersionsAsync(rig, Rebuild.Header + "\nservices:\n  web:\n    image: " + Old + "\n");
        Assert.Equal("adopted", (await CheckAsync(rig)).Code);
        Assert.Equal("from the recipe of 2.0.0", await rig.ScalarAsync("select target from history where action = 'stack.adopt'"));
    }

    [Fact]
    public async Task With_no_file_at_all_the_text_is_rebuilt_and_has_both_networks()
    {
        await using var rig = await StartAsync();
        Runs(rig);
        await SeedVersionsAsync(rig, Rebuild.Header + "\nservices:\n  db:\n    image: " + Old + "\n  web:\n    image: " + Old + "\n");
        Assert.Equal("adopted", (await CheckAsync(rig)).Code);
        Assert.Equal("rebuilt", await rig.ScalarAsync("select target from history where action = 'stack.adopt'"));
        var web = (await CurrentAsync(rig)).Split("  web:")[1];
        Assert.Contains("default: {}", web);
        Assert.Contains("proxy: {}", web);
    }

    [Fact]
    public async Task Three_networks_and_a_service_off_the_default_one_on_purpose_stay_as_they_are()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: New);
        rig.Engine.AddProject("dr", "side", "running", image: Old);
        rig.Engine.NamesOn["dr-web-1"] = new() { ["dr_default"] = ["dr-web-1", "web"], ["dr_backend"] = ["dr-web-1", "web"], ["proxy"] = ["dr-web-1", "web"] };
        rig.Engine.NamesOn["dr-side-1"] = new() { ["dr_backend"] = ["dr-side-1", "side"] };
        var text = "# render\nservices:\n" + Part("side", Old, "      - sock:/sock\n    networks:\n      - backend\n") + Part("web", Old, "      - sock:/sock\n    networks:\n      - default\n      - backend\n      - proxy\n")
            + "volumes:\n  data:\n  sock:\nnetworks:\n  backend:\n  proxy:\n    external: true\n";
        rig.Engine.MountsOf["dr-web-1"] = [("dr_data", "/data", null, false), ("dr_sock", "/sock", null, false)];
        rig.Engine.MountsOf["dr-side-1"] = [("dr_data", "/data", null, false), ("dr_sock", "/sock", null, false)];
        await SeedVersionsAsync(rig, text);
        var found = await CheckAsync(rig);
        Assert.True(found.Code == "adopted", found.Code + " " + string.Join(",", found.Missing));
        var now = await CurrentAsync(rig);
        Assert.Contains(New, now);
        Assert.DoesNotContain("default", now.Split("  web:")[0]);                  // the side service is still not on the default network
    }

    [Theory]
    [InlineData("aliases")]
    [InlineData("subpath")]
    public async Task An_alias_or_a_folder_of_a_volume_the_file_does_not_say_is_not_faithful(string word)
    {
        await using var rig = await StartAsync();
        rig.Engine.AddProject("dr", "web", "running", image: New);
        if (word == "aliases") rig.Engine.NamesOn["dr-web-1"] = new() { ["dr_default"] = ["dr-web-1", "web", "other-name"] };
        else rig.Engine.MountsOf["dr-web-1"] = [("dr_data", "/data", "sub", false)];
        await SeedAsync(rig);
        var found = await CheckAsync(rig);
        Assert.Equal("unreadable", found.Code);
        Assert.Contains(found.Missing, m => m == "web " + (word == "aliases" ? "aliases" : "volumes"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
        static Task SeedAsync(Rig rig) => rig.SeedAsync("dr", compose: Full);
    }

    // ---- a container that has more, and one that has less

    [Fact]
    public async Task A_container_with_more_than_the_file_of_a_person_is_taken_over_from_no_file_and_the_job_says_which_word()
    {
        await using var rig = await StartAsync();
        Runs(rig);
        rig.Engine.HostOf["dr-web-1"] = new() { ["CapAdd"] = new[] { "NET_ADMIN" } };
        await SeedVersionsAsync(rig, Two("# render", Old, Proxy));
        var found = await CheckAsync(rig);
        Assert.Equal("unreadable", found.Code);
        Assert.Equal(["web cap_add"], found.Missing);
        Assert.Contains("web cap_add", found.JobLine);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
    }

    private const string Hardened = Proxy + "    cap_drop:\n      - ALL\n    read_only: true\n    mem_limit: 268435456\n    pids_limit: 100\n";

    /// <summary>The live case: a rebuilt file lost the second network and the hardening, the file of a person stands before it, and the containers (made from the rebuilt one) lack the hardening too.</summary>
    [Fact]
    public async Task A_rebuilt_file_is_healed_from_the_file_of_a_person_which_is_shown_until_it_is_rolled_out()
    {
        await using var rig = await StartAsync();
        Runs(rig);
        var rebuilt = Two(Rebuild.Header, New, ProxyOnly);
        await SeedVersionsAsync(rig, Two("# render\n# hardened by hand", Old, Hardened), rebuilt);
        Disk(rig, rebuilt);
        var mine = Two("# render\n# hardened by hand", Old, Hardened);
        var edit = ComposeModel.Parse(mine).Model!.Apply([new ServiceEdit("web", Image: New)]);
        var seen = await rig.Desk.PreviewAsync("dr", edit.Text ?? mine, null, true, TestContext.Current.CancellationToken);
        var found = await CheckAsync(rig);
        Assert.True(found.Code == "adopted", found.Code + " missing=" + string.Join(", ", found.Missing) + " edit=" + edit.Code + " refused=" + (seen.Error?.Code ?? string.Join(", ", seen.Value!.Refusals.Select(f => f.Code))));
        var now = await CurrentAsync(rig);
        Assert.Contains("# hardened by hand", now);
        Assert.Contains("cap_drop:", now);
        Assert.Contains("- default", now);
        Assert.Contains(New, now);
        var row = Assert.Single(found.Rows);
        Assert.Equal("web", row.Service);
        foreach (var word in new[] { "cap_drop", "read_only", "mem_limit", "pids_limit" }) Assert.Contains(word, row.Runs);
        NothingTouched(rig);
        // until a person rolls it out it says so, and writes nothing more
        var again = await CheckAsync(rig);
        Assert.Equal("behind", again.Code);
        Assert.Contains("web cap_drop", again.Text);
        Assert.Equal("3", await rig.ScalarAsync("select count(*) from stack_versions"));
        rig.Engine.HostOf["dr-web-1"] = new() { ["CapDrop"] = new[] { "ALL" }, ["ReadonlyRootfs"] = true, ["Memory"] = 268435456L, ["PidsLimit"] = 100 };
        Assert.Equal("none", (await CheckAsync(rig)).Code);
    }

    // ---- the first look writes nothing

    [Fact]
    public async Task The_first_check_nobody_started_only_plans_and_a_persons_takes_over_and_later_ones_take_over_at_once()
    {
        await using var rig = await StartAsync();
        Runs(rig);
        await SeedVersionsAsync(rig, Two("# render", Old, Proxy));
        var planned = await CheckAsync(rig, DriftLook.Check);
        Assert.Equal("planned", planned.Code);
        Assert.Equal("web", Assert.Single(planned.Rows).Service);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal("from version 1: web image", await rig.ScalarAsync("select target from history where action = 'stack.adopt_planned'"));
        // the updates page shows the present row, and the next check nobody started adds no second line
        var scan = (await rig.Kit.App.Services.GetRequiredService<UpdateScanner>().ScanAsync(true, default))!;
        Assert.Contains(scan.Others, r => r.State == "runs_other" && r.Candidate.Stack == "dr");
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from history where action = 'stack.adopt_planned'"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from stack_versions"));
        Assert.Equal("adopted", (await CheckAsync(rig, DriftLook.PersonCheck)).Code);
        rig.Engine.SetImage("dr-web-1", "registry.example.com/dr/web:3.0");
        Assert.Equal("adopted", (await CheckAsync(rig, DriftLook.Check)).Code);
        NothingTouched(rig);
    }

    [Fact]
    public async Task A_stack_with_the_same_version_and_containers_as_at_the_last_check_is_not_rendered_again()
    {
        await using var rig = await StartAsync();
        Runs(rig, Old);
        await SeedVersionsAsync(rig, Two("# render", Old, Proxy));
        int Renders() => rig.Compose.ComposeCommands().Count(c => c == "config");
        Assert.Equal("none", (await CheckAsync(rig, DriftLook.Check)).Code);
        var first = Renders();
        Assert.Equal(1, first);
        Assert.Equal("none", (await CheckAsync(rig, DriftLook.Check)).Code);
        Assert.Equal("none", (await CheckAsync(rig, DriftLook.PersonCheck)).Code);
        Assert.Equal(first, Renders());
        Assert.Equal("none", (await CheckAsync(rig)).Code);                        // before a roll-out, an edit, a restore or a backup it looks for real
        Assert.Equal(first + 1, Renders());
        rig.Engine.SetImage("dr-web-1", New);                                      // another image in the container: looked at again
        Assert.Equal("planned", (await CheckAsync(rig, DriftLook.Check)).Code);
    }

    // ---- the wall and the preview

    [Fact]
    public async Task A_rebuilt_file_that_would_take_a_service_off_a_network_it_shares_is_not_rolled_out()
    {
        await using var rig = await StartAsync();
        Runs(rig);
        rig.Engine.HostOf["dr-web-1"] = new() { ["CapAdd"] = new[] { "NET_ADMIN" } };       // nothing says it faithfully, so the drift check heals nothing
        await SeedVersionsAsync(rig, Two(Rebuild.Header, New, ProxyOnly));
        var refused = await rig.Desk.UpdateAsync(Rig.Person, null, "dr", null, true, default);
        Assert.Equal("network_lost", refused.Error?.Code);
        NothingTouched(rig);
    }

    [Fact]
    public async Task The_preview_names_what_a_roll_out_would_take_from_the_running_containers()
    {
        await using var rig = await StartAsync();
        Runs(rig, Old);
        rig.Engine.HostOf["dr-web-1"] = new() { ["CapDrop"] = new[] { "ALL" } };
        await SeedVersionsAsync(rig, Two("# render", Old, Proxy + "    cap_drop:\n      - ALL\n"));
        var preview = await rig.Desk.PreviewAsync("dr", Two("# render", Old, ""), null, true, TestContext.Current.CancellationToken);
        Assert.True(preview.Error is null, preview.Error?.Code);
        var takes = preview.Value!.Warnings.Where(w => w.Rule == "takes_away").Select(w => w.Where).ToList();
        Assert.Contains("web cap_drop", takes);
        Assert.Contains("web networks", takes);
    }
}
