using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DockerApp.Machine;
using Microsoft.Extensions.Configuration;

namespace DockerApp.Tests;

/// <summary>The pure logic of step D1: how the filter's answers become the page, how the catalog file is read, and that the client speaks only its four fixed lines. No Docker, no database.</summary>
public class MachineTests
{
    private static readonly string Fp1 = "sha256:" + new string('1', 64), Fp2 = "sha256:" + new string('2', 64), Fp3 = "sha256:" + new string('3', 64);
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static FilterAnswer Answer(string json) => new(true, "ok", JsonDocument.Parse(json).RootElement.Clone());

    private static string CatalogJson(string versions) => "{\"apps\":[{\"id\":\"todo\",\"versions\":[" + versions + "]}]}";

    private static string V(string version, string fp, string extra = "") => "{\"version\":\"" + version + "\",\"fingerprint\":\"" + fp + "\"" + extra + "}";

    [Fact]
    public void Containers_are_grouped_by_stack_and_the_family_goes_last()
    {
        var list = Answer("""
            {"containers":[
              {"id":"a","name":"web-1","stack":"demo","service":"web","state":"running","running":true,"health":"healthy","exit_code":0,"oom_killed":false,"restarts":0,"fingerprints":[],"image":"x"},
              {"id":"b","name":"app-todo-g1","app":"todo","state":"exited","running":false,"health":"none","exit_code":3,"fingerprints":[]},
              {"id":"c","name":"db-1","stack":"demo","service":"db","state":"running","running":true,"health":"unhealthy","fingerprints":[]},
              {"id":"d","name":"other-1","stack":"abc","state":"running","running":true,"health":"none","fingerprints":[]}]}
            """);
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
        var list = Answer("""{"containers":[{"id":"a","name":"x","state":5,"running":"yes","health":{"a":1},"exit_code":"3","fingerprints":[1,null,"sha256:ok"]},{"id":3,"name":"y"},"junk"]}""");
        var view = MachineBuild.Build(list, null, CatalogData.Missing, Now);
        var row = Assert.Single(view.Stacks.Single().Containers);
        Assert.Equal(("unknown", false, "none", 0), (row.State, row.Running, row.Health, row.ExitCode));
        Assert.Equal(["sha256:ok"], row.Fingerprints);
        Assert.Empty(MachineBuild.Build(Answer("""{"containers":"no"}"""), null, CatalogData.Missing, Now).Stacks);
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

    [Fact]
    public async Task The_client_speaks_only_its_four_fixed_lines_and_never_throws()
    {
        var dir = Directory.CreateTempSubdirectory("filter");
        var path = Path.Combine(dir.FullName, "f.sock");
        try
        {
            var client = new FilterClient(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_FILTER_SOCKET"] = path }).Build());
            Assert.Equal("unreachable", (await client.AskAsync(FilterCommand.List, default)).Code);                  // no socket at all

            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(4);
            var seen = new List<string>();
            var reply = "{\"ok\":true,\"code\":\"ok\",\"data\":{\"containers\":[]}}\n";
            var server = Task.Run(async () =>
            {
                for (var i = 0; i < 6; i++)
                {
                    using var peer = await listener.AcceptAsync();
                    var buffer = new byte[256];
                    var n = await peer.ReceiveAsync(buffer);
                    seen.Add(Encoding.ASCII.GetString(buffer, 0, n));
                    await peer.SendAsync(Encoding.ASCII.GetBytes(i == 4 ? "this is not json\n" : i == 5 ? "{\"ok\":false,\"code\":\"denied\"}\n" : reply));
                }
            });
            foreach (var c in new[] { FilterCommand.Ping, FilterCommand.Versions, FilterCommand.List, FilterCommand.Images })
                Assert.True((await client.AskAsync(c, default)).Ok);
            Assert.Equal("bad_answer", (await client.AskAsync(FilterCommand.List, default)).Code);
            Assert.Equal("denied", (await client.AskAsync(FilterCommand.List, default)).Code);
            await server;
            Assert.Equal(["{\"cmd\":\"ping\"}\n", "{\"cmd\":\"versions\"}\n", "{\"cmd\":\"list\"}\n", "{\"cmd\":\"images\"}\n", "{\"cmd\":\"list\"}\n", "{\"cmd\":\"list\"}\n"], seen);
        }
        finally { dir.Delete(true); }
    }
}
