using System.Net.Sockets;
using System.Text.Json;
using DockerApp.Adopt;
using DockerApp.Stacks;
using System.Text;
using DockerApp.Docker;
using DockerApp.Machine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace DockerApp.Tests;

/// <summary>
/// The client of the Docker Engine and the rules above it, against a stand-in engine on a unix socket (DECISIONS 65): what is sent (the pinned version, escaped names, only the calls the app makes), what a bad name or
/// a bad answer does, the limits of the logs, who is protected and the app itself. No database.
/// </summary>
public class EngineTests
{
    private static IConfiguration Config(string socket, params (string, string)[] more) =>
        new ConfigurationBuilder().AddInMemoryCollection(more.Concat([("DOCKER_SOCKET", socket)]).ToDictionary(p => p.Item1, p => (string?)p.Item2)).Build();

    private static DockerEngine Engine(FakeEngine fake) => new(Config(fake.Path), NullLogger<DockerEngine>.Instance);

    private static DockerAccess Access(FakeEngine fake, DockerEngine engine, string? protectedNames = "caddy", string? self = "set") =>
        new(engine, Config(fake.Path, [("DOCKER_PROTECTED", protectedNames ?? ""), .. self == "set" ? new[] { ("DOCKER_SELF_ID", FakeEngine.SelfId) } : []]), NullLogger<DockerAccess>.Instance);

    // ---- the client

