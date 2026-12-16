using System.Text.Json;
using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The rules of a Compose file (the deployer's lint and the filter's refusals, decision 66), one test for each group of rules, on the file as Compose renders it. Pure: no Docker, no database.</summary>
public class ComposeCheckTests
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    private static Dictionary<string, object?> Svc(Dictionary<string, object?>? fields = null)
    {
        var service = new Dictionary<string, object?> { ["image"] = "x:1" };
        foreach (var (k, v) in fields ?? []) service[k] = v;
        return new() { ["services"] = new Dictionary<string, object?> { ["web"] = service } };
    }

    /// <summary>Grants of every kind, as wide as they can be made: what no exception can allow stays refused even with all of them (decision 71).</summary>
    private static readonly StackException[] EveryGrant =
    [
        new("bind_mount", "/", "/x", Below: true), new("bind_mount", "/etc", "/etc", Below: true), new("cap_add", "ALL"), new("device", "/dev"), new("security_opt", "seccomp=unconfined"), new("port", "80"),
        new("network_mode", "host"), new("socket", "/var/run/docker.sock"),
    ];

    private static Dictionary<string, object?> F(params (string, object?)[] pairs) => pairs.ToDictionary(p => p.Item1, p => p.Item2);

    private static CheckResult Check(object config, string stack = "web", IEnumerable<StackException>? allow = null, IEnumerable<string>? reserved = null, IEnumerable<string>? external = null, IEnumerable<int>? ports = null) =>
        ComposeCheck.Run(JsonSerializer.Serialize(config), new ComposeContext(stack, (reserved ?? []).ToHashSet(), (allow ?? []).Select(g => g with { Image = g.Image ?? "x" }).ToList(), (external ?? ComposeContext.DefaultExternal).ToHashSet(), ports is null ? null : ports.ToHashSet()));

    private static string[] Codes(object config, string stack = "web", IEnumerable<StackException>? allow = null, IEnumerable<string>? reserved = null, IEnumerable<string>? external = null, IEnumerable<int>? ports = null) =>
        [.. Check(config, stack, allow, reserved, external, ports).Refusals.Select(f => f.Code)];

    private static Dictionary<string, object?> Port(object published, string? hostIp = null)
    {
        var p = F(("mode", "ingress"), ("target", 8080), ("published", published.ToString()), ("protocol", "tcp"));
        if (hostIp is not null) p["host_ip"] = hostIp;
        return Svc(F(("ports", new[] { p })));
    }

    [Fact]
    public void A_plain_file_passes_and_has_no_finding()
    {
        var result = Check(Svc(F(("volumes", new[] { F(("type", "volume"), ("source", "data"), ("target", "/data")) }))));
        Assert.True(result.Ok);
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData("privileged", true, "privileged")]
    [InlineData("pid", "host", "pid_host")]
    [InlineData("network_mode", "host", "network_mode_host")]
    [InlineData("ipc", "host", "ipc_host")]
    [InlineData("devices", new[] { "/dev/sda" }, "devices")]
    [InlineData("security_opt", new[] { "seccomp=unconfined" }, "security_opt")]
    [InlineData("env_file", new[] { "x.env" }, "env_file")]
    public void Each_dangerous_setting_is_refused(string key, object value, string rule) => Assert.Equal(["web:" + rule], Codes(Svc(F((key, value)))));

    [Fact]
    public void Capabilities_beyond_the_default_set_are_refused_and_the_default_ones_are_not()
    {
        Assert.Equal(["web:cap_add"], Codes(Svc(F(("cap_add", new[] { "SYS_ADMIN" })))));
        Assert.Equal(["web:cap_add"], Codes(Svc(F(("cap_add", new[] { "NET_BIND_SERVICE", "NET_ADMIN" })))));
        Assert.Equal(["web:cap_add"], Codes(Svc(F(("cap_add", new[] { "ALL" })))));
        Assert.Empty(Codes(Svc(F(("cap_add", new[] { "NET_BIND_SERVICE", "CAP_CHOWN" })))));
    }

    [Fact]
    public void Host_paths_are_refused_for_now_and_so_is_the_docker_socket_of_any_stack_but_the_docker_apps_own()
    {
        var bind = F(("type", "bind"), ("source", "/etc"), ("target", "/h"));
        var sock = F(("type", "bind"), ("source", "/var/run/docker.sock"), ("target", "/s"));
        Assert.Equal(["web:bind_mount"], Codes(Svc(F(("volumes", new[] { bind })))));
        Assert.Equal(["web:docker_socket"], Codes(Svc(F(("volumes", new[] { sock })))));
        Assert.Equal(["web:docker_socket"], Codes(Svc(F(("volumes", new[] { sock }))), allow: [new("bind_mount", "/var/run/docker.sock", "/s")]));         // a folder exception is not the socket's
        Assert.Empty(Codes(Svc(F(("volumes", new[] { sock }))), stack: "docker-app"));
        Assert.Equal(["web:bind_mount"], Codes(Svc(F(("volumes", new[] { bind }))), stack: "docker-app"));                                                 // the socket is the one host path
        Assert.Empty(Codes(Svc(F(("volumes", new[] { bind }))), allow: [new("bind_mount", "/etc", "/h")]));                                                  // the exception of slice 3c (decision 71)
        Assert.Equal(["web:volume_type"], Codes(Svc(F(("volumes", new[] { F(("type", "npipe"), ("source", "x"), ("target", "y")) })))));
        Assert.Contains("web:root_with_bind", Codes(Svc(F(("user", "0:0"), ("volumes", new[] { bind })))));
    }

    [Theory]
    [InlineData("build")]
    [InlineData("volumes_from")]
    [InlineData("env_file")]
    public void Build_volumes_from_and_env_file_are_refused_and_no_exception_allows_them(string key)
    {
        object value = key switch { "build" => F(("context", "."), ("additional_contexts", F(("x", "/etc")))), "volumes_from" => new[] { "db" }, _ => new[] { "x.env" } };
        Assert.Equal(["web:" + key], Codes(Svc(F((key, value))), allow: EveryGrant));
    }

    [Fact]
    public void Every_key_that_is_not_known_is_refused_and_no_exception_names_it()
    {
        Assert.Equal(["web:key_gpus", "web:key_runtime"], Codes(Svc(F(("runtime", "nvidia"), ("gpus", "all")))));
        Assert.Equal(["web:key_runtime"], Codes(Svc(F(("runtime", "nvidia"))), allow: EveryGrant));        // an exception is of a kind (decision 71); a key is none
        Assert.Equal(["file:top_include"], Codes(F(("services", F()), ("include", new[] { "/etc/x.yml" }))));
        Assert.Equal(["web:key_deploy_placement"], Codes(Svc(F(("deploy", F(("resources", F(("limits", F(("cpus", "1"))))), ("placement", F())))))));
        Assert.Empty(Codes(Svc(F(("x-note", "free")))));
    }

    [Fact]
    public void A_service_may_not_join_another_ones_network_pid_or_ipc_nor_use_any_mode_but_a_plain_one()
    {
        foreach (var (key, value, rule) in new[] { ("network_mode", "container:julos", "network_mode_container"), ("network_mode", "service:db", "network_mode_container"), ("pid", "container:julos", "pid_host"),
                                                   ("pid", "service:db", "pid_host"), ("ipc", "container:x", "ipc_host"), ("ipc", "shareable", "ipc_host"), ("network_mode", "host", "network_mode_host"), ("network_mode", "somewhere", "network_mode_other") })
            Assert.Equal(["web:" + rule], Codes(Svc(F((key, value)))));
        Assert.Equal(["web:network_mode_container"], Codes(Svc(F(("network_mode", "container:julos"))), allow: EveryGrant));        // no exception for the ones that join another container
        Assert.Equal(["web:pid_host"], Codes(Svc(F(("pid", "container:julos"))), allow: EveryGrant));
        Assert.Empty(Codes(Svc(F(("network_mode", "none")))));
        Assert.Empty(Codes(Svc(F(("network_mode", "bridge")))));
        Assert.Empty(Codes(new Dictionary<string, object?> { ["services"] = F(("web", F(("image", "x:1"), ("network_mode", "backend")))), ["networks"] = F(("backend", F())) }));
    }

    [Fact]
    public void Volumes_and_networks_of_a_protected_stack_cannot_be_named_and_odd_drivers_are_refused()
    {
        string[] reserved = ["julos", "caddy"];
        Dictionary<string, object?> With(string key, object value) => F(("services", F()), (key, value));
        Assert.Equal(["julos_data:volume_of_reserved"], Codes(With("volumes", F(("julos_data", F(("name", "julos_data"))))), reserved: reserved, allow: EveryGrant));
        Assert.Equal(["mine:volume_of_reserved"], Codes(With("volumes", F(("mine", F(("name", "caddy-data"))))), reserved: reserved, allow: EveryGrant));
        Assert.Equal(["x:network_of_reserved"], Codes(With("networks", F(("x", F(("name", "julos_default"))))), reserved: reserved, allow: EveryGrant));
        Assert.Equal(["v:volume_driver_opts"], Codes(With("volumes", F(("v", F(("driver", "local"), ("driver_opts", F(("type", "none"), ("device", "/"), ("o", "bind"))))))), allow: EveryGrant));
        Assert.Equal(["v:volume_driver"], Codes(With("volumes", F(("v", F(("driver", "nfs"))))), allow: EveryGrant));
        Assert.Equal(["n:network_driver"], Codes(With("networks", F(("n", F(("driver", "macvlan"))))), allow: EveryGrant));
        Assert.Empty(Codes(F(("services", F()), ("volumes", F(("data", F(("name", "web_data"))))), ("networks", F(("proxy", F(("name", "proxy"), ("external", true)))))), reserved: reserved));
        var named = (string n) => new Dictionary<string, object?> { ["services"] = F(("a", F(("image", "x:1"), ("container_name", n)))) };
        Assert.Equal(["a:container_name"], Codes(named("julos"), allow: [new("container_name", "julos")], reserved: reserved));   // a reserved name: no exception, and no grant to ask for
        Assert.Null(Check(named("julos"), reserved: reserved).Refusals.Single().Needs);
        Assert.Equal(["a:container_name"], Codes(named("mine"), reserved: reserved));
        Assert.Equal(new StackException("container_name", "mine", Image: "x"), Check(named("mine"), reserved: reserved).Refusals.Single().Needs);   // grantable (decision 80)
        Assert.Equal(["a:container_name"], Codes(named("mine"), allow: EveryGrant, reserved: reserved));                   // only the grant of that very name covers it
        Assert.Empty(Codes(named("mine"), allow: [new("container_name", "mine")], reserved: reserved));
    }

    [Fact]
    public void The_shared_proxy_network_is_joined_even_when_its_name_is_protected_but_a_network_of_a_protected_name_that_is_made_is_not()
    {
        string[] reserved = ["proxy", "julos"];
        var joinProxy = new Dictionary<string, object?> { ["services"] = F(("a", F(("image", "x:1"), ("networks", F(("proxy", null)))))), ["networks"] = F(("proxy", F(("name", "proxy"), ("external", true)))) };
        Assert.Empty(Codes(joinProxy, reserved: reserved));
        Assert.Equal(["proxy:network_of_reserved"], Codes(new Dictionary<string, object?> { ["services"] = F(), ["networks"] = F(("proxy", F(("name", "proxy")))) }, reserved: reserved));
        Assert.Equal(["x:external_not_allowed", "x:network_of_reserved"], Codes(new Dictionary<string, object?> { ["services"] = F(), ["networks"] = F(("x", F(("name", "julos_default"), ("external", true)))) }, reserved: reserved, allow: EveryGrant));
    }

    [Fact]
    public void The_default_network_as_compose_renders_it_is_the_stacks_own_and_every_other_use_of_the_word_is_refused()
    {
        // seen with Compose 5.8 (`config --format json --no-env-resolution`): every stack has `networks.default.name = <project>_default`; a check that refused it refused every stack
        Dictionary<string, object?> Rendered(object defaultItem, string name = "web") => new()
        {
            ["name"] = name,
            ["services"] = F(("app", F(("image", "x:1"), ("networks", F(("default", null), ("proxy", null)))))),
            ["networks"] = F(("default", defaultItem), ("proxy", F(("name", "proxy"), ("external", true)))),
        };
        Assert.Empty(Codes(Rendered(F(("name", "web_default"), ("ipam", F())))));
        foreach (var item in new[] { F(("name", "web_default"), ("external", true)), F(("name", "host")), F(("name", "other_default")), F(("name", "web_default"), ("driver", "host")) })
            Assert.NotEmpty(Codes(Rendered(item), external: ["proxy", "web_default"]));
        Assert.NotEmpty(Codes(Rendered(F(("name", "web_default")), "other")));
    }

    [Fact]
    public void The_network_of_the_shared_database_is_external_only_when_the_context_names_it_and_nothing_else_comes_with_it()
    {
        Dictionary<string, object?> Net(string name, bool external) => new() { ["services"] = F(), ["networks"] = F((name, F(("name", name), ("external", external)))) };
        string[] Run(object config, string? shared) => [.. ComposeCheck.Run(JsonSerializer.Serialize(config), ComposeContext.For("web", [], null, null, shared)).Refusals.Select(f => f.Code)];
        Assert.Equal(["db-apps:external_not_allowed"], Run(Net("db-apps", true), null));
        Assert.Empty(Run(Net("db-apps", true), "db-apps"));
        Assert.Empty(Run(Net("proxy", true), "db-apps"));                                      // the default stays
        Assert.Equal(["other:external_not_allowed"], Run(Net("other", true), "db-apps"));      // only the one name
        Assert.Equal(["db-apps:external_not_allowed"], Run(Net("db-apps", true), ""));         // empty: no allowance
        Assert.Empty(Run(Net("db-apps", false), null));                                          // a network made by the file is governed by the old rules: free of the allowance ...
        Assert.Equal(["db-apps:network_shared_name"], Run(Net("db-apps", false), "db-apps"));    // ... and, like "proxy", refused as a made network once the name is a shared one
    }

    [Fact]
    public void An_external_network_or_volume_needs_a_place_in_the_list_and_the_special_networks_are_never_ours()
    {
        Dictionary<string, object?> Ext(Dictionary<string, object?>? more = null) => new() { ["services"] = F(), ["networks"] = F(("n", F(("name", "n"), ("external", true)).Concat(more ?? []).ToDictionary(p => p.Key, p => p.Value))) };
        Assert.Equal(["n:external_not_allowed"], Codes(Ext(), allow: EveryGrant));
        Assert.Empty(Codes(Ext(), external: ["n"]));
        Assert.Equal(["v:external_not_allowed"], Codes(F(("services", F()), ("volumes", F(("v", F(("name", "v"), ("external", true)))))), allow: EveryGrant));
        foreach (var name in new[] { "host", "none", "bridge", "default" })
        {
            Assert.Equal(["n:network_name"], Codes(F(("services", F()), ("networks", F(("n", F(("name", name)))))), allow: EveryGrant, external: [name]));
            Assert.Equal([name + ":network_name"], Codes(F(("services", F()), ("networks", F((name, F(("name", "mine")))))), allow: EveryGrant));
        }
        foreach (var (field, value) in new (string, object)[] { ("aliases", new[] { "julos" }), ("ipv4_address", "10.0.0.5"), ("ipv6_address", "fd00::5"), ("link_local_ips", new[] { "169.254.0.1" }) })
        {
            var cfg = new Dictionary<string, object?> { ["services"] = F(("web", F(("image", "x:1"), ("networks", F(("n", F((field, value)))))))), ["networks"] = F(("n", F(("name", "n"), ("external", true)))) };
            Assert.Equal(["web:external_network_attach"], Codes(cfg, allow: EveryGrant, external: ["n"]));
        }
        Assert.Empty(Codes(new Dictionary<string, object?> { ["services"] = F(("web", F(("image", "x:1"), ("networks", F(("n", null)))))), ["networks"] = F(("n", F(("name", "n"), ("external", true)))) }, external: ["n"]));
        Assert.Empty(Codes(new Dictionary<string, object?> { ["services"] = F(("web", F(("image", "x:1"), ("networks", F(("own", F(("aliases", new[] { "web" })))))))), ["networks"] = F(("own", F())) }));    // an alias on a network of the stack itself is fine
    }

    private static Dictionary<string, object?> Joins(string network, object? attach = null) => new()
    {
        ["services"] = F(("web", F(("image", "x:1"), ("networks", F((network, attach)))))),
        ["networks"] = F((network, F(("name", network), ("external", true)))),
    };

    [Fact]
    public void Joining_a_named_external_network_is_granted_by_exactly_its_name_and_nothing_else_lets_it_through()
    {
        // the network of a core stack: refused as two findings, both ask for the same one grant (decision 118)
        var reserved = new[] { "caddy" };
        var refused = Check(Joins("caddy_lan"), reserved: reserved);
        Assert.Equal(["caddy_lan:external_not_allowed", "caddy_lan:network_of_reserved"], refused.Refusals.Select(f => f.Code));
        Assert.All(refused.Refusals, f => Assert.Equal(new StackException("network", "caddy_lan", Image: "x"), f.Needs));
        Assert.Equal("caddy", ComposeCheck.ReservedOwner("caddy_lan", new HashSet<string>(reserved)));
        // the grant lets exactly that network through and lists it as allowed
        var granted = Check(Joins("caddy_lan"), reserved: reserved, allow: [new("network", "caddy_lan")]);
        Assert.True(granted.Ok);
        Assert.Equal(["caddy_lan:external_not_allowed", "caddy_lan:network_of_reserved"], granted.Allowed.Select(f => f.Code));
        // another network, or the grant of another kind, does not
        Assert.Equal(["caddy_other:external_not_allowed", "caddy_other:network_of_reserved"], Codes(Joins("caddy_other"), reserved: reserved, allow: [new("network", "caddy_lan")]));
        Assert.Equal(["caddy_lan:external_not_allowed", "caddy_lan:network_of_reserved"], Codes(Joins("caddy_lan"), reserved: reserved, allow: [.. EveryGrant, new("container_name", "caddy_lan")]));
        // an external network of no core stack needs the grant too (it is not on the list)
        Assert.Equal(["lan:external_not_allowed"], Codes(Joins("lan")));
        Assert.Empty(Codes(Joins("lan"), allow: [new("network", "lan")]));
    }

    [Fact]
    public void An_alias_or_an_address_on_a_granted_network_the_special_networks_and_the_docker_apps_own_stay_refused()
    {
        var all = new StackException[] { new("network", "lan"), new("network", "host"), new("network", "none"), new("network", "bridge"), new("network", "default"), new("network", "docker-app"), new("network", "docker-app_default"), new("network", "docker-app-db") };
        foreach (var (field, value) in new (string, object)[] { ("aliases", new[] { "julos" }), ("ipv4_address", "10.0.0.5"), ("ipv6_address", "fd00::5"), ("link_local_ips", new[] { "169.254.0.1" }) })
            Assert.Equal(["web:external_network_attach"], Codes(Joins("lan", F((field, value))), allow: all));
        foreach (var name in new[] { "host", "none", "bridge", "default" })
        {
            Assert.Contains(Codes(Joins(name), allow: all), c => c.EndsWith(":network_name"));
            Assert.All(Check(Joins(name), allow: all).Refusals, f => Assert.Null(f.Needs));
        }
        foreach (var own in new[] { "docker-app", "docker-app_default", "docker-app-db" })
        {
            var result = Check(Joins(own), reserved: ["docker-app"], allow: all);
            Assert.False(result.Ok, own);
            Assert.All(result.Refusals, f => Assert.Null(f.Needs));                      // nothing to ask for: no exception exists
            Assert.False(ComposeCheck.NetworkGrantable(own));
        }
        Assert.True(ComposeCheck.NetworkGrantable("caddy_lan"));
        Assert.False(ComposeCheck.NetworkGrantable("default"));
    }

    [Fact]
    public void A_network_exception_checks_itself_like_the_others()
    {
        Assert.Null(new NewException("web", "network", "caddy_lan", "", false, false, "").Check());
        Assert.NotNull(new NewException("web", "network", "host", "", false, false, "").Check());
        Assert.NotNull(new NewException("web", "network", "docker-app_default", "", false, false, "").Check());
        Assert.NotNull(new NewException("web", "network", "a b", "", false, false, "").Check());
        Assert.NotNull(new NewException("web", "network", "lan", "", true, false, "").Check());                // read only belongs to a folder
        Assert.Equal(new StackException("network", "lan"), new NewException("web", "network", "lan", "", false, false, "").Grant());
    }

    [Fact]
    public void Published_ports_below_1024_and_the_reserved_ones_are_refused_and_a_port_on_every_interface_is_a_warning()
    {
        Assert.Empty(Codes(Port(8080)));
        Assert.Empty(Codes(Port(8080, "127.0.0.1")));
        Assert.Equal(["web:port_reserved"], Codes(Port(80)));
        Assert.Equal(["web:port_low"], Codes(Port(81)));
        Assert.Equal(["web:port_reserved"], Codes(Port(5432)));
        Assert.Equal(["web:port_reserved"], Codes(Port("8100-8110")));                                      // 8104 lies inside the range
        Assert.Empty(Codes(Port(81), allow: [new("port", "81")]));
        Assert.Equal(["web:port_reserved"], Codes(Port(80), allow: [new("port", "81")]));                   // an exception is for that port only
        Assert.Equal(["web:port_reserved"], Codes(Port(80), allow: [new("port", "8080")]));
        Assert.Equal(["web:host_ip"], Codes(Port(9000, "10.0.0.5")));
        Assert.Equal(["web:host_ip"], Codes(Port(9000, "10.0.0.5"), allow: [new("port", "9000")]));                  // no exception for an address of the machine
        Assert.Equal(["web:port_reserved"], Codes(Port(9000), ports: [9000]));
        Assert.Equal(["web:port_unreadable"], Codes(Port("${PORT}")));
        Assert.Empty(Codes(Svc(F(("ports", new[] { F(("target", 80), ("protocol", "tcp")) })))));              // no published port: nothing on the host
        Assert.Equal(["web:port_all_interfaces"], Check(Port(9000)).Warnings.Select(w => w.Code));
        Assert.Equal(["web:port_all_interfaces"], Check(Port(9000, "0.0.0.0")).Warnings.Select(w => w.Code));
        Assert.Empty(Check(Port(9000, "127.0.0.1")).Warnings);
    }

    [Fact]
    public void Labels_cannot_spoof_compose_or_the_app_and_the_file_level_labels_too()
    {
        foreach (var key in new[] { "com.docker.compose.project", "io.julos.kind", "com.docker.x" })
            Assert.Equal(["web:label_reserved"], Codes(Svc(F(("labels", F((key, "x"))))), allow: EveryGrant));
        Assert.Equal(["v:label_reserved"], Codes(F(("services", F()), ("volumes", F(("v", F(("labels", F(("io.julos.kind", "x"))))))))));
        Assert.Empty(Codes(Svc(F(("labels", F(("traefik.enable", "true")))))));
    }

    [Fact]
    public void Deploy_may_hold_cpu_and_memory_and_a_restart_policy_and_nothing_else_and_odd_numbers_are_refused()
    {
        var ok = F(("resources", F(("limits", F(("cpus", "1"), ("memory", 1000))), ("reservations", F(("cpus", "0.5"), ("memory", 500))))), ("restart_policy", F(("condition", "any"))));
        Assert.Empty(Codes(Svc(F(("deploy", ok)))));
        Assert.Equal(["web:key_deploy_reservations_devices"], Codes(Svc(F(("deploy", F(("resources", F(("reservations", F(("devices", new[] { F(("driver", "nvidia")) })))))))))));
        Assert.Equal(["web:key_deploy_limits_pids"], Codes(Svc(F(("deploy", F(("resources", F(("limits", F(("pids", 5)))))))))));
        Assert.Equal(["web:key_deploy_resources_other"], Codes(Svc(F(("deploy", F(("resources", F(("other", F())))))))));
        Assert.Equal(["web:key_deploy_replicas"], Codes(Svc(F(("deploy", F(("replicas", 50)))))));
        Assert.Equal(["web:oom_score_adj"], Codes(Svc(F(("oom_score_adj", -500)))));
        Assert.Empty(Codes(Svc(F(("oom_score_adj", 500)))));
        foreach (var bad in new[] { 0, -1 }) Assert.Equal(["web:pids_limit"], Codes(Svc(F(("pids_limit", bad)))));
        Assert.Empty(Codes(Svc(F(("pids_limit", 100)))));
    }

    [Fact]
    public void The_reserved_names_leave_out_the_stack_itself_and_always_hold_the_core_and_the_docker_app()
    {
        Assert.Equal(["arr", "caddy", "docker-app", "julos", "proxy"], ComposeContext.For("web", ["julos", "proxy"]).Reserved.Order());
        Assert.Equal(["arr", "caddy", "julos", "proxy"], ComposeContext.For("docker-app", ["julos", "proxy"]).Reserved.Order());
    }

    [Fact]
    public void The_source_is_read_for_what_the_rendering_could_hide()
    {
        string Words(string text) => string.Join(",", ComposeCheck.Source(text).Select(f => f.Rule));
        Assert.Equal("source:build,source:env_file", Words("services:\n  web:\n    image: x:1\n    env_file:\n      - a.env\n    build: .\n"));
        Assert.Equal("source:extends", Words("services: {web: {image: x:1, labels: {a: b}}}  # extends: later\n"));                                  // in a comment too
        Assert.Equal("source:include,source:volumes_from", Words("services: {web: {image: x:1, command: [\"sh\", \"-c\", \"include volumes_from\"]}}\n"));
        Assert.Equal("", Words("services: {web: {image: x:1, environment: {BUILD_ID: 1, rebuild: 2}}}\n"));                                      // a longer word is not the word
        Assert.Equal("", Words("services: {web: {image: \"x:${TAG}\"}}\n"));                                                                       // a variable is how the .env file is used
    }

    [Theory]
    [InlineData("services:\n  web:\n    image: x:1\n    \"\\x65xtends\": base\n", "source:extends,source:quoted_key")]                // a key written with an escape is read as the key it means
    [InlineData("services:\n  web:\n    image: x:1\n    \"\\u0069nclude\": a.yml\n", "source:include,source:quoted_key")]
    [InlineData("services:\n  web:\n    image: x:1\n    \"\\U00000062uild\": .\n", "source:build,source:quoted_key")]
    [InlineData("services:\n  web:\n    image: x:1\n    \"extends\": base\n", "source:extends")]
    [InlineData("services:\n  web:\n    image: x:1\n    'extends': base\n", "source:extends")]
    [InlineData("services:\n  web:\n    image: x:1\n    \"ext\\\nends\": base\n", "source:extends,source:quoted_key")]                  // a folded line
    [InlineData("services:\n  web:\n    image: x:1\n    \"ext\n      ends\": base\n", "source:quoted_key")]
    [InlineData("services:\n  web: {image: x:1, \"\\x65xtends\": base}\n", "source:extends,source:quoted_key")]                           // in a flow mapping
    [InlineData("services:\n  web:\n    image: x:1\n    <<: *base\n", "source:key_form")]                                            // a merge key
    [InlineData("services:\n  web:\n    image: x:1\n    *k : base\n", "source:key_form")]                                            // an alias as a key
    [InlineData("services:\n  web:\n    image: x:1\n    !!str foo: base\n", "source:key_form")]                                       // a tag on a key
    [InlineData("services:\n  web:\n    image: x:1\n    !!str \"\\x65xtends\": base\n", "source:extends,source:quoted_key")]
    [InlineData("services:\n  web:\n    image: x:1\n    command: a \"b\n    \"\\x65xtends\": base\n", "source:extends,source:quoted_key")]  // a stray quote in a plain value does not open a scalar
    public void A_key_is_read_as_YAML_means_it_before_the_words_are_checked(string text, string expected) =>
        Assert.Equal(expected, string.Join(",", ComposeCheck.Source(text).Select(f => f.Rule)));

    [Fact]
    public void Plain_files_and_quoted_values_with_escapes_pass_the_source_look()
    {
        string Words(string text) => string.Join(",", ComposeCheck.Source(text).Select(f => f.Rule));
        Assert.Equal("", Words("services:\n  web:\n    image: \"x:1\"\n    command: [\"sh\", \"-c\", \"echo a\\tb\"]\n    environment:\n      A: 'it''s'\n      \"B\": \"c\"\n    labels: {\"a.b\": c}\n"));
        Assert.Equal("", Words("services:\n  web:\n    image: x:1\n    command: |\n      echo \"it's\n      'x\n    restart: always # \"quoted\" comment\n"));
        Assert.Equal("", Words("x-a: &a {restart: always}\nservices:\n  web: {image: \"x:1\", environment: {\"K\": \"v\"}}\n"));          // an anchor on a mapping is no key
    }

    [Fact]
    public void Secrets_and_configs_from_a_file_of_the_host_are_refused()
    {
        Assert.Equal(["k:secrets_from_host"], Codes(F(("services", F()), ("secrets", F(("k", F(("file", "/etc/shadow"))))))));
        Assert.Equal(["k:configs_from_host"], Codes(F(("services", F()), ("configs", F(("k", F(("environment", "HOME"))))))));
    }

    [Fact]
    public void Warnings_do_not_refuse_a_file_unpinned_images_and_secrets_written_into_the_file_are_named()
    {
        var env = F(("DB_PASSWORD", "x"), ("DB_PASSWORD_FILE", "/run/s"), ("API_TOKEN", "${API_TOKEN}"), ("MODE", "a"), ("KEY_ONLY", null));
        var result = Check(new Dictionary<string, object?> { ["services"] = F(("web", F(("image", "x:latest"), ("environment", env))), ("db", F(("image", "postgres"), ("environment", new[] { "DB_SECRET=hunter2", "OTHER=1", "SECRET_REF=$X" })))) });
        Assert.True(result.Ok);
        Assert.Equal(["db:DB_SECRET:secret_env", "db:image_unpinned", "web:DB_PASSWORD:secret_env", "web:image_unpinned"], result.Warnings.Select(w => w.Code));
        Assert.Empty(Check(Svc(F(("image", "ghcr.io/o/x@sha256:" + new string('a', 64))))).Warnings);
    }

    [Fact]
    public void Pinned_images_and_databases()
    {
        Assert.False(ComposeCheck.Pinned("x"));
        Assert.False(ComposeCheck.Pinned("x:latest"));
        Assert.False(ComposeCheck.Pinned("localhost:5000/x"));
        Assert.True(ComposeCheck.Pinned("ghcr.io/o/x:1.2.3"));
        Assert.True(ComposeCheck.Pinned("x@sha256:" + new string('a', 64)));
        Assert.True(ComposeCheck.HasDatabase(["postgres:18"]));
        Assert.False(ComposeCheck.HasDatabase(["alpine:3"]));
        Assert.Equal("ghcr.io/o/web:2", ComposeCheck.Images("{\"services\":{\"web\":{\"image\":\"ghcr.io/o/web:2\"},\"job\":{}}}")["web"]);
    }

    private static Dictionary<string, object?> Top(string section, string key, object item) => F(("services", F()), (section, F((key, item))));

    private static Dictionary<string, object?> Bind(string source, string target = "/x") => F(("type", "bind"), ("source", source), ("target", target));

    [Fact]
    public void A_variable_left_in_a_value_the_rules_read_as_text_is_refused_even_under_a_grant()   // GUARD-1, GUARD-6, GUARD-9
    {
        var below = new StackException("bind_mount", "/srv/app", "/x", Below: true);
        Assert.Equal(["web:variable_left"], Codes(Svc(F(("volumes", new[] { Bind("/srv/app/${P}") }))), allow: [below]));
        Assert.Contains("web:variable_left", Codes(Svc(F(("volumes", new[] { Bind("${P}") }))), allow: EveryGrant));
        Assert.Contains("web:variable_left", Codes(Svc(F(("volumes", new[] { F(("type", "volume"), ("source", "${SRC}"), ("target", "/d")) })))));
        Assert.Contains("web:variable_left", Codes(Svc(F(("devices", new[] { "${D}:/dev/x" }))), allow: EveryGrant));
        Assert.Contains("web:variable_left", Codes(Svc(F(("user", "${U}")))));
        Assert.Contains("web:variable_left", Codes(Svc(F(("container_name", "a${N}"))), allow: EveryGrant));
        Assert.Contains("web:variable_left", Codes(Svc(F(("network_mode", "${M}")))));
        Assert.Contains("k:variable_left", Codes(Top("networks", "k", F(("name", "n-${N}")))));
        Assert.Contains("k:variable_left", Codes(Top("volumes", "k", F(("name", "${V}")))));
        Assert.Empty(Codes(Svc(F(("image", "x:${TAG}"), ("environment", F(("A", "${A}")))))));                                  // the other uses of a variable stay
    }

    [Fact]
    public void A_service_named_like_a_container_on_a_shared_network_is_refused()   // GUARD-2
    {
        object Config(string service, string network = "proxy") => F(("services", F((service, F(("image", "x:1"), ("networks", F((network, null))))))), ("networks", F((network, F(("external", true))))));
        Assert.Equal(["school-notes-web-1:service_name_shared"], Codes(Config("school-notes-web-1"), stack: "x"));
        Assert.Equal(["caddy:service_name_shared"], Codes(Config("caddy"), stack: "x", reserved: ["caddy"]));
        Assert.Empty(Codes(Config("x-web"), stack: "x"));
        Assert.Empty(Codes(Config("x-web-1"), stack: "x"));
        Assert.Empty(Codes(Svc(F(("networks", F(("default", null))))), stack: "x"));
    }

    [Fact]
    public void A_network_that_takes_the_name_of_a_shared_one_is_refused()   // GUARD-3
    {
        var web = F(("image", "x:1"), ("networks", F(("proxy", F(("aliases", new[] { "school-notes-web-1" }))))));
        var config = F(("services", F(("web", web))), ("networks", F(("proxy", F(("name", "proxy"))))));
        var codes = Codes(config);
        Assert.Contains("proxy:network_shared_name", codes);
        Assert.Contains("web:external_network_attach", codes);
    }

    [Fact]
    public void A_folder_that_holds_the_socket_is_the_sockets_refusal_and_no_grant_allows_it()   // GUARD-5
    {
        foreach (var folder in new[] { "/run", "/var/run", "/var", "/", "/var/run/../run/" })
            Assert.Equal(["web:docker_socket"], Codes(Svc(F(("volumes", new[] { Bind(folder) }))), allow: [.. EveryGrant, new("bind_mount", folder, "/x")]));
        Assert.Equal(["web:bind_mount"], Codes(Svc(F(("volumes", new[] { Bind("/var/lib") })))));
    }

    [Fact]
    public void The_docker_apps_own_stack_holds_exactly_the_socket_and_no_other_path_of_that_name()   // GUARD-8
    {
        Assert.Empty(Codes(Svc(F(("user", "1000"), ("volumes", new[] { Bind("/run/docker.sock") }))), stack: "docker-app"));
        Assert.Equal(["web:docker_socket"], Codes(Svc(F(("volumes", new[] { Bind("/srv/x/evil-docker.sock") }))), stack: "docker-app"));
        Assert.Equal(["web:docker_socket"], Codes(Svc(F(("volumes", new[] { Bind("/var/run") }))), stack: "docker-app"));
    }

    [Theory]
    [InlineData("00")]
    [InlineData("0:0")]
    [InlineData("+0")]
    [InlineData("root:root")]
    public void Every_way_to_write_root_is_root_with_a_bind(string user) =>   // GUARD-6
        Assert.Contains("web:root_with_bind", Codes(Svc(F(("user", user), ("volumes", new[] { Bind("/srv/x") })))));

    [Fact]
    public void Every_rule_has_a_text_in_both_languages()
    {
        var all = new[] { "label_reserved", "privileged", "pid_host", "ipc_host", "uts_host", "userns_mode_host", "cgroup_host", "network_mode_container", "network_mode_host", "network_mode_other", "container_name", "cap_add", "devices",
            "device_cgroup_rules", "sysctls", "cgroup_parent", "security_opt", "oom_score_adj", "pids_limit", "external_network_attach", "port_form", "host_ip", "port_low", "port_reserved", "port_unreadable", "volume_type", "docker_socket",
            "bind_mount", "root_with_bind", "variable_left", "service_name_shared", "network_shared_name", "volume_driver", "volume_of_reserved", "external_not_allowed", "network_driver", "network_name", "network_of_reserved", "secrets_from_host", "configs_from_host", "build", "volumes_from", "env_file",
            "port_all_interfaces", "image_unpinned", "secret_env", "source:build", "source:env_file", "source:include", "source:extends", "source:volumes_from", "source:quoted_key", "source:key_form", "key_x", "key_deploy_x", "top_x", "volume_x", "network_x" };
        foreach (var language in new[] { "de", "en" })
        {
            var keys = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "DockerApp", "Texts", language + ".txt")).Where(l => l.Contains('=')).Select(l => l.Split('=')[0].Trim()).ToHashSet();
            foreach (var rule in all) Assert.True(keys.Contains("compose." + ComposeCheck.FamilyOf(rule)), language + ": compose." + ComposeCheck.FamilyOf(rule));
        }
    }
}
