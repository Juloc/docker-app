using System.Text.Json;
using DockerApp.Drift;

namespace DockerApp.Tests;

/// <summary>
/// Every word the inspect of a container can come to is known to both sides (decision 249): the same setting written into a Compose file (as Compose renders it) and read from the engine gives the very same item. A word no Compose key can say stands in
/// <see cref="NoKey"/> with its reason. (The same against a real engine: <see cref="TraitsRealDockerTests"/>.)
/// </summary>
public class TraitsWordsTests
{
    // word, the engine's HostConfig, the engine's Config, the service as Compose renders it
    private static readonly (string Word, string Host, string Config, string Service)[] Same =
    [
        ("cap_add", "\"CapAdd\":[\"CAP_NET_ADMIN\"]", "", "\"cap_add\":[\"NET_ADMIN\"]"),
        ("cap_drop", "\"CapDrop\":[\"ALL\"]", "", "\"cap_drop\":[\"ALL\"]"),
        ("security_opt", "\"SecurityOpt\":[\"no-new-privileges:true\",\"apparmor=unconfined\",\"seccomp={\\\"defaultAction\\\":\\\"SCMP_ACT_ALLOW\\\"}\"]", "", "\"security_opt\":[\"no-new-privileges:true\",\"apparmor:unconfined\",\"seccomp:./p.json\"]"),
        ("privileged", "\"Privileged\":true,\"SecurityOpt\":[\"label=disable\"]", "", "\"privileged\":true"),
        ("group_add", "\"GroupAdd\":[\"999\"]", "", "\"group_add\":[\"999\"]"),
        ("read_only", "\"ReadonlyRootfs\":true", "", "\"read_only\":true"),
        ("dns", "\"Dns\":[\"192.0.2.53\"]", "", "\"dns\":[\"192.0.2.53\"]"),
        ("dns_opt", "\"DnsOptions\":[\"ndots:2\"]", "", "\"dns_opt\":[\"ndots:2\"]"),
        ("dns_search", "\"DnsSearch\":[\"example.com\"]", "", "\"dns_search\":[\"example.com\"]"),
        ("extra_hosts", "\"ExtraHosts\":[\"example.com:192.0.2.1\"]", "", "\"extra_hosts\":[\"example.com=192.0.2.1\"]"),
        ("extra_hosts", "\"ExtraHosts\":[\"example.com:192.0.2.1\"]", "", "\"extra_hosts\":{\"example.com\":[\"192.0.2.1\"]}"),
        ("ipc", "\"IpcMode\":\"container:abc\"", "", "\"ipc\":\"service:other\""),
        ("pid", "\"PidMode\":\"host\",\"SecurityOpt\":[\"label=disable\"]", "", "\"pid\":\"host\""),
        ("uts", "\"UTSMode\":\"host\"", "", "\"uts\":\"host\""),
        ("userns_mode", "\"UsernsMode\":\"host\"", "", "\"userns_mode\":\"host\""),
        ("cgroup_parent", "\"CgroupParent\":\"x.slice\"", "", "\"cgroup_parent\":\"x.slice\""),
        ("runtime", "\"Runtime\":\"other\"", "", "\"runtime\":\"other\""),
        ("isolation", "\"Isolation\":\"hyperv\"", "", "\"isolation\":\"hyperv\""),
        ("shm_size", "\"ShmSize\":134217728", "", "\"shm_size\":\"134217728\""),
        ("mem_limit", "\"Memory\":67108864,\"MemorySwap\":134217728", "", "\"mem_limit\":\"67108864\""),
        ("mem_limit", "\"Memory\":67108864,\"MemorySwap\":134217728", "", "\"deploy\":{\"resources\":{\"limits\":{\"memory\":\"67108864\"}}}"),
        ("mem_limit", "\"Memory\":67108864,\"MemorySwap\":134217728", "", "\"mem_limit\":\"67108864\",\"memswap_limit\":\"134217728\""),
        ("memswap_limit", "\"Memory\":67108864,\"MemorySwap\":100663296", "", "\"mem_limit\":\"67108864\",\"memswap_limit\":\"100663296\""),
        ("mem_reservation", "\"MemoryReservation\":16777216", "", "\"mem_reservation\":\"16777216\""),
        ("mem_reservation", "\"MemoryReservation\":16777216", "", "\"deploy\":{\"resources\":{\"reservations\":{\"memory\":\"16777216\"}}}"),
        ("mem_swappiness", "\"MemorySwappiness\":10", "", "\"mem_swappiness\":\"10\""),
        ("cpus", "\"NanoCpus\":290000000", "", "\"cpus\":0.29"),
        ("cpus", "\"NanoCpus\":250000000", "", "\"deploy\":{\"resources\":{\"limits\":{\"cpus\":\"0.25\"}}}"),
        ("cpu_shares", "\"CpuShares\":512", "", "\"cpu_shares\":512"),
        ("cpu_quota", "\"CpuQuota\":50000", "", "\"cpu_quota\":50000"),
        ("cpu_period", "\"CpuPeriod\":100000", "", "\"cpu_period\":100000"),
        ("cpu_rt_period", "\"CpuRealtimePeriod\":1000000", "", "\"cpu_rt_period\":1000000"),
        ("cpu_rt_runtime", "\"CpuRealtimeRuntime\":950000", "", "\"cpu_rt_runtime\":950000"),
        ("cpuset", "\"CpusetCpus\":\"0\"", "", "\"cpuset\":\"0\""),
        ("cpu_count", "\"CpuCount\":2", "", "\"cpu_count\":2"),
        ("cpu_percent", "\"CpuPercent\":50", "", "\"cpu_percent\":50"),
        ("pids_limit", "\"PidsLimit\":200", "", "\"pids_limit\":200"),
        ("pids_limit", "\"PidsLimit\":100", "", "\"deploy\":{\"resources\":{\"limits\":{\"pids\":100}}}"),
        ("oom_kill_disable", "\"OomKillDisable\":true", "", "\"oom_kill_disable\":true"),
        ("oom_score_adj", "\"OomScoreAdj\":100", "", "\"oom_score_adj\":100"),
        ("init", "\"Init\":true", "", "\"init\":true"),
        ("sysctls", "\"Sysctls\":{\"net.core.somaxconn\":\"1024\"}", "", "\"sysctls\":{\"net.core.somaxconn\":\"1024\"}"),
        ("storage_opt", "\"StorageOpt\":{\"size\":\"1G\"}", "", "\"storage_opt\":{\"size\":\"1G\"}"),
        ("annotations", "\"Annotations\":{\"a\":\"b\"}", "", "\"annotations\":{\"a\":\"b\"}"),
        ("device_cgroup_rules", "\"DeviceCgroupRules\":[\"c 1:3 mr\"]", "", "\"device_cgroup_rules\":[\"c 1:3 mr\"]"),
        ("blkio_config", "\"BlkioWeight\":300", "", "\"blkio_config\":{\"weight\":300}"),
        ("devices", "\"Devices\":[{\"PathOnHost\":\"/dev/null\",\"PathInContainer\":\"/dev/x\",\"CgroupPermissions\":\"rw\"}]", "", "\"devices\":[{\"source\":\"/dev/null\",\"target\":\"/dev/x\",\"permissions\":\"rw\"}]"),
        ("devices", "\"Devices\":[{\"PathOnHost\":\"/dev/null\",\"PathInContainer\":\"/dev/null\",\"CgroupPermissions\":\"rwm\"}]", "", "\"devices\":[\"/dev/null:/dev/null\"]"),
        ("gpus", "\"DeviceRequests\":[{\"Count\":-1}]", "", "\"gpus\":[{\"count\":-1}]"),
        ("gpus", "\"DeviceRequests\":[{\"Driver\":\"cdi\"}]", "", "\"devices\":[{\"source\":\"vendor.example.com/dev=all\",\"target\":\"vendor.example.com/dev=all\"}]"),
        ("tmpfs", "\"Tmpfs\":{\"/run\":\"\",\"/tmp\":\"size=1m,mode=1777\"}", "", "\"tmpfs\":[\"/run\",\"/tmp:size=1m,mode=1777\"]"),
        ("ulimits", "\"Ulimits\":[{\"Name\":\"nofile\",\"Soft\":1024,\"Hard\":2048},{\"Name\":\"nproc\",\"Soft\":512,\"Hard\":512}]", "", "\"ulimits\":{\"nofile\":{\"soft\":1024,\"hard\":2048},\"nproc\":512}"),
        ("restart", "\"RestartPolicy\":{\"Name\":\"on-failure\",\"MaximumRetryCount\":3}", "", "\"restart\":\"on-failure:3\""),
        ("restart", "\"RestartPolicy\":{\"Name\":\"on-failure\",\"MaximumRetryCount\":2}", "", "\"restart\":\"always\",\"deploy\":{\"restart_policy\":{\"condition\":\"on-failure\",\"max_attempts\":2}}"),
        ("logging", "\"LogConfig\":{\"Type\":\"json-file\",\"Config\":{\"max-size\":\"1m\"}}", "", "\"logging\":{\"driver\":\"json-file\",\"options\":{\"max-size\":\"1m\"}}"),
        ("volume_options", "\"Mounts\":[{\"Type\":\"bind\",\"Target\":\"/mnt\",\"BindOptions\":{\"Propagation\":\"rslave\"}}]", "", "\"volumes\":[{\"type\":\"bind\",\"source\":\"/mnt\",\"target\":\"/mnt\",\"bind\":{\"create_host_path\":true,\"propagation\":\"rslave\"}}]"),
        ("volume_options", "\"Binds\":[\"/mnt:/mnt:rw,rslave\"]", "", "\"volumes\":[{\"type\":\"bind\",\"source\":\"/mnt\",\"target\":\"/mnt\",\"bind\":{\"propagation\":\"rslave\"}}]"),
        ("volume_options", "\"Binds\":[\"data:/data:ro,nocopy\"]", "", "\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\",\"read_only\":true,\"volume\":{\"nocopy\":true}}]"),
        ("volume_options", "\"Mounts\":[{\"Type\":\"volume\",\"Target\":\"/data\",\"VolumeOptions\":{\"NoCopy\":true}}]", "", "\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\",\"volume\":{\"nocopy\":true}}]"),
        ("volume_options", "\"Mounts\":[{\"Type\":\"tmpfs\",\"Target\":\"/cache\",\"TmpfsOptions\":{\"SizeBytes\":1048576}}]", "", "\"volumes\":[{\"type\":\"tmpfs\",\"target\":\"/cache\",\"tmpfs\":{\"size\":\"1048576\"}}]"),
        ("command", "", "\"Cmd\":[\"sleep\",\"3600\"]", "\"command\":[\"sleep\",\"3600\"]"),
        ("entrypoint", "", "\"Entrypoint\":[\"/start\"]", "\"entrypoint\":[\"/start\"]"),
        ("healthcheck", "", "\"Healthcheck\":{\"Test\":[\"CMD-SHELL\",\"true\"],\"Interval\":90000000000,\"Timeout\":5000000000,\"StartPeriod\":1000000000,\"StartInterval\":500000000,\"Retries\":3}",
            "\"healthcheck\":{\"test\":[\"CMD-SHELL\",\"true\"],\"interval\":\"1m30s\",\"timeout\":\"5s\",\"start_period\":\"1s\",\"start_interval\":\"500ms\",\"retries\":3}"),
        ("healthcheck", "", "\"Healthcheck\":{\"Test\":[\"NONE\"]}", "\"healthcheck\":{\"disable\":true}"),
        ("hostname", "", "\"Hostname\":\"named\"", "\"hostname\":\"named\""),
        ("user", "", "\"User\":\"1000:1000\"", "\"user\":\"1000:1000\""),
        ("working_dir", "", "\"WorkingDir\":\"/srv\"", "\"working_dir\":\"/srv\""),
        ("stop_signal", "", "\"StopSignal\":\"SIGINT\"", "\"stop_signal\":\"SIGINT\""),
        ("stop_grace_period", "", "\"StopTimeout\":90", "\"stop_grace_period\":\"1m30s\""),
        ("domainname", "", "\"Domainname\":\"example.com\"", "\"domainname\":\"example.com\""),
        ("tty", "", "\"Tty\":true", "\"tty\":true"),
        ("stdin_open", "", "\"OpenStdin\":true", "\"stdin_open\":true"),
        ("mac_address", "", "\"MacAddress\":\"02:42:c0:00:02:42\"", "\"mac_address\":\"02:42:c0:00:02:42\""),
    ];

