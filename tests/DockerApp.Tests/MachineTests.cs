using System.Text;
using System.Text.Json;
using DockerApp.Docker;
using DockerApp.Machine;
using Microsoft.Extensions.Configuration;

namespace DockerApp.Tests;

/// <summary>The pure logic of step D1: how Docker's answers become records and the page, and how the catalog file is read. No Docker, no database.</summary>
public class MachineTests
{
    private static readonly string Fp1 = "sha256:" + new string('1', 64), Fp2 = "sha256:" + new string('2', 64), Fp3 = "sha256:" + new string('3', 64);
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static ContainerFacts Facts(string name, string? stack = null, string? service = null, string? app = null, string state = "running", string health = "none", int exit = 0) =>
        new(name.PadRight(64, '0'), name, stack, service, null, app, "x", null, state, state == "running", health, exit, false, 0, null, [], null);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string CatalogJson(string versions) => "{\"apps\":[{\"id\":\"todo\",\"versions\":[" + versions + "]}]}";

    private static string V(string version, string fp, string extra = "") => "{\"version\":\"" + version + "\",\"fingerprint\":\"" + fp + "\"" + extra + "}";

    [Fact]
    public void Containers_are_grouped_by_stack_and_the_family_goes_last()
    {
        var list = new[] { Facts("web-1", "demo", "web", health: "healthy"), Facts("app-todo-g1", app: "todo", state: "exited", exit: 3), Facts("db-1", "demo", "db", health: "unhealthy"), Facts("other-1", "abc") };
        var view = MachineBuild.Build(list, null, CatalogData.Missing, Now);
        Assert.Equal(["abc", "demo", "apps"], view.Stacks.Select(s => s.Name));
        Assert.Equal(["db-1", "web-1"], view.Stacks[1].Containers.Select(c => c.Name));
        Assert.Equal((4, 2, 2), (view.Count, view.Healthy, view.NeedLook));          // an unhealthy one and a stopped one need a look
    }

    [Theory]
    [InlineData("running", 0, "healthy", false, true)]
    [InlineData("running", 0, "none", false, true)]
    [InlineData("running", 0, "starting", false, true)]
    [InlineData("running", 0, "unhealthy", false, false)]
    [InlineData("exited", 0, "none", false, true)]              // stopped on purpose
    [InlineData("exited", 137, "none", false, false)]           // killed
    [InlineData("exited", 0, "none", true, false)]              // out of memory
    [InlineData("restarting", 1, "none", false, false)]
    [InlineData("paused", 0, "none", false, false)]
    [InlineData("unknown", 0, "none", false, false)]
    public void Only_what_is_in_order_is_counted_as_in_order(string state, int exit, string health, bool oom, bool fine) =>
        Assert.Equal(fine, new ContainerRow("a", "x", null, null, null, null, state, state == "running", health, exit, oom, 0, null, [], null, CatalogHint.None).Fine);

    [Fact]
    public void A_wrong_kind_of_field_counts_as_missing_and_never_becomes_text()
    {
        var id = new string('a', 64);
        var row = EngineParse.Container(Json("{\"Id\":\"" + id + "\",\"Name\":\"/x\",\"State\":{\"Status\":5,\"Running\":\"yes\",\"Health\":{\"Status\":{\"a\":1}},\"ExitCode\":\"3\"},\"Config\":{\"Image\":\"bad image\",\"Labels\":{\"com.docker.compose.project\":\"has space\",\"com.docker.compose.service\":7}}}"))!;
        Assert.Equal(("unknown", false, "none", 0), (row.State, row.Running, row.Health, row.ExitCode));
        Assert.Equal((null, null, null), (row.Image, row.Stack, row.Service));
        Assert.Null(EngineParse.Container(Json("{\"Id\":3,\"Name\":\"/y\"}")));                                        // no full id
        Assert.Null(EngineParse.Container(Json("{\"Id\":\"" + id + "\",\"Name\":\"/bad name;x\"}")));                  // no plain name
        Assert.Null(EngineParse.Container(Json("\"junk\"")));
        var list = EngineParse.Summaries(Json("[{\"Id\":\"" + id + "\",\"Names\":[\"/a\"],\"State\":\"running\",\"Labels\":{\"io.julos.kind\":\"app\",\"secret.label\":\"x\",\"com.docker.compose.project\":3}},{\"Id\":\"short\",\"Names\":[\"/b\"]},\"junk\",{\"Id\":\"" + id + "\",\"Names\":[]}]"));
        var one = Assert.Single(list);
        Assert.Equal(["io.julos.kind"], one.Labels.Keys);                                                                    // a label the app does not read is dropped, a label of the wrong kind too
        Assert.Empty(EngineParse.Summaries(Json("{\"containers\":\"no\"}")));
        Assert.Equal(["sha256:" + new string('1', 64)], EngineParse.Digests(Json("{\"RepoDigests\":[\"x@sha256:" + new string('1', 64) + "\",3,\"y@sha256:abc\",\"x@sha256:" + new string('1', 64) + "\"]}")));
    }

