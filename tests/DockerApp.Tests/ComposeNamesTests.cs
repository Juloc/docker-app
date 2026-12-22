using System.Text.Json;
using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>Decision 209: the names a file gives on a shared network, and the volumes and networks of another stack. Pure: the machine is a <see cref="MachineUse"/> the test writes.</summary>
public class ComposeNamesTests
{
    private static Dictionary<string, object?> F(params (string, object?)[] pairs) => pairs.ToDictionary(p => p.Item1, p => p.Item2);

    private static HashSet<string> Set(params string[] words) => [.. words];

    private static CheckResult Check(object config, MachineUse? machine = null, IEnumerable<StackException>? allow = null, string stack = "web") =>
        ComposeCheck.Run(JsonSerializer.Serialize(config), new ComposeContext(stack, Set("julos", "caddy"), (allow ?? []).Select(g => g with { Image = g.Image ?? "x" }).ToList(), Machine: machine));

    private static string[] Codes(object config, MachineUse? machine = null, IEnumerable<StackException>? allow = null, string stack = "web") =>
        [.. Check(config, machine, allow, stack).Refusals.Select(f => f.Code)];

    private static MachineUse Has(Dictionary<string, ResourceUse>? volumes = null, Dictionary<string, ResourceUse>? networks = null) => new(volumes ?? [], networks ?? []);

    private static ResourceUse Use(string? project, string[]? users = null, string[]? names = null, string? path = null) =>
        new(project, Set(users ?? []), path, new HashSet<string>(names ?? [], StringComparer.OrdinalIgnoreCase));

    /// <summary>A service <c>app</c> on one network. <paramref name="real"/> is the network's name as Compose renders it.</summary>
    private static Dictionary<string, object?> OnNet(Dictionary<string, object?>? service = null, string key = "proxy", string real = "proxy", bool external = true, Dictionary<string, object?>? endpoint = null)
    {
        var svc = F(("image", "x:1"), ("networks", F((key, endpoint))));
        foreach (var (k, v) in service ?? []) svc[k] = v;
        var net = F(("name", real));
        if (external) net["external"] = true;
        return F(("name", "web"), ("services", F(("app", svc), ("db", F(("image", "x:1"))))), ("networks", F((key, net))));
    }

    [Theory]
    [InlineData("app", true)]
    [InlineData("db", true)]
    [InlineData("web", true)]
    [InlineData("web-app", true)]
    [InlineData("web-app-1", true)]
    [InlineData("web-db-2", true)]
    [InlineData("web-other", false)]
    [InlineData("web-app-x", false)]
    [InlineData("school-notes", false)]
    [InlineData("school-notes-app-1", false)]
    [InlineData("caddy", false)]
    [InlineData("CADDY", false)]
    [InlineData("julos-app-1", false)]
    [InlineData("files.example.com", false)]
    [InlineData("${NAME}", false)]
    public void On_a_shared_network_a_host_name_is_the_stacks_own_or_refused(string host, bool fine)
    {
        var got = Codes(OnNet(F(("hostname", host))), allow: [new("port", "80")]);
        if (fine) Assert.Empty(got); else Assert.Equal(["app:hostname_shared"], got);
    }

    [Fact]
    public void On_a_network_of_the_stacks_own_a_host_name_is_free_and_others_on_it_narrow_that()
    {
        var own = OnNet(F(("hostname", "school-notes")), "default", "web_default", external: false);
        Assert.Empty(Codes(own));
        Assert.Empty(Codes(own, Has(networks: new() { ["web_default"] = Use("web", ["web"]) })));
        var joined = Has(networks: new() { ["web_default"] = Use("web", ["web", "school"], ["school-web-1", "web"]) });
        Assert.Empty(Codes(own, joined));                                                                             // not reserved, and nobody else answers to it
        Assert.Equal(["app:hostname_shared"], Codes(OnNet(F(("hostname", "school-web-1")), "default", "web_default", external: false), joined));
        Assert.Equal(["app:hostname_shared"], Codes(OnNet(F(("hostname", "julos")), "default", "web_default", external: false), joined));
        Assert.Empty(Codes(OnNet(F(("hostname", "app")), "default", "web_default", external: false), Has(networks: new() { ["web_default"] = Use("web", ["web", "school"], ["app"]) })));   // the stack's own service name stays
    }

    [Fact]
    public void The_stacks_name_is_refused_as_a_host_name_when_another_stack_answers_to_it()
    {
        var machine = Has(networks: new() { ["proxy"] = Use("caddy", ["caddy", "other"], ["web"]) });
        Assert.Equal(["app:hostname_shared"], Codes(OnNet(F(("hostname", "web"))), machine));
        Assert.Empty(Codes(OnNet(F(("hostname", "app"))), machine));
    }