    private static readonly IReadOnlyDictionary<string, string> NoKey = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["cgroup"] = "both of its values, private and host, are what an engine gives by itself",
        ["auto_remove"] = "only `docker run --rm` sets it: a container that has it was not made from a Compose file",
        ["publish_all_ports"] = "only `docker run -P` sets it",
        ["kernel_memory"] = "the engine no longer has it",
        ["links"] = "Compose's links become names on the network; this is `docker run --link`",
        ["volumes_from"] = "the compose check refuses the key; Compose turns it into mounts",
        ["volume_driver"] = "the old `docker run --volume-driver`",
    };

    [Fact]
    public void Every_word_of_the_running_side_is_known_to_the_file_side()
    {
        var covered = Same.Select(s => s.Word).Concat(NoKey.Keys).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(Traits.AllWords.Where(w => !covered.Contains(w)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_same_setting_is_the_same_item_on_both_sides()
    {
        var wrong = new List<string>();
        foreach (var (word, host, config, service) in Same)
        {
            using var container = JsonDocument.Parse("{\"Id\":\"" + new string('a', 64) + "\",\"HostConfig\":{" + host + "},\"Config\":{" + config + "}}");
            using var file = JsonDocument.Parse("{" + service + "}");
            var (runs, unknown) = Traits.OfContainer(container.RootElement);
            var says = Traits.OfFile(file.RootElement, new HashSet<string>());
            var (more, less) = (runs.Except(says).ToList(), says.Except(runs).ToList());
            if (unknown.Count > 0 || more.Count > 0 || less.Count > 0 || !runs.Any(i => Traits.Word(i) == word))
                wrong.Add(word + " " + service + " | runs only: " + string.Join(";", more) + " | file only: " + string.Join(";", less) + " | unknown: " + string.Join(";", unknown));
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong).Replace("\t", "="));
    }
}