    [Fact]
    public async Task Every_call_carries_the_pinned_version_and_the_answers_are_records()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var ct = TestContext.Current.CancellationToken;
        Assert.True((await engine.PingAsync(ct)).Value);
        Assert.Equal(("29.1.0", "1.52"), ((await engine.VersionAsync(ct)).Value!.Version, (await engine.VersionAsync(ct)).Value!.ApiVersion));
        Assert.Equal(4, (await engine.InfoAsync(ct)).Value!.Cpus);
        var all = (await engine.ListContainersAsync(true, ct)).Value!;
        Assert.DoesNotContain(all, c => c.Name.Contains(' '));                                          // a name that is no plain name is left out
        Assert.Equal(["com.docker.compose.project", "com.docker.compose.service", "com.docker.compose.depends_on"], all.First(c => c.Name == "demo-web-1").Labels.Keys);
        Assert.DoesNotContain((await engine.ListContainersAsync(false, ct)).Value!, c => c.Name == "shop-api-1");                           // the stopped one only with all
        var web = (await engine.InspectContainerAsync("demo-web-1", ct)).Value!;
        Assert.Equal(("demo", "web", "healthy", true), (web.Stack, web.Service, web.Health, web.Running));
        var image = (await engine.InspectImageAsync(FakeEngine.ImageId(1), ct)).Value!;
        Assert.Equal([FakeEngine.Digest(1)], image.Fingerprints);
        Assert.Equal("1.0", image.Version);
        Assert.Equal(400, (await engine.StatsAsync("demo-web-1", ct)).Value!.CpuTenths);
        Assert.Equal(2, (await engine.ListVolumesAsync(ct)).Value!.Count);
        Assert.Equal(-1, (await engine.ListVolumesAsync(ct)).Value![1].Size);
        Assert.NotEmpty((await engine.ListImagesAsync(ct)).Value!);
        Assert.All(fake.Requests().Where(r => !r.Contains("/version") && !r.Contains("/_ping")), r => Assert.Contains(" /v1.47/", r));
        Assert.DoesNotContain(fake.Requests(), r => r.Contains("secret.label") || r.Contains("hunter2"));
    }

    [Fact]
    public async Task A_name_that_is_not_a_plain_name_never_reaches_the_engine()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var ct = TestContext.Current.CancellationToken;
        foreach (var bad in new[] { "", "a b", "../x", "x;y", "a\"b", "a\nb", "ok\n", "-x", new string('a', 129), "ä", "a/b", "a?b=c", "a%2fb" })
        {
            Assert.Equal("bad_value", (await engine.InspectContainerAsync(bad, ct)).Code);
            Assert.Equal("bad_value", (await engine.StatsAsync(bad, ct)).Code);
            Assert.Equal("bad_value", (await engine.LogsAsync(bad, 10, ct)).Code);
            Assert.Equal("bad_value", (await engine.FollowLogsAsync(bad, 10, _ => { }, ct)).Code);
            Assert.Equal("bad_value", (await engine.StartAsync(bad, ct)).Code);
            Assert.Equal("bad_value", (await engine.StopAsync(bad, ct)).Code);
            Assert.Equal("bad_value", (await engine.RestartAsync(bad, ct)).Code);
        }
        foreach (var bad in new[] { "", "sha256:abc", "sha256:" + new string('G', 64), "../images", "sha256:" + new string('a', 64) + "/x" })
            Assert.Equal("bad_value", (await engine.InspectImageAsync(bad, ct)).Code);
        Assert.Empty(fake.Requests());                                                                  // nothing was sent, not even the question for the version
    }

    [Fact]
    public async Task A_plain_name_stands_in_the_path_as_it_is()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        // a plain name has only letters, digits and _ . -: nothing to escape, so what stands in the path is what was asked
        Assert.Equal("not_found", (await engine.InspectContainerAsync("a.b_c-9", TestContext.Current.CancellationToken)).Code);
        Assert.Contains("GET /v1.47/containers/a.b_c-9/json", fake.Requests());
    }

    [Fact]
    public async Task The_logs_hold_one_to_two_hundred_lines()
    {
        await using var fake = new FakeEngine { LogLines = 300 };
        using var engine = Engine(fake);
        var ct = TestContext.Current.CancellationToken;
        foreach (var lines in new[] { 0, -1, 201, 1000 }) Assert.Equal("bad_value", (await engine.LogsAsync("demo-web-1", lines, ct)).Code);
        Assert.Equal("bad_value", (await engine.FollowLogsAsync("demo-web-1", 201, _ => { }, ct)).Code);
        Assert.Empty(fake.Requests());
        var tail = (await engine.LogsAsync("demo-web-1", 200, ct)).Value!;
        Assert.Equal(200, tail.Lines.Count);
        Assert.Contains("tail=200", fake.Requests().Last());
        Assert.Equal("a warning ", tail.Lines[^1].Text);                                                // the colour code is gone and the bell is a blank
        Assert.True(tail.Lines[^1].Err);
        Assert.Equal("ready <b>now</b> 300", tail.Lines[^2].Text);
        Assert.Single((await engine.LogsAsync("demo-db-1", 1, ct)).Value!.Lines);
    }

    [Fact]
    public async Task A_log_is_kept_for_a_moment_and_the_reads_that_are_not_kept_are_limited()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var ct = TestContext.Current.CancellationToken;
        await engine.LogsAsync("demo-web-1", 5, ct);
        await engine.LogsAsync("demo-web-1", 5, ct);
        Assert.Single(fake.Requests(), r => r.Contains("/logs"));                                       // the second read came from the cache
        for (var lines = 1; lines <= 19; lines++) Assert.True((await engine.LogsAsync("demo-web-1", 100 + lines, ct)).Ok);    // 20 reads in all, each of its own
        Assert.Equal("busy", (await engine.LogsAsync("demo-web-1", 150, ct)).Code);
        Assert.Equal(20, fake.Requests().Count(r => r.Contains("/logs")));
        Assert.True((await engine.LogsAsync("demo-web-1", 5, ct)).Ok);                                  // what is kept is still given
    }

    [Fact]
    public async Task A_log_over_the_byte_cap_keeps_the_newest_lines_and_says_it_is_shortened()
    {
        await using var fake = new FakeEngine { LogLines = 200, LogPad = new string('x', 2000) };       // 200 lines of about 2 KB: over the 256 KB cap
        using var engine = Engine(fake);
        var tail = (await engine.LogsAsync("demo-web-1", 200, TestContext.Current.CancellationToken)).Value!;
        Assert.True(tail.Truncated);
        Assert.InRange(tail.Lines.Count, 1, 199);
        Assert.Equal("a warning ", tail.Lines[^1].Text);                                                // the newest line is there, the oldest are the ones that went
        Assert.StartsWith("ready <b>now</b>", tail.Lines[0].Text);
        Assert.DoesNotContain(tail.Lines, l => l.Text.StartsWith("ready <b>now</b> 1x", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_proxy_that_takes_the_connection_and_never_answers_the_handshake_ends_the_check_at_its_limit()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var held = listener.AcceptTcpClientAsync();                                            // takes the connection, says nothing
            var probe = new HealthProbe(new ConfigurationBuilder().Build()) { Limit = TimeSpan.FromMilliseconds(300) };
            var check = probe.OkAsync(new DockerApp.DeployHealth("app.example.com", "/", 200, true, ((System.Net.IPEndPoint)listener.LocalEndpoint).Port), TestContext.Current.CancellationToken);
            Assert.False(await check.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public void A_container_that_shares_the_network_of_another_keeps_its_mode_so_the_check_refuses_it()
    {
        var id = new string('a', 64);
        using var container = JsonDocument.Parse($$$"""{"Name":"/vpn-client","Config":{"Labels":{"com.docker.compose.service":"client"}},"HostConfig":{"NetworkMode":"container:{{{id}}}"}}""");
        using var image = JsonDocument.Parse("{}");
        var service = EngineParse.Rebuild(container.RootElement, image.RootElement)!;
        Assert.Equal("container:" + id, service.NetworkMode);
        var check = ComposeCheck.Run(Rebuild.Build("vpn", [service]).ConfigJson, ComposeContext.For("vpn", []));
        Assert.Contains("client:network_mode_container", check.Refusals.Select(f => f.Code));
        Assert.Equal("container:" + id, EngineParse.Details(container.RootElement).NetworkMode);
    }

    [Fact]
    public async Task A_tag_that_a_pull_moved_to_another_image_is_not_taken_off_that_image()
    {
        await using var fake = new FakeEngine { ExtraImages = true };
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        var ct = TestContext.Current.CancellationToken;
        // the caller's list is old: it still names unused/old:1, which now belongs to another image
        var gone = await access.RemoveImageAsync(FakeEngine.TwoTagsId, ["multi/app:1", "multi/app:latest", "unused/old:1"], "78", _ => { }, ct);
        Assert.True(gone.Ok);
        Assert.False(fake.HasImage(FakeEngine.TwoTagsId));
        Assert.True(fake.HasImage(FakeEngine.UnusedId));
        Assert.DoesNotContain(fake.Requests(), r => r.Contains("unused/old"));
    }

    [Fact]
    public async Task A_log_with_a_terminal_is_plain_text()
    {
        await using var fake = new FakeEngine { PlainLogs = true };
        using var engine = Engine(fake);
        var tail = (await engine.LogsAsync("demo-web-1", 5, TestContext.Current.CancellationToken)).Value!;
        Assert.Equal(["ready <b>now</b> 1", "a warning "], tail.Lines.Select(l => l.Text));
    }

    [Fact]
    public async Task A_followed_log_gives_its_lines_one_by_one()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var seen = new List<string>();
        var reply = await engine.FollowLogsAsync("demo-web-1", 100, l => seen.Add(l.Text), TestContext.Current.CancellationToken);
        Assert.True(reply.Ok);
        Assert.Equal(["ready <b>now</b> 1", "a warning ", "live line"], seen);
        Assert.Contains("follow=1", fake.Requests().Last());
    }

    [Fact]
    public async Task A_followed_log_that_the_caller_leaves_ends_with_cancelled()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        using var cts = new CancellationTokenSource();
        var reply = await engine.FollowLogsAsync("demo-web-1", 1, _ => cts.Cancel(), cts.Token);
        Assert.Equal("cancelled", reply.Code);
    }

    [Fact]
    public async Task An_engine_that_is_not_there_is_unreachable_and_a_wrong_answer_is_a_bad_answer_and_nothing_throws()
    {
        var dir = Directory.CreateTempSubdirectory("noengine");
        try
        {
            using var none = new DockerEngine(Config(Path.Combine(dir.FullName, "none.sock")), NullLogger<DockerEngine>.Instance);
            var ct = TestContext.Current.CancellationToken;
            Assert.Equal("unreachable", (await none.PingAsync(ct)).Code);
            Assert.Equal("unreachable", (await none.VersionAsync(ct)).Code);
            Assert.Equal("unreachable", (await none.ListContainersAsync(true, ct)).Code);
            Assert.Equal("unreachable", (await none.StartAsync("demo-web-1", ct)).Code);
            Assert.Equal("unreachable", (await none.LogsAsync("demo-web-1", 5, ct)).Code);
            Assert.Equal("unreachable", (await none.FollowLogsAsync("demo-web-1", 5, _ => { }, ct)).Code);
            // something that listens but is no Docker: it closes the connection at once
            var path = Path.Combine(dir.FullName, "x.sock");
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(path));
            listener.Listen(4);
            _ = Task.Run(async () => { while (true) { using var peer = await listener.AcceptAsync(); await peer.SendAsync(Encoding.ASCII.GetBytes("HELLO\r\n\r\n")); } }, ct);
            using var odd = new DockerEngine(Config(path), NullLogger<DockerEngine>.Instance);
            Assert.Equal("unreachable", (await odd.ListContainersAsync(true, ct)).Code);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task An_answer_over_the_cap_or_that_is_no_json_is_a_bad_answer()
    {
        await using var fake = new FakeEngine { Oversize = true };
        using var engine = Engine(fake);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("bad_answer", (await engine.InfoAsync(ct)).Code);
        fake.Oversize = false;
        fake.Garbage = true;
        Assert.Equal("bad_answer", (await engine.InfoAsync(ct)).Code);
        fake.Garbage = false;
        Assert.True((await engine.InfoAsync(ct)).Ok);
    }

    [Fact]
    public async Task An_engine_with_an_older_api_than_the_pin_is_asked_nothing_but_its_version()
    {
        await using var fake = new FakeEngine { ApiVersion = "1.43" };
        using var engine = Engine(fake);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("api_too_old", (await engine.ListContainersAsync(true, ct)).Code);
        Assert.Equal("api_too_old", (await engine.StartAsync("demo-web-1", ct)).Code);
        Assert.Equal("api_too_old", (await engine.LogsAsync("demo-web-1", 5, ct)).Code);
        Assert.True((await engine.VersionAsync(ct)).Ok);                                                // a person can still be told which version it is
        Assert.All(fake.Requests(), r => Assert.Contains("/version", r));
        Assert.Empty(fake.Writes());
    }

    [Theory]
    [InlineData("1.47", "1.47", true)]
    [InlineData("1.52", "1.47", true)]
    [InlineData("1.100", "1.47", true)]                                                                 // compared as numbers, not as text
    [InlineData("1.9", "1.47", false)]
    [InlineData("2.0", "1.47", true)]
    [InlineData("1.46", "1.47", false)]
    [InlineData("x", "1.47", false)]
    public void Versions_of_the_api_are_compared_as_numbers(string have, string need, bool ok) => Assert.Equal(ok, DockerEngine.AtLeast(have, need));

    [Fact]
    public async Task The_events_come_as_records_and_a_line_that_is_no_json_ends_the_stream()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var seen = new List<EngineEvent>();
        var reply = await engine.StreamEventsAsync(null, seen.Add, TestContext.Current.CancellationToken);
        Assert.Equal("bad_answer", reply.Code);
        var one = Assert.Single(seen);
        Assert.Equal(("container", "die", "demo-web-1"), (one.Type, one.Action, one.Name));
    }

    // ---- what the app may touch

    [Fact]
    public async Task The_look_shows_what_carries_a_label_with_the_fingerprints_of_its_image_and_nothing_else()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var look = (await Access(fake, engine).ContainersAsync(TestContext.Current.CancellationToken)).Value!;
        Assert.Equal(["caddy-caddy-1", "demo-db-1", "demo-web-1", "docker-app-app-1", "shop-api-1"], look.Select(c => c.Name).Order());        // no "hand-made", no "bad name;x"
        var web = look.Single(c => c.Name == "demo-web-1");
        Assert.Equal([FakeEngine.Digest(1)], web.Fingerprints);
        Assert.Equal(("1.0", FakeEngine.ContainerId(1)[..12]), (web.Version, web.Id));
        Assert.Equal(("exited", "none"), (look.Single(c => c.Name == "shop-api-1").State, look.Single(c => c.Name == "shop-api-1").Health));
    }

    [Fact]
    public async Task The_load_has_the_running_containers_the_machine_and_the_disk()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var load = (await Access(fake, engine).LoadAsync(TestContext.Current.CancellationToken)).Value!;
        Assert.Equal(["caddy-caddy-1", "demo-db-1", "demo-web-1", "docker-app-app-1"], load.Containers.Select(c => c.Name));              // the stopped one has no load
        Assert.Equal((4, 8L << 30), (load.Host.Cpus, load.Host.MemTotal));
        Assert.Equal(400, load.Containers.Single(c => c.Name == "demo-web-1").CpuTenths);
    }

    [Theory]
    [InlineData("demo-web-1", "container")]
    [InlineData("demo", "project")]
    public async Task A_stop_goes_to_the_containers_in_the_reverse_order_of_their_dependencies_and_a_start_in_their_order(string target, string scope)
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        var progress = new List<string>();
        var ct = TestContext.Current.CancellationToken;
        var restart = await access.ActAsync(scope, "restart", target, p => progress.Add($"{p.Phase}:{p.Name}:{p.State}"), ct);
        Assert.Equal(("ok", 0), (restart.Code, restart.Failed.Count));
        Assert.Equal(scope == "project"
            ? ["stop:demo-web-1:begin", "stop:demo-web-1:done", "stop:demo-db-1:begin", "stop:demo-db-1:done", "start:demo-db-1:begin", "start:demo-db-1:done", "start:demo-web-1:begin", "start:demo-web-1:done"]
            : ["stop:demo-web-1:begin", "stop:demo-web-1:done", "start:demo-web-1:begin", "start:demo-web-1:done"], progress);
        Assert.All(fake.Writes(), w => Assert.Matches(@"^POST /v1\.47/containers/[0-9a-f]{64}/(start|stop)\??(t=10)?$", w));
        Assert.Equal("running", fake.StateOf("demo-web-1"));
    }

    [Fact]
    public async Task A_stop_of_a_stopped_container_and_a_start_of_a_running_one_change_nothing_and_say_so()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        var progress = new List<string>();
        var ct = TestContext.Current.CancellationToken;
        Assert.True((await access.ActAsync("container", "stop", "shop-api-1", p => progress.Add(p.State), ct)).Ok);
        Assert.True((await access.ActAsync("container", "start", "demo-web-1", p => progress.Add(p.State), ct)).Ok);
        Assert.Equal(["unchanged", "unchanged"], progress);
        Assert.Empty(fake.Writes());
    }

    [Fact]
    public async Task A_protected_name_or_project_and_the_apps_own_project_are_refused_before_anything_is_sent()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine, protectedNames: "caddy,demo-db-1");
        var ct = TestContext.Current.CancellationToken;
        foreach (var (scope, target) in new[] { ("project", "caddy"), ("container", "caddy-caddy-1"), ("container", "demo-db-1"), ("project", "demo"), ("project", "docker-app"), ("container", "docker-app-app-1") })
            Assert.Equal("protected", (await access.ActAsync(scope, "stop", target, _ => { }, ct)).Code);                     // "demo" holds the listed db; the own project is protected by itself
        Assert.Empty(fake.Writes());
        Assert.Equal("ok", (await access.ActAsync("container", "stop", "demo-web-1", _ => { }, ct)).Code);
        Assert.Single(fake.Writes());
    }

    [Fact]
    public async Task A_person_stops_a_core_stack_only_with_a_yes_and_stops_any_other_without_one_and_never_stops_the_app_itself()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine, protectedNames: "caddy,demo-db-1");
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("confirm_core", (await access.ActAsync("project", "stop", "caddy", _ => { }, ct, Asker.Click(false))).Code);
        Assert.Equal("confirm_core", (await access.ActAsync("project", "stop", "demo", _ => { }, ct, Asker.Click(false))).Code);   // "demo" holds the listed db
        Assert.Equal("self_stop", (await access.ActAsync("project", "stop", "docker-app", _ => { }, ct, Asker.Click(true))).Code);
        Assert.Equal("self_stop", (await access.ActAsync("container", "pause", "docker-app-app-1", _ => { }, ct, Asker.Click(true))).Code);
        Assert.Empty(fake.Writes());
        Assert.Equal("ok", (await access.ActAsync("project", "stop", "caddy", _ => { }, ct, Asker.Click(true))).Code);
        Assert.Equal("exited", fake.StateOf("caddy-caddy-1"));
        Assert.Equal("ok", (await access.ActAsync("container", "stop", "shop-api-1", _ => { }, ct, Asker.Click(false))).Code);                // an ordinary one: no question
        Assert.Equal("protected", (await access.ActAsync("project", "start", "caddy", _ => { }, ct)).Code);                                  // a tool still gets "protected"
        Assert.Equal("ok", (await access.ActAsync("project", "start", "caddy", _ => { }, ct, Asker.Click(false))).Code);                      // a start needs no yes
        Assert.Equal("ok", (await access.ActAsync("project", "stop", "caddy", _ => { }, ct, Asker.Click(true))).Code);
        Assert.Equal("confirm_core", (await access.RemoveContainerAsync("caddy-caddy-1", _ => { }, ct, Asker.Click(false))).Code);
        Assert.Equal("protected", (await access.RemoveContainerAsync("caddy-caddy-1", _ => { }, ct)).Code);
        Assert.Equal("ok", (await access.RemoveContainerAsync("caddy-caddy-1", _ => { }, ct, Asker.Click(true))).Code);
    }

    [Fact]
    public async Task The_app_itself_is_restarted_by_the_engine_after_the_rest_of_its_project()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("ok", (await access.ActAsync("container", "restart", "docker-app-app-1", _ => { }, ct, Asker.Click(false))).Code);
        Assert.Contains(fake.Writes(), w => w.Contains("/containers/") && w.Contains("/restart"));
        Assert.DoesNotContain(fake.Writes(), w => w.Contains("/stop"));                                    // it does not stop itself: Docker restarts it
        Assert.Equal("protected", (await access.ActAsync("container", "restart", "docker-app-app-1", _ => { }, ct)).Code);   // a tool may not
    }

    [Fact]
    public async Task The_refusal_to_ask_says_a_question_before_a_job_and_the_log_of_the_core_is_open_to_a_caller_who_may_write()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("confirm_core", await access.RefusalAsync("project", "stop", "caddy", Asker.Click(false), ct));
        Assert.Null(await access.RefusalAsync("project", "stop", "caddy", Asker.Click(true), ct));
        Assert.Equal("self_stop", await access.RefusalAsync("container", "stop", "docker-app-app-1", Asker.Click(true), ct));
        Assert.Null(await access.RefusalAsync("container", "stop", "nothing-here", Asker.Click(false), ct));
        Assert.True((await access.LogsAsync("caddy-caddy-1", 5, true, ct)).Ok);
        Assert.Equal("protected", (await access.LogsAsync("caddy-caddy-1", 5, false, ct)).Code);
    }

    [Fact]
    public async Task Without_a_known_own_container_nothing_is_started_or_stopped_and_no_protected_log_is_read()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine, self: null);                                                  // no DOCKER_SELF_ID, and this machine's hostname is no container of the fake
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("self_unknown", (await access.ActAsync("container", "stop", "demo-web-1", _ => { }, ct)).Code);
        Assert.Equal("self_unknown", (await access.LogsAsync("demo-web-1", 5, false, ct)).Code);
        Assert.Empty(fake.Writes());
        Assert.True((await access.LogsAsync("demo-web-1", 5, true, ct)).Ok);                            // a person who may write reads logs; they need no proof of what is own
        // a wrong id names no container either
        var wrong = new DockerAccess(engine, Config(fake.Path, ("DOCKER_SELF_ID", new string('e', 12))), NullLogger<DockerAccess>.Instance);
        Assert.Equal("self_unknown", (await wrong.ActAsync("container", "stop", "demo-web-1", _ => { }, ct)).Code);
        Assert.Empty(fake.Writes());
    }

    [Fact]
    public async Task The_log_of_a_protected_container_is_for_a_caller_who_may_write()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("protected", (await access.LogsAsync("caddy-caddy-1", 5, false, ct)).Code);
        Assert.Equal("protected", (await access.LogsAsync("docker-app-app-1", 5, false, ct)).Code);
        Assert.Equal("protected", (await access.FollowAsync("caddy-caddy-1", 5, false, _ => { }, ct)).Code);
        Assert.DoesNotContain(fake.Requests(), r => r.Contains("/logs"));
        Assert.True((await access.LogsAsync("caddy-caddy-1", 5, true, ct)).Ok);
        Assert.True((await access.LogsAsync("demo-web-1", 5, false, ct)).Ok);
        Assert.Equal("not_found", (await access.LogsAsync("hand-made", 5, true, ct)).Code);              // not shown: not readable either
        Assert.Equal("not_found", (await access.ActAsync("container", "stop", "hand-made", _ => { }, ct)).Code);
    }

    [Fact]
    public async Task An_action_that_is_refused_by_docker_is_a_failed_step_and_one_action_runs_at_a_time()
    {
        await using var fake = new FakeEngine { RefuseWrites = true };
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        var ct = TestContext.Current.CancellationToken;
        var stopped = await access.ActAsync("project", "stop", "demo", _ => { }, ct);
        Assert.Equal("ok", stopped.Code);
        Assert.Equal(["demo-db-1", "demo-web-1"], stopped.Failed.Order());                                                         // a container that fails does not stop the rest

        fake.RefuseWrites = false;
        fake.WriteDelay = TimeSpan.FromMilliseconds(400);
        var first = access.ActAsync("container", "stop", "demo-web-1", _ => { }, ct);
        await Task.Delay(150, ct);
        Assert.Equal("busy", (await access.ActAsync("container", "stop", "demo-db-1", _ => { }, ct)).Code);
        Assert.True((await first).Ok);
    }

    [Fact]
    public async Task A_restart_whose_caller_leaves_still_starts_what_it_stopped()
    {
        await using var fake = new FakeEngine();
        using var engine = Engine(fake);
        var access = Access(fake, engine);
        using var cts = new CancellationTokenSource();
        var result = await access.ActAsync("project", "restart", "demo", p => { if (p is { Phase: "stop", State: "done" }) cts.Cancel(); }, cts.Token);
        Assert.Equal("cancelled", result.Code);
        Assert.Equal(("running", "running"), (fake.StateOf("demo-web-1"), fake.StateOf("demo-db-1")));
    }

    // ---- the rules, pure

    [Fact]
    public void The_protected_list_keeps_plain_names_only_and_says_what_it_left_out()
    {
        var names = Protection.Parse(" julos, caddy ,,a b,../x, arr ", out var ignored);
        Assert.Equal(["arr", "caddy", "julos"], names.Order());
        Assert.Equal(["a b", "../x"], ignored);
        Assert.True(Protection.Covers(names, "other-1", "julos"));                                      // by its project
        Assert.True(Protection.Covers(names, "caddy", null));                                           // by its name
        Assert.False(Protection.Covers(names, "julos2", "other"));
    }

    [Theory]
    [InlineData("abcdef123456", null, null, null, "abcdef123456")]                                      // the setting first
    [InlineData(null, "0123456789ab", null, null, "0123456789ab")]                                      // then the hostname when it is an id
    [InlineData(null, "my-host", "0::/docker/abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", null, "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData(null, "my-host", "0::/", "36 25 0:31 /var/lib/docker/containers/00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff/hostname /etc/hostname rw", "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff")]
    [InlineData(null, "my-host", "0::/", "nothing here", null)]                                         // not known: the caller fails closed
    [InlineData("not an id", "0123456789ab", null, null, null)]                                         // a wrong setting is no guess
    public void The_own_id_comes_from_the_setting_the_hostname_the_control_group_or_the_mount_table(string? configured, string? host, string? cgroup, string? mounts, string? expected) =>
        Assert.Equal(expected, Protection.SelfId(configured, host, cgroup, mounts));

    [Fact]
    public void The_own_names_are_those_of_the_container_with_the_own_id_and_its_project()
    {
        var shown = new[] { (new string('a', 64), "me", (string?)"mine"), (new string('b', 64), "other", (string?)"mine2") };
        Assert.Equal(["me", "mine"], Protection.OwnNames(shown, new string('a', 12))!.Order());
        Assert.Null(Protection.OwnNames(shown, new string('c', 12)));
        Assert.Null(Protection.OwnNames(shown, null));
        Assert.Null(Protection.OwnNames([], new string('a', 12)));
    }

    [Fact]
    public void Containers_start_after_what_they_depend_on_and_a_cycle_does_not_loop()
    {
        ContainerFacts F(string name, string service, string? depends) => new(name.PadRight(64, '0'), name, "p", service, depends, null, null, null, "running", true, "none", 0, false, 0, null, [], null);
        var web = F("p-web-1", "web", "db:service_started:false,cache:service_started:false");
        var order = Protection.StartOrder([web, F("p-db-1", "db", null), F("p-cache-1", "cache", "db:service_started:false"), F("p-job-1", "job", "ghost:service_started:false")]);
        Assert.Equal(["p-db-1", "p-cache-1", "p-job-1", "p-web-1"], order.Select(c => c.Name));
        var loop = Protection.StartOrder([F("a-1", "a", "b:x"), F("b-1", "b", "a:x")]);
        Assert.Equal(2, loop.Count);
    }
}
