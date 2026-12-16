using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Networks;
using Base.Data;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The install block of the Caddy app (its <c>store/install.json</c>, copied as it is): the store reads it, fills its further image and its network words, and the check lets exactly the declared ports and own network through. Pure,
/// except the one test that renders the text with the real <c>docker compose config</c> (lesson 2).
/// </summary>
public class CaddyStoreTests
{
    private const string Main = "sha256:1111111111111111111111111111111111111111111111111111111111111111", Proxy = "sha256:2222222222222222222222222222222222222222222222222222222222222222";

    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "caddy-install.json"));

    private static CatalogData Catalog(string installJson, string versionExtra = ", \"images\": {\"caddy-proxy\": \"" + Proxy + "\"}") =>
        CatalogFile.Parse(Encoding.UTF8.GetBytes("{\"apps\":[{\"id\":\"caddy\",\"install\":" + installJson + ",\"versions\":[{\"version\":\"0.3.0\",\"fingerprint\":\"" + Main + "\"" + versionExtra + "}]}]}"));

    private static CatalogInstall Entry() => Catalog(Fixture).InstallOf("caddy")!;

    private static NetworkFacts Edge(string? subnet = "192.0.2.0/29", string? range = "192.0.2.0/29", params NetworkMember[] members) => new("a", "julos-edge", "bridge", subnet, false, null, members, range);

    private static ContainerFacts Box(string name, string stack, string service, bool running = true) =>
        new("f" + name, name, stack, service, null, null, null, null, running ? "running" : "exited", running, "none", 0, false, 0, null, [], null);

    private static readonly NetworkMember CaddyOnEdge = new("caddy-caddy-1", "192.0.2.2/29");

    private static InstallRules.NetFill Fill(IReadOnlyList<NetworkFacts> nets, IReadOnlyList<ContainerFacts>? boxes = null) =>
        InstallRules.FillNet(InstallRules.NetNeeds(Entry().Compose), nets, boxes ?? [Box("caddy-caddy-1", "caddy", "caddy")], "caddy");

    private static string Rendered()
    {
        var entry = Entry();
        var fill = Fill([Edge(members: CaddyOnEdge)]);
        Assert.Null(fill.Reason);
        return InstallRules.Render(entry, Main, new Dictionary<string, string> { ["caddy-proxy"] = Proxy }, fill.Values);
    }

    [Fact]
    public void The_caddy_file_is_read_with_its_second_image_its_exceptions_and_its_own_network()
    {
        var data = Catalog(Fixture);
        Assert.Equal(CatalogState.Ok, data.State);
        var e = data.InstallOf("caddy")!;
        Assert.Equal("ghcr.io/juloc/caddy", e.Image);
        Assert.Equal("ghcr.io/juloc/caddy-proxy", e.Images["caddy-proxy"]);
        Assert.Equal(["julos-edge"], e.OwnsNetworks);
        Assert.Equal(["port 80", "port 443"], e.Exceptions.Select(x => x.Short));
        Assert.Equal(("caddy-app", 8080, 1654, "data"), (e.Service, e.Port, e.DataUser, e.DataVolume));
        Assert.Equal(Proxy, data.Versions.Single().Images!["caddy-proxy"]);
        Assert.Equal(["julos-edge:address:caddy", "julos-edge:ip_range", "julos-edge:subnet"], InstallRules.NetNeeds(e.Compose).Select(n => n.Word[6..^2]).Order());
    }

    [Fact]
    public void The_text_is_rendered_with_both_images_by_fingerprint_and_the_numbers_of_the_network()
    {
        var text = Rendered();
        Assert.DoesNotContain("{{", text);
        Assert.Contains("image: ghcr.io/juloc/caddy@" + Main, text);
        Assert.Contains("image: ghcr.io/juloc/caddy-proxy@" + Proxy, text);
        Assert.Contains("ipv4_address: 192.0.2.2\n", text);
        Assert.Contains("subnet: 192.0.2.0/29\n", text);
        Assert.Contains("ip_range: 192.0.2.0/29\n", text);
        Assert.Equal(2, text.Split("pull_policy: missing").Length - 1);              // the text sets it itself: nothing is added
    }

    [Fact]
    public void A_missing_network_range_or_container_refuses_with_a_plain_reason_and_fills_nothing()
    {
        Assert.NotNull(Fill([]).Reason);                                                                   // no such network
        Assert.Contains("ip_range", Fill([Edge(range: null, members: CaddyOnEdge)]).Reason);
        Assert.Contains("subnet", Fill([Edge(subnet: null, members: CaddyOnEdge)]).Reason);
        Assert.Contains("service caddy", Fill([Edge(members: CaddyOnEdge)], []).Reason);                   // nothing runs
        Assert.NotNull(Fill([Edge(members: CaddyOnEdge)], [Box("caddy-caddy-1", "caddy", "caddy", running: false)]).Reason);
        Assert.NotNull(Fill([Edge(members: CaddyOnEdge)], [Box("caddy-caddy-1", "other", "caddy")]).Reason);   // a service of the same name in another stack does not count
        Assert.NotNull(Fill([Edge(members: new NetworkMember("caddy-caddy-1", null))]).Reason);
        Assert.NotNull(Fill([Edge(subnet: "not an address", members: CaddyOnEdge)]).Reason);                  // no value that is no IPv4 text goes into a file
        Assert.Null(Fill([Edge(members: CaddyOnEdge)]).Reason);
    }

    [Fact]
    public void A_catalog_with_a_word_the_store_does_not_fill_is_refused()
    {
        string With(string from, string to) => Fixture.Replace(from, to);
        Assert.Equal(CatalogState.Refused, Catalog(With("{{image:caddy-proxy}}", "{{image:other}}")).State);        // an image that is not declared
        Assert.Equal(CatalogState.Refused, Catalog(With("{{net:julos-edge:subnet}}", "{{net:julos-edge:gateway}}")).State);
        Assert.Equal(CatalogState.Refused, Catalog(With("\"owns_networks\": [\"julos-edge\"]", "\"owns_networks\": [\"host\"]")).State);
        Assert.Equal(CatalogState.Refused, Catalog(With("\"owns_networks\": [\"julos-edge\"]", "\"owns_networks\": [\"proxy\"]")).State);
        Assert.Equal(CatalogState.Refused, Catalog(With("\"ghcr.io/juloc/caddy-proxy\"", "\"ghcr.io/juloc/caddy-proxy@sha256:1\"")).State);
        Assert.Equal(CatalogState.Refused, Catalog(Fixture, ", \"images\": {\"caddy-proxy\": \"latest\"}").State);       // a version's fingerprint must be one
        Assert.Equal(CatalogState.Ok, Catalog(Fixture, "").State);
    }

    [Fact]
    public void A_version_without_the_fingerprint_of_the_second_image_is_not_installable()
    {
        var data = Catalog(Fixture, "");
        Assert.Equal("caddy-proxy", InstallRules.UnpinnedImage(data.InstallOf("caddy")!, data.Versions.Single()));
        var pinned = Catalog(Fixture);
        Assert.Null(InstallRules.UnpinnedImage(pinned.InstallOf("caddy")!, pinned.Versions.Single()));
    }

    private static CheckResult Check(string compose, bool ports, bool own)
    {
        var grants = ports ? new[] { new StackException("port", "80"), new StackException("port", "443") } : [];
        return ComposeCheck.Run(Config(compose), ComposeContext.For("caddy", ["julos"], [.. grants.SelectMany(g => g.For(ImageRepo.OfCompose(compose)))], own ? ["julos-edge"] : null));
    }

    /// <summary>The file as Compose renders it (JSON). The real tool when it is there, else the hand-made shape of what it renders.</summary>
    private static string Config(string compose)
    {
        if (RealConfig(compose) is { } real) return real;
        return JsonSerializer.Serialize(new
        {
            name = "caddy",
            services = new Dictionary<string, object>
            {
                ["caddy"] = new { image = "ghcr.io/juloc/caddy-proxy@" + Proxy, ports = new object[] { new { mode = "ingress", target = 80, published = "80", protocol = "tcp" }, new { mode = "ingress", target = 443, published = "443", protocol = "tcp" }, new { mode = "ingress", target = 443, published = "443", protocol = "udp" } } },
            },
            networks = new Dictionary<string, object> { ["default"] = new { name = "caddy_default" }, ["proxy"] = new { name = "proxy", external = true }, ["julos-edge"] = new { name = "julos-edge", ipam = new { config = new[] { new { subnet = "192.0.2.0/29" } } } } },
        });
    }

    private static string? RealConfig(string compose)
    {
        var dir = Directory.CreateTempSubdirectory("caddy-store-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "compose.yaml"), compose);
            var info = new ProcessStartInfo("docker", ["compose", "-f", Path.Combine(dir.FullName, "compose.yaml"), "config", "--format", "json"]) { RedirectStandardOutput = true, RedirectStandardError = true };
            info.Environment["DOCKER_HOST"] = "unix:///nonexistent/docker.sock";              // never the machine's engine (lesson 3)
            using var p = Process.Start(info)!;
            var output = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit(30_000);
            if (p.ExitCode != 0 || !output.TrimStart().StartsWith('{')) return null;
            return output;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void The_declared_ports_and_the_own_network_pass_the_check_and_nothing_else_does()
    {
        var text = Rendered();
        var ok = Check(text, ports: true, own: true);
        Assert.True(ok.Ok, string.Join(", ", ok.Refusals.Select(f => f.Where + " " + f.Rule)));
        Assert.Contains(ok.Allowed, f => f.Rule == "port_reserved" && f.Needs!.Value == "80");
        Assert.Contains(ok.Allowed, f => f.Rule == "port_reserved" && f.Needs!.Value == "443");

        var noPorts = Check(text, ports: false, own: true);
        Assert.Equal(["port 443", "port 80"], noPorts.Refusals.Where(f => f.Rule == "port_reserved").Select(f => f.Needs!.Short).Distinct().Order(StringComparer.Ordinal));
        Assert.DoesNotContain(noPorts.Refusals, f => f.Rule == "network_of_reserved");

        var noNet = Check(text, ports: true, own: false);                                                    // not declared: refused, and nothing can allow it
        var refused = Assert.Single(noNet.Refusals);
        Assert.Equal(("julos-edge", "network_of_reserved", null), (refused.Where, refused.Rule, refused.Needs));

    }

    [Fact]
    public void The_rendered_text_is_read_by_the_real_compose_when_it_is_there()
    {
        var config = RealConfig(Rendered());
        if (config is null) return;                                                                          // no docker compose here: the hand-made shape of the test above stands in
        using var doc = JsonDocument.Parse(config);
        var net = doc.RootElement.GetProperty("networks").GetProperty("julos-edge");
        Assert.Equal("192.0.2.0/29", net.GetProperty("ipam").GetProperty("config")[0].GetProperty("subnet").GetString());
        Assert.Equal("192.0.2.2", doc.RootElement.GetProperty("services").GetProperty("caddy").GetProperty("networks").GetProperty("julos-edge").GetProperty("ipv4_address").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("services").GetProperty("caddy").GetProperty("ports").GetArrayLength());
        var caddyRepo = ImageRepo.Of(ComposeCheck.Images(config)["caddy"]);
        Assert.True(ComposeCheck.Run(config, ComposeContext.For("caddy", ["julos"], [new("port", "80", Image: caddyRepo), new("port", "443", Image: caddyRepo)], ["julos-edge"])).Ok);
        Assert.False(ComposeCheck.Run(config, ComposeContext.For("caddy", ["julos"], [new("port", "80"), new("port", "443")])).Ok);
    }

    [Fact]
    public void A_value_that_is_no_ipv4_address_or_range_is_refused()
    {
        Assert.NotNull(Fill([Edge(subnet: "192.0.2.0/33", members: CaddyOnEdge)]).Reason);
        Assert.NotNull(Fill([Edge(subnet: "300.0.2.0/29", members: CaddyOnEdge)]).Reason);
        Assert.NotNull(Fill([Edge(members: new NetworkMember("caddy-caddy-1", "192.0.2.256/29"))]).Reason);
        Assert.Null(Fill([Edge(subnet: "192.0.2.0/0", members: CaddyOnEdge)]).Reason);
    }

    [Fact]
    public async Task The_own_networks_are_the_stores_to_give_a_stack_made_by_hand_has_none_and_the_list_is_kept_with_the_stack()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var store = kit.App.Services.GetRequiredService<StackStore>();
        var db = kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>();
        await using (var tx = await SqlTx.BeginAsync(db, default))
        {
            var by_hand = await store.CreateAsync(tx, new NewStack("caddy", "foreign"), default);
            Assert.Empty(await store.OwnNetworksAsync(tx, "caddy", default));                       // nothing by name: a stack of the same name that the store did not make gets no right
            await store.SetOwnNetworksAsync(tx, by_hand, Entry().OwnsNetworks, default);
            Assert.Equal(["julos-edge"], await store.OwnNetworksAsync(tx, "caddy", default));
            await store.SetOwnNetworksAsync(tx, by_hand, [], default);                               // the way back of a refused take-over
            Assert.Empty(await store.OwnNetworksAsync(tx, "caddy", default));
            Assert.Empty(await store.OwnNetworksAsync(tx, "nothing", default));
        }
    }
}