    [Fact]
    public void A_network_mode_that_names_a_network_is_that_very_network()
    {
        object Mode(Dictionary<string, object?> net, string? host = null)
        {
            var svc = F(("image", "x:1"), ("network_mode", "proxy"));
            if (host is not null) svc["hostname"] = host;
            return F(("services", F(("app", svc))), ("networks", F(("proxy", net))));
        }
        Assert.Empty(Codes(Mode(F(("name", "proxy"), ("external", true)))));
        Assert.Equal(["app:hostname_shared"], Codes(Mode(F(("name", "proxy"), ("external", true)), "school-notes")));
        Assert.Equal(["app:network_mode_other"], Codes(Mode(F(("name", "web_proxy")))));           // Docker would join the real `proxy`, not this one
        Assert.Equal(["app:network_mode_other"], Codes(F(("services", F(("app", F(("image", "x:1"), ("network_mode", "school_default")))))))) ;
        var foreign = Mode(F(("name", "proxy")));                                                 // the key and the name agree: it is looked at like any network of that name
        Assert.Equal(["proxy:network_shared_name"], Codes(foreign));
    }

    [Fact]
    public void Aliases_are_refused_on_another_stacks_network_and_reserved_or_taken_ones_on_an_own_one_that_others_joined()
    {
        var aliases = (string word) => F(("aliases", new[] { word }));
        var theirs = Has(networks: new() { ["school_default"] = Use("school", ["school"]) });
        var allow = new StackException[] { new("network", "school_default") };
        Assert.Equal(["app:external_network_attach"], Codes(OnNet(null, "n", "school_default", external: false, aliases("x")), theirs, allow));
        var mine = Has(networks: new() { ["web_default"] = Use("web", ["web", "school"], ["school-web-1", "backend"]) });
        Assert.Empty(Codes(OnNet(null, "default", "web_default", external: false, aliases("database")), mine));
        Assert.Equal(["app:alias_shared"], Codes(OnNet(null, "default", "web_default", external: false, aliases("backend")), mine));
        Assert.Equal(["app:alias_shared"], Codes(OnNet(null, "default", "web_default", external: false, aliases("caddy")), mine));
        Assert.Empty(Codes(OnNet(null, "default", "web_default", external: false, aliases("caddy"))));
    }

    [Fact]
    public void A_fixed_container_name_that_another_stack_answers_to_is_refused_whatever_is_allowed()
    {
        var machine = Has(networks: new() { ["proxy"] = Use("caddy", ["caddy", "school"], ["cache", "db", "school-web-1"]) });
        var grant = (string n) => new StackException[] { new("container_name", n) };
        Assert.Equal(["app:container_name_shared"], Codes(OnNet(F(("container_name", "cache"))), machine, grant("cache")));
        Assert.Equal(["app:container_name_shared"], Codes(OnNet(F(("container_name", "Cache"))), machine, grant("Cache")));
        Assert.Empty(Codes(OnNet(F(("container_name", "db"))), machine, grant("db")));                                 // the stack's own service name
        Assert.Empty(Codes(OnNet(F(("container_name", "mine"))), machine, grant("mine")));
        Assert.Equal(["app:container_name"], Codes(OnNet(F(("container_name", "Caddy"))), machine, grant("Caddy")));   // a reserved name in another case is reserved
    }

    [Fact]
    public void A_service_name_on_another_stacks_network_follows_the_rule_of_the_shared_ones()
    {
        var config = F(("services", F(("caddy", F(("image", "x:1"), ("networks", F(("n", null))))))), ("networks", F(("n", F(("name", "school_default"))))));
        var machine = Has(networks: new() { ["school_default"] = Use("school", ["school"]) });
        Assert.Equal(["caddy:service_name_shared"], Codes(config, machine, [new("network", "school_default")]));
    }

    private static Dictionary<string, object?> WithVolume(string real = "web_data", bool readOnly = false) =>
        F(("services", F(("app", F(("image", "x:1"), ("volumes", new[] { F(("type", "volume"), ("source", "data"), ("target", "/data"), ("read_only", readOnly)) }))))),
          ("volumes", F(("data", F(("name", real))))));

    [Fact]
    public void A_volume_of_another_stack_is_refused_and_the_stacks_own_is_fine()
    {
        Assert.Empty(Codes(WithVolume()));                                                                             // nothing is there yet
        Assert.Empty(Codes(WithVolume(), Has(volumes: new() { ["web_data"] = Use("web") })));
        Assert.Empty(Codes(WithVolume(), Has(volumes: new() { ["web_data"] = Use(null) })));                           // no label, no user: nobody's
        Assert.Empty(Codes(WithVolume("media"), Has(volumes: new() { ["media"] = Use(null, ["web"]) })));             // no label, used by this stack only
        Assert.Empty(Codes(WithVolume("old_data"), Has(volumes: new() { ["old_data"] = Use("old", ["web"]) })));     // an older project name, taken over as it runs
        Assert.Empty(Codes(WithVolume("media"), Has(volumes: new() { ["media"] = Use("school", ["web", "school"]) })));   // shared with another stack since before
        Assert.Equal(["data:volume_foreign"], Codes(WithVolume("school_data"), Has(volumes: new() { ["school_data"] = Use("school") })));
        Assert.Equal(["data:volume_foreign"], Codes(WithVolume("school_data"), Has(volumes: new() { ["school_data"] = Use(null, ["school"]) })));
        Assert.Equal(["data:volume_foreign"], Codes(WithVolume("school_data"), Has(volumes: new() { ["school_data"] = Use("school", ["school"]) })));
    }