    [Fact]
    public void Only_the_shown_kind_of_container_has_a_label_that_makes_it_visible()
    {
        Assert.True(Protection.IsVisible(new Dictionary<string, string> { ["io.julos.kind"] = "app" }));
        Assert.True(Protection.IsVisible(new Dictionary<string, string> { ["com.docker.compose.project"] = "demo" }));
        Assert.False(Protection.IsVisible(new Dictionary<string, string> { ["com.docker.compose.service"] = "web" }));
        Assert.False(Protection.IsVisible(new Dictionary<string, string>()));
    }

    [Fact]
    public void The_catalog_says_newest_newer_or_unknown_by_fingerprint()
    {
        var catalog = CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(
            V("1.4.2", Fp1) + "," + V("1.5.0", Fp2, ",\"may_run_from\":\"2026-12-05T00:00:00Z\"") + "," + V("1.6.0", Fp3, ",\"vetoed\":true"))));
        Assert.Equal(CatalogState.Ok, catalog.State);
        var newer = MachineBuild.Hint(catalog, [Fp1], Now);
        Assert.Equal((CatalogKind.Newer, "1.4.2", "1.5.0", false), (newer.Kind, newer.Current, newer.Latest, newer.AllowedNow));   // 1.6.0 is vetoed: never offered
        Assert.True(MachineBuild.Hint(catalog, [Fp1], Now.AddDays(4)).AllowedNow);                                                // after its own wait it may run
        Assert.Equal(CatalogKind.Current, MachineBuild.Hint(catalog, [Fp2], Now).Kind);
        Assert.Equal(CatalogKind.Unknown, MachineBuild.Hint(catalog, ["sha256:" + new string('9', 64)], Now).Kind);
        Assert.Equal(CatalogKind.Unknown, MachineBuild.Hint(catalog, [], Now).Kind);
        Assert.Equal(CatalogKind.None, MachineBuild.Hint(CatalogData.Missing, [Fp1], Now).Kind);
    }

    [Fact]
    public void Versions_are_compared_as_numbers()
    {
        Assert.True(CatalogFile.Order("1.10.0") > CatalogFile.Order("1.9.9"));
        Assert.True(CatalogFile.Order("2.0.0") > CatalogFile.Order("1.99999.99999"));
    }

    [Fact]
    public void The_catalog_builders_output_is_accepted_by_the_real_parser()
    {
        // scripts/catalog-build with a fake registry (no network): dev and release versions, the install block of each app
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "scripts", "catalog-build"))) root = Path.GetDirectoryName(root);
        if (root is null || !File.Exists("/usr/bin/python3")) return;                                       // no python3 here: the builder's own check cannot run
        var outFile = Path.Combine(Path.GetTempPath(), "catalog-build-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("/usr/bin/python3") { RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-I", Path.Combine(root, "scripts", "catalog-build"), "--selftest", outFile }) start.ArgumentList.Add(a);
            using var run = System.Diagnostics.Process.Start(start)!;
            var err = run.StandardError.ReadToEnd();
            run.WaitForExit();
            Assert.True(run.ExitCode == 0, err);
            var data = CatalogFile.Parse(File.ReadAllBytes(outFile));
            Assert.Equal(CatalogState.Ok, data.State);
            Assert.Equal(["0.1.0-dev.2", "0.1.0", "0.2.0-dev.1"], data.Versions.Select(v => v.Version));
            Assert.Equal(["todo", "school-notes"], data.InstallList!.Select(i => i.AppId));
            Assert.Equal("ghcr.io/juloc/todo", data.InstallList![0].Image);
        }
        finally { File.Delete(outFile); }
    }

    [Fact]
    public void A_dev_version_is_read_ordered_before_its_release_and_marked_as_a_pre_release()
    {
        Assert.True(CatalogFile.Order("0.5.0-dev.2") > CatalogFile.Order("0.5.0-dev.1"));
        Assert.True(CatalogFile.Order("0.5.0-dev.10") > CatalogFile.Order("0.5.0-dev.9"));
        Assert.True(CatalogFile.Order("0.5.0-dev.99999") < CatalogFile.Order("0.5.0"));
        Assert.True(CatalogFile.Order("0.5.0-dev.1") > CatalogFile.Order("0.4.9"));
        Assert.True(CatalogFile.Order("0.6.0-dev.1") > CatalogFile.Order("0.5.0"));
        Assert.True(CatalogFile.IsPreRelease("0.5.0-dev.1"));
        Assert.False(CatalogFile.IsPreRelease("0.5.0"));
        var catalog = CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(V("0.5.0-dev.1", Fp1) + "," + V("0.5.0", Fp2) + "," + V("0.6.0-dev.1", "sha256:" + new string('c', 64)))));
        Assert.Equal(CatalogState.Ok, catalog.State);
        Assert.Equal("0.6.0-dev.1", catalog.InstallVersion("todo", Now)!.Version);                 // the newest, a dev version too (decision 220)
        Assert.Equal("0.6.0-dev.1", catalog.Offered("todo", "0.5.0", Now)!.Version);
        Assert.Null(catalog.Offered("todo", "0.6.0-dev.1", Now));
        // a release stands above its own dev version; a vetoed newest is never taken; one that still waits is offered with its day only when nothing newer may run
        var released = CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(V("0.5.0-dev.9", Fp1) + "," + V("0.5.0", Fp2) + "," + V("0.6.0-dev.1", "sha256:" + new string('c', 64), ",\"vetoed\":true"))));
        Assert.Equal("0.5.0", released.InstallVersion("todo", Now)!.Version);
        Assert.Null(released.Offered("todo", "0.5.0", Now));
        var later = CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(V("0.5.0", Fp1) + "," + V("0.6.0", Fp2, ",\"may_run_from\":\"2099-01-01T00:00:00Z\""))));
        Assert.Equal("0.5.0", later.InstallVersion("todo", Now)!.Version);
        Assert.Equal("0.6.0", later.Offered("todo", "0.5.0", Now)!.Version);
        Assert.Equal("0.5.0", later.Offered("todo", "0.4.0", Now)!.Version);
        var only = CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(V("0.5.0-dev.1", Fp1) + "," + V("0.5.0-dev.2", Fp2))));
        Assert.Equal("0.5.0-dev.2", only.InstallVersion("todo", Now)!.Version);
        foreach (var bad in new[] { "0.5.0-dev", "0.5.0-dev.", "0.5.0-rc.1", "0.5.0-dev.1.2", "0.5.0-dev.123456", "0.5.0-" })
            Assert.Equal(CatalogState.Refused, CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(V(bad, Fp1)))).State);
    }

    [Theory]
    [InlineData("""{"apps":[{"id":"todo","versions":[{"version":"1.0.0","fingerprint":"sha256:abc"}]}]}""")]                                  // a fingerprint that is none
    [InlineData("""{"apps":[{"id":"Todo","versions":[]}]}""")]                                                                              // an id that is none
    [InlineData("""{"apps":[{"id":"todo","versions":[{"version":"1.0","fingerprint":"sha256:1111111111111111111111111111111111111111111111111111111111111111"}]}]}""")]
    [InlineData("""{"apps":[{"id":"todo","id":"x","versions":[]}]}""")]                                                                     // a key twice
    [InlineData("""{"apps":[{"id":"todo","versions":[{"version":"1.0.0","fingerprint":"sha256:1111111111111111111111111111111111111111111111111111111111111111","may_run_from":"never"}]}]}""")]
    [InlineData("""{"apps":{}}""")]
    [InlineData("""[]""")]
    [InlineData("""{"apps":[],}""")]                                                                                                       // a trailing comma
    [InlineData("not json")]
    public void A_catalog_that_breaks_one_rule_is_refused_as_a_whole(string json) =>
        Assert.Equal(CatalogState.Refused, CatalogFile.Parse(Encoding.UTF8.GetBytes(json)).State);

    [Fact]
    public void A_catalog_that_names_a_version_or_a_fingerprint_twice_is_refused()
    {
        Assert.Equal(CatalogState.Refused, CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(V("1.0.0", Fp1) + "," + V("1.0.0", Fp2)))).State);
        Assert.Equal(CatalogState.Refused, CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogJson(V("1.0.0", Fp1) + "," + V("1.0.1", Fp1)))).State);
        Assert.Equal(CatalogState.Refused, CatalogFile.Parse([0x7B, 0xFF, 0x7D]).State);                                                       // not UTF-8
    }

    [Fact]
    public void A_missing_or_too_large_catalog_file_is_told_apart()
    {
        var dir = Directory.CreateTempSubdirectory("catalog");
        try
        {
            string Read(string path) => new CatalogFile(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_CATALOG"] = path }).Build()).Read().State.ToString();
            Assert.Equal("Missing", Read(Path.Combine(dir.FullName, "none.json")));
            var big = Path.Combine(dir.FullName, "big.json");
            File.WriteAllText(big, new string(' ', 256 * 1024 + 1));
            Assert.Equal("Refused", Read(big));
            var ok = Path.Combine(dir.FullName, "ok.json");
            File.WriteAllText(ok, CatalogJson(V("1.0.0", Fp1)));
            Assert.Equal("Ok", Read(ok));
        }
        finally { dir.Delete(true); }
    }
}
