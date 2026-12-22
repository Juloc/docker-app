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


    private static ResourceUse Use(string? project, string[]? users = null, Neighbor[]? on = null, string? path = null) => new(project, Set(users ?? []), path, on ?? []);

    /// <summary>Another stack's container on a network: its service name, its container name and what it asks to be called besides.</summary>
    private static Neighbor On(string stack, string service, params string[] own)
    {
        var mine = new HashSet<string>(own, StringComparer.OrdinalIgnoreCase) { stack + "-" + service + "-1" };
        return new(stack, new HashSet<string>(mine, StringComparer.OrdinalIgnoreCase) { service }, mine);
    }

    private static MachineUse Has(Dictionary<string, ResourceUse>? volumes = null, Dictionary<string, ResourceUse>? networks = null, string[]? stacks = null, Action<Declared>? before = null)
    {
        var use = new MachineUse(volumes ?? [], networks ?? [], new HashSet<string>(stacks ?? [], StringComparer.OrdinalIgnoreCase));
        before?.Invoke(use.Before);
        return use;
    }

    /// <summary>A service <c>app</c> on one network. <paramref name="real"/> is the network's name as Compose renders it.</summary>
    private static Dictionary<string, object?> OnNet(Dictionary<string, object?>? service = null, string key = "proxy", string real = "proxy", bool external = true, Dictionary<string, object?>? endpoint = null)
    {
        var svc = F(("image", "x:1"), ("networks", F((key, endpoint))));
        foreach (var (k, v) in service ?? []) svc[k] = v;
        var net = F(("name", real));
        if (external) net["external"] = true;
        return F(("name", "web"), ("services", F(("app", svc), ("db", F(("image", "x:1"))))), ("networks", F((key, net))));
    }

    /// <summary>A proxy network with several stacks that have a service <c>app</c>, a password safe and a protected stack.</summary>
    private static MachineUse Proxy(Action<Declared>? before = null) => Has(networks: new()
        {
            ["proxy"] = Use("caddy", ["caddy", "julos", "finance", "todo", "notes", "pages", "files", "secrets", "a-b"],
            [
                On("julos", "julos", "auth.example.com"), On("finance", "app"), On("todo", "app"), On("notes", "app"), On("pages", "app"), On("files", "app"), On("files", "db", "cloudfiles"),
                On("secrets", "safe", "vault.example.com"), On("a-b", "web"),
            ]),
        }, stacks: ["caddy", "julos", "finance", "todo", "notes", "pages", "files", "secrets", "a-b", "vaultwarden"], before: before);

    private static Dictionary<string, object?> Named(string service, Dictionary<string, object?>? fields = null)
    {
        var svc = F(("image", "x:1"), ("networks", F(("proxy", null))));
        foreach (var (k, v) in fields ?? []) svc[k] = v;
        return F(("name", "web"), ("services", F((service, svc))), ("networks", F(("proxy", F(("name", "proxy"), ("external", true))))));
    }

    [Theory]
    [InlineData("cloud")]                       // free and harmless
    [InlineData("files.example.com")]
    [InlineData("app")]                         // the stack's own service name, shared by many
    [InlineData("server")]
    [InlineData("web-app-1")]
    public void A_new_host_name_that_nobody_else_has_passes_on_a_shared_network(string host) => Assert.Empty(Codes(Named("app", F(("hostname", host))), Proxy()));

    [Theory]
    [InlineData("vaultwarden")]                 // the name of another stack
    [InlineData("finance")]
    [InlineData("finance-app-1")]               // a container's name
    [InlineData("db")]                          // another stack's service answers to it
    [InlineData("VAULT.example.com")]           // another stack's host name
    [InlineData("auth.example.com")]            // a protected stack's
    [InlineData("caddy")]                       // reserved
    [InlineData("julos-x")]
    [InlineData("${NAME}")]                     // cannot be read
    public void A_new_host_name_of_another_is_refused_and_the_same_one_that_runs_stays_unless_a_protected_stack_is_hit(string host)
    {
        Assert.Equal(["app:hostname_shared"], Codes(Named("app", F(("hostname", host))), Proxy()));
        var runs = Proxy(d => { d.Word("app", "proxy", "app"); d.Word("app", "proxy", host); });
        var protectedOne = host is "auth.example.com" or "caddy" or "julos-x";
        Assert.Equal(protectedOne ? ["app:hostname_shared"] : [], Codes(Named("app", F(("hostname", host))), runs));
    }

    [Theory]
    [InlineData("app", true)]                   // five stacks have it
    [InlineData("db", true)]
    [InlineData("web", true)]
    [InlineData("server", true)]
    [InlineData("redis", true)]
    [InlineData("safe", true)]                  // a service name of another stack is shared like any other
    [InlineData("vaultwarden", false)]          // the name of another stack
    [InlineData("finance", false)]
    [InlineData("cloudfiles", false)]           // another stack's alias
    [InlineData("vault.example.com", false)]    // another stack's host name
    public void A_new_service_name_on_a_shared_network_is_not_another_stacks_own_name(string service, bool fine)
    {
        Assert.Equal(fine ? [] : [service + ":service_name_shared"], Codes(Named(service), Proxy()));
        Assert.Empty(Codes(Named(service), Proxy(d => d.Word(service, "proxy", service))));                     // it runs already
    }

    [Fact]
    public void A_service_name_that_is_a_real_container_name_of_another_stack_is_refused_although_it_starts_with_the_own_stack()
    {
        Assert.Equal(["a-b-web-1:service_name_shared"], Codes(Named("a-b-web-1"), Proxy(), stack: "a"));
        Assert.Empty(Codes(Named("a-b-web-2"), Proxy(), stack: "a"));
    }

    [Fact]
    public void A_fixed_container_name_another_answers_to_is_refused_when_new_whatever_is_allowed()
    {
        var grant = (string n) => new StackException[] { new("container_name", n) };
        Assert.Equal(["app:container_name_shared"], Codes(Named("app", F(("container_name", "Cloudfiles"))), Proxy(), grant("Cloudfiles")));
        Assert.Equal(["app:container_name_shared"], Codes(Named("app", F(("container_name", "vaultwarden"))), Proxy(), grant("vaultwarden")));
        Assert.Empty(Codes(Named("app", F(("container_name", "Cloudfiles"))), Proxy(d => d.ContainerName("Cloudfiles")), grant("Cloudfiles")));
        Assert.Empty(Codes(Named("app", F(("container_name", "mine"))), Proxy(), grant("mine")));
        Assert.Equal(["app:container_name"], Codes(Named("app", F(("container_name", "Caddy"))), Proxy(), grant("Caddy")));   // a reserved name in another case is reserved
    }

    [Fact]
    public void A_network_only_this_stack_uses_is_its_own_whatever_older_project_name_is_on_it()
    {
        var older = Has(networks: new() { ["old_default"] = Use("old", ["web"]) }, stacks: ["finance"]);
        var file = OnNet(F(("hostname", "finance")), "n", "old_default", external: false, F(("aliases", new[] { "backend" })));
        Assert.Empty(Codes(file, older));
    }

    [Fact]
    public void A_guest_on_the_stacks_own_network_narrows_only_what_is_new_and_only_by_the_names_it_has_there()
    {
        var guest = (Action<Declared>? before) => Has(networks: new() { ["web_default"] = Use("web", ["web", "school"], [On("school", "app", "backend")]) }, stacks: ["school"], before: before);
        var alias = (string word) => OnNet(null, "default", "web_default", external: false, F(("aliases", new[] { word })));
        Assert.Empty(Codes(alias("database"), guest(null)));
        Assert.Equal(["app:alias_shared"], Codes(alias("backend"), guest(null)));
        Assert.Empty(Codes(alias("backend"), guest(d => d.Word("app", "web_default", "backend"))));
        Assert.Equal(["app:hostname_shared"], Codes(OnNet(F(("hostname", "school-app-1")), "default", "web_default", external: false), guest(null)));
        Assert.Equal(["app:alias_shared"], Codes(alias("caddy"), guest(null)));
        Assert.Empty(Codes(alias("caddy"), guest(d => d.Word("app", "web_default", "caddy"))));        // no protected stack is there to hear it
        Assert.Empty(Codes(alias("elsewhere"), guest(null)));                                              // a name the guest has on another network is not on this one
    }

    [Fact]
    public void A_network_mode_that_names_a_network_is_that_very_network()
    {
        object Mode(Dictionary<string, object?> net)
        {
            return F(("services", F(("app", F(("image", "x:1"), ("network_mode", "proxy"))))), ("networks", F(("proxy", net))));
        }
        Assert.Empty(Codes(Mode(F(("name", "proxy"), ("external", true)))));
        Assert.Equal(["app:network_mode_other"], Codes(Mode(F(("name", "web_proxy")))));           // Docker would join the real `proxy`, not this one
        Assert.Empty(Codes(Mode(F(("name", "web_proxy"))), Has(before: d => d.Word("app", "proxy", "app"))));   // it runs like this already
        Assert.Equal(["app:network_mode_other"], Codes(F(("services", F(("app", F(("image", "x:1"), ("network_mode", "school_default")))))))) ;
        Assert.Equal(["proxy:network_shared_name"], Codes(Mode(F(("name", "proxy")))));
    }

    [Fact]
    public void A_renamed_service_keeps_its_host_name_and_its_fixed_container_name()
    {
        var before = Proxy(d => { d.Word("old", "proxy", "old"); d.Word("old", "proxy", "vault.example.com"); d.Word("old", "proxy", "cloudfiles"); d.ContainerName("cloudfiles"); });
        Assert.Empty(Codes(Named("renamed", F(("hostname", "vault.example.com"))), before));
        Assert.Empty(Codes(Named("renamed", F(("container_name", "cloudfiles"))), before, [new("container_name", "cloudfiles")]));
        Assert.Equal(["renamed:hostname_shared"], Codes(Named("renamed", F(("hostname", "finance"))), before));
    }

    [Fact]
    public void A_network_mode_that_runs_already_still_has_its_new_names_looked_at()
    {
        // the file's network of that key is another one by name; the service joins the real `proxy`, as it did before
        object Mode(string? host)
        {
            var svc = F(("image", "x:1"), ("network_mode", "proxy"));
            if (host is not null) svc["hostname"] = host;
            return F(("name", "web"), ("services", F(("app", svc))), ("networks", F(("proxy", F(("name", "web_proxy"))))));
        }
        var runs = Proxy(d => d.Word("app", "proxy", "app"));
        Assert.Empty(Codes(Mode(null), runs));
        Assert.Empty(Codes(Mode("cloud"), runs));
        Assert.Equal(["app:hostname_shared"], Codes(Mode("finance"), runs));
        Assert.Contains("proxy", ComposeCheck.Named(JsonSerializer.Serialize(Mode(null)), "web").Networks);
    }

    [Fact]
    public void On_the_way_back_only_what_hits_a_protected_stack_is_refused()
    {
        string[] Back(object config) => [.. ComposeCheck.Run(JsonSerializer.Serialize(config), new ComposeContext("web", Set("julos", "caddy"), [], Machine: Proxy(), WayBack: true)).Refusals.Select(f => f.Code)];
        Assert.Empty(Back(Named("vaultwarden", F(("hostname", "finance")))));
        Assert.Equal(["app:hostname_shared"], Back(Named("app", F(("hostname", "auth.example.com")))));      // the protected stack answers to it
        Assert.Equal(["app:hostname_shared"], Back(Named("app", F(("hostname", "caddy")))));
        var theirs = Has(new() { ["school_data"] = Use("school", ["school"]) });
        Assert.Empty(ComposeCheck.Run(JsonSerializer.Serialize(WithVolume("school_data")), new ComposeContext("web", Set(), [], Machine: theirs, WayBack: true)).Refusals);
    }

    [Fact]
    public void Aliases_and_addresses_on_another_stacks_network_stay_only_when_they_run_already()
    {
        var theirs = (Action<Declared>? before) => Has(networks: new() { ["school_default"] = Use("school", ["school"]) }, before: before);
        var allow = new StackException[] { new("network", "school_default") };
        var file = OnNet(null, "n", "school_default", external: false, F(("aliases", new[] { "x" }), ("ipv4_address", "192.0.2.7")));
        Assert.Equal(["app:external_network_attach"], Codes(file, theirs(null), allow));
        Assert.Empty(Codes(file, theirs(d => { d.Word("app", "school_default", "x"); d.Word("app", "school_default", "192.0.2.7"); }), allow));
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
    public void The_names_a_file_asks_for_are_its_real_ones_and_what_it_declares_is_not_new()
    {
        var config = JsonSerializer.Serialize(F(("services", F(("app", F(("image", "x:1"), ("container_name", "mine"), ("hostname", "cloud"), ("networks", F(("n", F(("aliases", new[] { "files" })))))  ,
                ("volumes", new[] { F(("type", "volume"), ("source", "data"), ("target", "/d")) }))))),
            ("volumes", F(("data", F()), ("unused", F(("name", "school_data"))))), ("networks", F(("n", F(("name", "school_default"))), ("other", F())))));
        var named = ComposeCheck.Named(config, "web");
        Assert.Equal(["web_data"], named.Volumes);
        Assert.Equal(["school_default", "web_other"], named.Networks.Order());
        var before = new Declared();
        ComposeCheck.Declare(config, "web", before);
        Assert.True(before.HasVolume("web_data"));
        Assert.True(before.HasNetwork("school_default"));
        Assert.False(before.HasNetwork("web_other"));                                                    // declared only, no service is on it
        Assert.True(before.HasContainerName("mine"));
        Assert.All(new[] { "app", "cloud", "files", "mine" }, w => Assert.True(before.HasWord("school_default", w), w));
        Assert.True(before.Joins("app", "school_default"));
        Assert.False(before.HasWord("web_other", "cloud"));
    }

    [Fact]
    public void A_volume_and_a_network_the_version_that_runs_asks_for_stay()
    {
        var use = (Action<Declared>? before) => Has(new() { ["school_data"] = Use("school", ["school"]) }, new() { ["school_default"] = Use("school", ["school"]) }, before: before);
        Assert.Equal(["data:volume_foreign"], Codes(WithVolume("school_data"), use(null)));
        Assert.Empty(Codes(WithVolume("school_data"), use(d => d.Volume("school_data"))));
        Assert.Equal(["n:network_foreign"], Codes(WithNet("school_default"), use(null)));
        Assert.Empty(Codes(WithNet("school_default"), use(d => d.Network("school_default"))));
    }
}