    [Fact]
    public void A_volume_of_another_stack_is_allowed_by_the_exception_for_its_folder_at_that_place()
    {
        var machine = Has(volumes: new() { ["school_data"] = Use("school", ["school"], path: "/var/lib/docker/volumes/school_data/_data") });
        var need = Check(WithVolume("school_data"), machine).Refusals.Single().Needs;
        Assert.Equal(new StackException("bind_mount", "/var/lib/docker/volumes/school_data/_data", "/data", Image: "x"), need);
        var got = Check(WithVolume("school_data"), machine, [need!]);
        Assert.Empty(got.Refusals);
        Assert.Equal(["data:volume_foreign"], got.Allowed.Select(f => f.Code));
        var readOnly = need! with { ReadOnly = true };
        Assert.Equal(["data:volume_foreign"], Codes(WithVolume("school_data"), machine, [readOnly]));                  // a read-only grant does not allow writing
        Assert.Empty(Codes(WithVolume("school_data", readOnly: true), machine, [readOnly]));
        Assert.Equal(["data:volume_foreign"], Codes(WithVolume("school_data"), machine, [new("bind_mount", "/var/lib/docker/volumes/other/_data", "/data")]));
    }

    private static Dictionary<string, object?> WithNet(string real) =>
        F(("services", F(("app", F(("image", "x:1"), ("networks", F(("n", null))))))), ("networks", F(("n", F(("name", real))))));

    [Fact]
    public void A_network_of_another_stack_is_refused_without_being_called_external_and_the_exception_network_allows_it()
    {
        Assert.Empty(Codes(WithNet("web_n"), Has(networks: new() { ["web_n"] = Use("web", ["web"]) })));
        Assert.Empty(Codes(WithNet("web_n"), Has(networks: new() { ["web_n"] = Use(null) })));
        Assert.Empty(Codes(WithNet("shared"), Has(networks: new() { ["shared"] = Use("older", ["web"]) })));
        var theirs = Has(networks: new() { ["school_default"] = Use("school") });
        Assert.Equal(["n:network_foreign"], Codes(WithNet("school_default"), theirs));
        Assert.Equal(["n:network_foreign"], Codes(WithNet("loose"), Has(networks: new() { ["loose"] = Use(null, ["school"]) })));
        Assert.Equal(new StackException("network", "school_default", Image: "x"), Check(WithNet("school_default"), theirs).Refusals.Single().Needs);
        Assert.Empty(Codes(WithNet("school_default"), theirs, [new("network", "school_default")]));
        var listed = Has(networks: new() { ["proxy"] = Use("caddy", ["caddy"]) });
        Assert.Empty(Codes(OnNet(), listed));                                                                          // the shared proxy network is on the list
        var external = OnNet(null, "n", "school_default");
        Assert.Equal(["n:external_not_allowed"], Codes(external, theirs));                                             // one refusal, one exception
    }

    [Fact]
    public void A_network_the_catalog_lets_the_stack_own_is_its_own()
    {
        var context = new ComposeContext("web", Set("julos"), OwnNetworks: Set("shared-net"), Machine: Has(networks: new() { ["shared-net"] = Use("older") }));
        Assert.Empty(ComposeCheck.Run(JsonSerializer.Serialize(WithNet("shared-net")), context).Refusals);
    }

    [Fact]
    public void The_names_a_file_asks_for_are_its_real_ones_and_what_ran_before_counts_as_used()
    {
        var config = JsonSerializer.Serialize(F(("services", F(("app", F(("image", "x:1"), ("networks", F(("n", null))), ("volumes", new[] { F(("type", "volume"), ("source", "data"), ("target", "/d")) }))))),
            ("volumes", F(("data", F()), ("unused", F(("name", "school_data"))))), ("networks", F(("n", F(("name", "school_default"))), ("other", F())))));
        var named = ComposeCheck.Named(config, "web");
        Assert.Equal(["web_data"], named.Volumes);
        Assert.Equal(["school_default", "web_other"], named.Networks.Order());
        Assert.Equal(["school_default"], named.Joined);
        var use = Has(new() { ["web_data"] = Use("older") }, new() { ["school_default"] = Use("school"), ["web_other"] = Use("school") }).AlreadyUsed("web", named);
        Assert.False(use.Volumes["web_data"].ForeignTo("web"));
        Assert.False(use.Networks["school_default"].ForeignTo("web"));
        Assert.True(use.Networks["web_other"].ForeignTo("web"));                                                       // declared only, not joined
    }
}
