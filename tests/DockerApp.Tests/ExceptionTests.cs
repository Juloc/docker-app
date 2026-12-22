using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Adopt;
using DockerApp.Deploy;
using DockerApp.Exceptions;
using DockerApp.Machine;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Slice 3c, exceptions per stack (decision 71): the exact matching (plain paths, links, read only against read write, "and below"), every kind, that no AI grants or removes one, that a take-over of a caddy-like stack works only after the grants and
/// refuses again after a removal, that a deploy reads the grants too, the pages (no script needed) and their budgets. Made-up names and paths only. The page and service tests need the test database (BASE_TEST_DB).
/// </summary>
public partial class ExceptionTests
{
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), kb=(\d+)")] private static partial Regex Budget();
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), statements=(\d+), bytes=(\d+)")] private static partial Regex Counts();
    [GeneratedRegex(@"name=""seen"" value=""([0-9a-f]{32})""")] private static partial Regex SeenField();

    // ------------------------------------------------------------------ pure: the paths

    [Fact]
    public void A_path_is_made_plain_without_asking_a_file_system_and_a_path_that_is_not_absolute_has_no_plain_form()
    {
        Assert.Equal("/srv/x", HostPath.Lexical("/srv/x"));
        Assert.Equal("/srv/x", HostPath.Lexical("/srv//x/"));
        Assert.Equal("/srv/x", HostPath.Lexical("/srv/./a/../x"));
        Assert.Equal("/", HostPath.Lexical("/.."));
        Assert.Equal("/etc", HostPath.Lexical("/srv/../../etc"));
        Assert.Null(HostPath.Lexical("srv/x"));
        Assert.Null(HostPath.Lexical(""));
    }

    [Fact]
    public void Symbolic_links_are_followed_where_they_can_be_seen_and_a_loop_has_no_plain_form()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("hostpath");
        try
        {
            var real = Path.Combine(dir.FullName, "real");
            Directory.CreateDirectory(Path.Combine(real, "sub"));
            Directory.CreateSymbolicLink(Path.Combine(dir.FullName, "abs"), real);
            Directory.CreateSymbolicLink(Path.Combine(dir.FullName, "rel"), "real");
            Directory.CreateSymbolicLink(Path.Combine(dir.FullName, "loop"), Path.Combine(dir.FullName, "loop"));
            Assert.Equal(real, HostPath.Normalise(dir.FullName + "/abs", HostPath.Local));
            Assert.Equal(real + "/sub", HostPath.Normalise(dir.FullName + "/rel/sub/", HostPath.Local));
            Assert.Equal(real, HostPath.Normalise(dir.FullName + "/rel/sub/..", HostPath.Local));
            Assert.Null(HostPath.Normalise(dir.FullName + "/loop", HostPath.Local));
            Assert.Equal(dir.FullName + "/abs", HostPath.Normalise(dir.FullName + "/abs"));         // without the eyes of a file system the words stand
        }
        finally { dir.Delete(true); }
    }

    // ------------------------------------------------------------------ pure: what a grant covers

    private static CheckResult Check(object config, IEnumerable<StackException>? grants = null, string stack = "web", Func<string, string?>? link = null) =>
        ComposeCheck.Run(JsonSerializer.Serialize(config), new ComposeContext(stack, new HashSet<string>(), grants?.Select(g => g with { Image = g.Image ?? "x" }).ToList(), PathLink: link));   // the services of these files run x:1: a grant given without an image is for x

    private static Dictionary<string, object?> Svc(params (string, object?)[] fields)
    {
        var service = new Dictionary<string, object?> { ["image"] = "x:1" };
        foreach (var (k, v) in fields) service[k] = v;
        return new() { ["services"] = new Dictionary<string, object?> { ["web"] = service } };
    }

    private static Dictionary<string, object?> Bind(string source, string target = "/h", bool readOnly = false)
    {
        var v = new Dictionary<string, object?> { ["type"] = "bind", ["source"] = source, ["target"] = target };
        if (readOnly) v["read_only"] = true;
        return v;
    }

    private static string[] Refused(CheckResult r) => [.. r.Refusals.Select(f => f.Code)];

    [Fact]
    public void A_folder_is_covered_by_exactly_that_folder_with_that_path_in_the_container_and_by_nothing_near_it()
    {
        var grant = new StackException("bind_mount", "/srv/x", "/h");
        var one = (string source, string target) => Check(Svc(("volumes", new[] { Bind(source, target) })), [grant]);
        Assert.True(one("/srv/x", "/h").Ok);
        Assert.Equal(["web:bind_mount"], Refused(one("/srv/x/sub", "/h")));            // no prefix match
        Assert.Equal(["web:bind_mount"], Refused(one("/srv/xy", "/h")));
        Assert.Equal(["web:bind_mount"], Refused(one("/srv", "/h")));
        Assert.Equal(["web:bind_mount"], Refused(one("/srv/x", "/elsewhere")));        // another place in the container is another exception
        Assert.True(one("/srv//x/", "/h/").Ok);                                         // plain words are the same words
        Assert.True(one("/srv/a/../x", "/h").Ok);                                       // ".." does not carry a path out of what was granted ...
        Assert.Equal(["web:bind_mount"], Refused(one("/srv/x/../y", "/h")));            // ... nor into it from outside
        Assert.Equal(["web:bind_mount"], Refused(one("/srv/x/../../etc", "/h")));
        Assert.Equal("/etc", Check(Svc(("volumes", new[] { Bind("/srv/../etc") }))).Refusals.Single().Needs!.Value);   // a refusal names the plain path it needs
    }

    [Fact]
    public void A_link_that_can_be_seen_is_followed_on_both_sides()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("grantlink");
        try
        {
            var real = Path.Combine(dir.FullName, "real");
            Directory.CreateDirectory(real);
            var link = Path.Combine(dir.FullName, "link");
            Directory.CreateSymbolicLink(link, real);
            var config = (string source) => Svc(("volumes", new[] { Bind(source) }));
            Assert.True(Check(config(link), [new("bind_mount", real, "/h")], link: HostPath.Local).Ok);       // the compose file names the link, the owner granted the real folder
            Assert.True(Check(config(real), [new("bind_mount", link, "/h")], link: HostPath.Local).Ok);       // and the other way round
            Assert.Equal(["web:bind_mount"], Refused(Check(config(link), [new("bind_mount", real, "/h")])));  // a context that follows no link sees two different words
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void A_read_write_use_is_not_covered_by_a_read_only_grant_and_a_read_only_use_is_covered_by_either()
    {
        var rw = new StackException("bind_mount", "/srv/x", "/h");
        var ro = rw with { ReadOnly = true };
        Assert.Equal(["web:bind_mount"], Refused(Check(Svc(("volumes", new[] { Bind("/srv/x") })), [ro])));
        Assert.True(Check(Svc(("volumes", new[] { Bind("/srv/x", readOnly: true) })), [ro]).Ok);
        Assert.True(Check(Svc(("volumes", new[] { Bind("/srv/x", readOnly: true) })), [rw]).Ok);
        Assert.True(Check(Svc(("volumes", new[] { Bind("/srv/x") })), [rw]).Ok);
        Assert.Equal(new StackException("bind_mount", "/srv/x", "/h", true, Image: "x"), Check(Svc(("volumes", new[] { Bind("/srv/x", readOnly: true) }))).Refusals.Single().Needs);   // the refusal says ro
    }

    [Fact]
    public void A_folder_and_below_covers_what_lies_inside_it_and_nothing_else()
    {
        var below = new StackException("bind_mount", "/srv/x", "/h", Below: true);
        var one = (string source, string target) => Check(Svc(("volumes", new[] { Bind(source, target) })), [below]);
        Assert.True(one("/srv/x", "/h").Ok);
        Assert.True(one("/srv/x/a/b", "/anywhere").Ok);
        Assert.Equal(["web:bind_mount"], Refused(one("/srv/xy", "/h")));
        Assert.Equal(["web:bind_mount"], Refused(one("/srv", "/h")));
        Assert.Equal(["web:bind_mount"], Refused(one("/srv/x/../y", "/h")));
        Assert.Equal(["web:bind_mount"], Refused(Check(Svc(("volumes", new[] { Bind("/srv/x/a") })), [below with { ReadOnly = true }])));       // read only is kept below too
        Assert.Equal(["web:bind_mount"], Refused(one("/etc", "/h")));
        Assert.Equal(["web:bind_mount"], Refused(Check(Svc(("volumes", new[] { Bind("/etc") })), [new("bind_mount", "/", "/h", Below: true)])));     // the root of the machine is no folder to grant
    }

    [Fact]
    public void Every_other_kind_is_covered_by_the_same_value_only_and_the_refusal_says_what_it_would_need()
    {
        var port = (int n) => Svc(("ports", new[] { new Dictionary<string, object?> { ["mode"] = "ingress", ["target"] = 80, ["published"] = n.ToString(), ["protocol"] = "tcp" } }));
        Assert.True(Check(port(81), [new("port", "81")]).Ok);
        Assert.Equal(["web:port_reserved"], Refused(Check(port(80), [new("port", "81")])));
        Assert.Equal(new StackException("port", "80", Image: "x"), Check(port(80)).Refusals.Single().Needs);

        var caps = Svc(("cap_add", new[] { "NET_ADMIN", "SYS_TIME", "chown" }));
        Assert.Equal(["NET_ADMIN", "SYS_TIME"], Check(caps).Refusals.Select(f => f.Needs!.Value).Order());            // one finding for each capability beyond the usual set
        Assert.Equal(["SYS_TIME"], Check(caps, [new("cap_add", "NET_ADMIN")]).Refusals.Select(f => f.Needs!.Value));
        Assert.Equal(["NET_ADMIN"], Check(caps, [new("cap_add", "NET_ADMIN")]).Allowed.Select(f => f.Needs!.Value));
        Assert.True(Check(caps, [new("cap_add", "NET_ADMIN"), new("cap_add", "SYS_TIME")]).Ok);
        Assert.Equal(["web:cap_add"], Refused(Check(Svc(("cap_add", new[] { "ALL" })), [new("cap_add", "NET_ADMIN")])));      // ALL is its own word

        Assert.True(Check(Svc(("devices", new[] { new Dictionary<string, object?> { ["source"] = "/dev/dri", ["target"] = "/dev/dri", ["permissions"] = "rwm" } })), [new("device", "/dev/dri")]).Ok);
        Assert.True(Check(Svc(("devices", new[] { "/dev/dri:/dev/dri:rwm" })), [new("device", "/dev//dri/")]).Ok);
        Assert.Equal(["web:devices"], Refused(Check(Svc(("devices", new[] { "/dev/sda" })), [new("device", "/dev/dri")])));

        Assert.True(Check(Svc(("security_opt", new[] { "seccomp=unconfined" })), [new("security_opt", "seccomp=unconfined")]).Ok);
        Assert.Equal(["web:security_opt"], Refused(Check(Svc(("security_opt", new[] { "apparmor=unconfined" })), [new("security_opt", "seccomp=unconfined")])));

        Assert.True(Check(Svc(("network_mode", "host")), [new("network_mode", "host")]).Ok);
        Assert.Equal(["web:network_mode_host"], Refused(Check(Svc(("network_mode", "host")))));

        var sock = Svc(("volumes", new[] { Bind("/var/run/docker.sock", "/s") }));
        Assert.Equal(["web:docker_socket"], Refused(Check(sock)));
        Assert.True(Check(sock, [new("socket", "/var/run/docker.sock")]).Ok);
        Assert.Equal(["web:docker_socket"], Refused(Check(sock, [new("bind_mount", "/var/run/docker.sock", "/s")])));      // a folder grant is not the socket's
        Assert.Empty(Refused(Check(sock, stack: "docker-app")));                                                            // the docker app needs none
    }

    [Fact]
    public void What_an_exception_may_not_allow_stays_refused_with_every_grant_there_is()
    {
        StackException[] every = [new("bind_mount", "/", "/x", Below: true), new("cap_add", "ALL"), new("device", "/dev"), new("security_opt", "seccomp=unconfined"), new("port", "80"), new("network_mode", "host"), new("socket", "/var/run/docker.sock")];
        foreach (var (field, value, rule) in new (string, object, string)[] { ("privileged", true, "privileged"), ("pid", "host", "pid_host"), ("network_mode", "container:x", "network_mode_container"), ("env_file", new[] { "x.env" }, "env_file"), ("sysctls", new[] { "a=1" }, "sysctls") })
            Assert.Equal(["web:" + rule], Refused(Check(Svc((field, value)), every)));
    }

    [Fact]
    public void A_service_that_runs_as_root_with_a_folder_the_owner_allowed_is_the_owners_choice()
    {
        var config = Svc(("user", "0"), ("volumes", new[] { Bind("/srv/x") }));
        Assert.Contains("web:root_with_bind", Refused(Check(config)));
        Assert.True(Check(config, [new("bind_mount", "/srv/x", "/h")]).Ok);
    }

    [Fact]
    public void A_grant_checks_itself_and_is_stored_plain()
    {
        var ok = new NewException("edge", "bind_mount", "/srv/a/../x/", "/h//", true, false, "why");
        Assert.Null(ok.Check());
        Assert.Equal(new StackException("bind_mount", "/srv/x", "/h", true), ok.Grant());
        foreach (var bad in new[]
        {
            new NewException("Bad Name", "port", "81", "", false, false, ""), new NewException("edge", "nothing", "x", "", false, false, ""), new NewException("edge", "port", "0", "", false, false, ""), new NewException("edge", "port", "70000", "", false, false, ""),
            new NewException("edge", "bind_mount", "relative", "/h", false, false, ""), new NewException("edge", "bind_mount", "/", "/h", false, false, ""), new NewException("edge", "bind_mount", "/srv/x", "", false, false, ""),
            new NewException("edge", "cap_add", "net admin", "", false, false, ""), new NewException("edge", "network_mode", "bridge", "", false, false, ""), new NewException("edge", "port", "81", "", true, false, ""),
            new NewException("edge", "device", "dev/dri", "", false, false, ""), new NewException("edge", "security_opt", "a b", "", false, false, ""), new NewException("edge", "port", "81", "", false, false, new string('x', 501)),
        })
            Assert.NotNull(bad.Check());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/var")]
    [InlineData("/var/")]
    [InlineData("/run")]
    [InlineData("/run/")]
    [InlineData("/var/run")]
    [InlineData("/var/run/")]
    [InlineData("/var/../run")]
    public void A_folder_that_holds_the_docker_socket_is_not_granted_as_a_bind_source_below_or_not(string host)
    {
        foreach (var below in new[] { false, true })
            Assert.NotNull(new NewException("edge", "bind_mount", host, "/h", false, below, "").Check());
        Assert.Null(new NewException("edge", "bind_mount", "/var/lib/x", "/h", false, false, "").Check());          // a folder under them is not the folder itself
        Assert.Null(new NewException("edge", "bind_mount", "/run/user", "/h", false, false, "").Check());
    }

    // ------------------------------------------------------------------ the services and the pages

    private const string EdgeCompose = "services:\n  web:\n    image: registry.example.com/edge/web:1.0\n    cap_add:\n      - NET_ADMIN\n    ports:\n      - \"80:80\"\n    volumes:\n      - /srv/edge/data:/data\n";
    private const string EdgeConfig = "{\"name\":\"edge\",\"services\":{\"web\":{\"image\":\"registry.example.com/edge/web:1.0\",\"cap_add\":[\"NET_ADMIN\"],\"ports\":[{\"mode\":\"ingress\",\"target\":80,\"published\":\"80\",\"protocol\":\"tcp\"}],\"volumes\":[{\"type\":\"bind\",\"source\":\"/srv/edge/data\",\"target\":\"/data\"}]}}}";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit { get; init; }
        public required FakeEngine Engine { get; init; }
        public required FakeCompose Compose { get; init; }
        public required string Data { get; init; }
        public required DirectoryInfo Root { get; init; }
        public required string Owner { get; init; }

        public NpgsqlDataSource Db => Kit.App.Services.GetRequiredService<NpgsqlDataSource>();

        public async Task<(string Html, HttpResponseMessage Response)> GetAsync(string url)
        {
            var request = Kit.Get(url, Owner);
            request.Headers.Add("Accept-Language", "en");
            var response = await Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
            return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
        }

        public async Task<(string Html, HttpResponseMessage Response)> PostAsync(string url, params (string, string)[] fields)
        {
            var request = Kit.Post(url, Owner, fields);
            request.Headers.Add("Accept-Language", "en");
            var response = await Kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
            return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
        }

        /// <summary>Runs a service the way a request does; <paramref name="via"/> makes the caller what a tool call is.</summary>
        public async Task<Result<TOut>> RunAsync<TIn, TOut>(Service<TIn, TOut> service, TIn input, Via via = Via.Browser)
        {
            Caller? person;
            await using (var first = Kit.App.Services.CreateAsyncScope())
            {
                var reader = first.ServiceProvider.GetRequiredService<RequestScope>();
                reader.Enter();
                person = await reader.ResolveCallerAsync(Owner, TestContext.Current.CancellationToken);
            }
            await using var scope = Kit.App.Services.CreateAsyncScope();
            var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
            request.Enter();
            request.UseCaller(person! with { Via = via });
            return await request.Run(service, input, TestContext.Current.CancellationToken);
        }

        public T Service<T>() where T : notnull => Kit.App.Services.GetRequiredService<T>();

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            await Engine.DisposeAsync();
            Compose.Dispose();
            Root.Delete(true);
            try { Directory.Delete(Data, true); } catch (IOException) { }
        }
    }

    /// <summary>The machine: two projects with a caddy-like file ("edge" and "edge2": a folder of the host, a capability, port 80) and the stand-in's own.</summary>
    private static async Task<Rig> StartAsync(params (string Project, string Config)[] more)
    {
        var engine = new FakeEngine();
        string[] projects = ["edge", "edge2", .. more.Select(m => m.Project)];
        foreach (var project in projects)
            engine.AddProject(project, "web", "running", new() { ["com.docker.compose.project.working_dir"] = "/opt/stacks/" + project, ["com.docker.compose.project.config_files"] = "/opt/stacks/" + project + "/compose.yml" });
        var compose = new FakeCompose(engine);
        compose.Config(EdgeConfig, "edge");
        compose.Config(EdgeConfig.Replace("\"edge\"", "\"edge2\""), "edge2");
        foreach (var (project, config) in more) compose.Config(config, project);
        var root = Directory.CreateTempSubdirectory("import");
        foreach (var project in projects)
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, project));
            File.WriteAllText(Path.Combine(root.FullName, project, "compose.yml"), EdgeCompose);
        }
        var data = Directory.CreateTempSubdirectory("exceptiondata").FullName;
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
            b.Configuration["BASE_DATA"] = data;
            b.Configuration["DOCKER_IMPORT_ROOTS"] = "/opt/stacks=" + root.FullName;
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        return new Rig { Kit = kit, Engine = engine, Compose = compose, Data = data, Root = root, Owner = owner.Token };
    }

    /// <summary>A stack like the owner's `arr` (decision 80): the shared proxy network, three bind mounts, three fixed container names, published ports (a warning only).</summary>
    private static readonly string ArrConfig = JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["name"] = "arr",
        ["services"] = new[] { ("radarr", 7878), ("sonarr", 8989), ("sabnzbd", 8080) }.ToDictionary(x => x.Item1, x => (object?)new Dictionary<string, object?>
        {
            ["image"] = "registry.example.com/arr/" + x.Item1 + ":1.0", ["container_name"] = x.Item1, ["networks"] = new Dictionary<string, object?> { ["proxy"] = null },
            ["ports"] = new[] { new Dictionary<string, object?> { ["mode"] = "ingress", ["target"] = x.Item2, ["published"] = x.Item2.ToString(), ["protocol"] = "tcp" } },
            ["volumes"] = new[] { new Dictionary<string, object?> { ["type"] = "bind", ["source"] = "/srv/arr/" + x.Item1, ["target"] = "/config" } },
        }),
        ["networks"] = new Dictionary<string, object?> { ["proxy"] = new Dictionary<string, object?> { ["name"] = "proxy", ["external"] = true } },
    });

    /// <summary>The same with one thing no exception can allow: the network of another container.</summary>
    private static readonly string HardConfig = ArrConfig.Replace("\"name\":\"arr\"", "\"name\":\"hard\"").Replace("\"container_name\":\"radarr\"", "\"container_name\":\"radarr\",\"network_mode\":\"container:other\"");

    private const string Edge = "registry.example.com/edge/web";

    private static readonly NewException[] EdgeGrants =
    [
        new("edge", "bind_mount", "/srv/edge/data", "/data", false, false, "the data of the proxy", Edge), new("edge", "cap_add", "NET_ADMIN", "", false, false, "", Edge), new("edge", "port", "80", "", false, false, "", Edge),
    ];

    private static void KeepsItsBudget(string url, HttpResponseMessage response)
    {
        var counts = Counts().Match(response.Headers.GetValues("X-Base-Counts").Single());
        var budget = Budget().Match(response.Headers.GetValues("X-Base-Budget").Single());
        Assert.True(counts.Success && budget.Success, url);
        Assert.True(int.Parse(counts.Groups[1].Value) <= int.Parse(budget.Groups[1].Value), $"{url}: {counts.Groups[1]} service calls, budget {budget.Groups[1]}");
        Assert.True(int.Parse(counts.Groups[2].Value) <= int.Parse(budget.Groups[2].Value), $"{url}: {counts.Groups[2]} trips, budget {budget.Groups[2]}");
        Assert.True(int.Parse(counts.Groups[4].Value) <= int.Parse(budget.Groups[3].Value) * 1000, $"{url}: {counts.Groups[4]} bytes, budget {budget.Groups[3]} kB");
    }

    [Fact]
    public async Task No_AI_and_no_key_grants_or_removes_an_exception_and_the_services_are_no_tools()
    {
        await using var rig = await StartAsync();
        var grant = rig.Service<GrantException>();
        var remove = rig.Service<RemoveException>();
        foreach (var type in new[] { typeof(GrantException), typeof(RemoveException) })
            Assert.NotNull(type.GetCustomAttributes(typeof(NoToolAttribute), false).SingleOrDefault());
        Assert.True(Base.Service.ToolMarks.IsTool(typeof(ReadExceptions)));          // reading is harmless; only granting and removing are the owner's
        Assert.Equal("docker.write", grant.Info.Permission);
        Assert.Equal("docker.write", remove.Info.Permission);

        // the framework refuses a write that is not a person's session (auth.none) before the service looks; the service's own check (person_only) stands behind it
        foreach (var via in new[] { Via.Token, Via.Hub, Via.Rule })
            Assert.Contains((await rig.RunAsync(grant, EdgeGrants[0], via)).Error!.Code, new[] { "person_only", "auth.none" });
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stack_exceptions", default));
        var made = await rig.RunAsync(grant, EdgeGrants[0]);
        Assert.True(made.Ok);
        foreach (var via in new[] { Via.Token, Via.Hub, Via.Rule })
            Assert.Contains((await rig.RunAsync(remove, new ExceptionId(made.Value.Id), via)).Error!.Code, new[] { "person_only", "auth.none" });
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stack_exceptions", default));
        Assert.Equal("exception_exists", (await rig.RunAsync(grant, EdgeGrants[0])).Error!.Code);
        Assert.Equal("invalid", (await rig.RunAsync(grant, EdgeGrants[0] with { Kind = "nothing" })).Error!.Code);
        Assert.True((await rig.RunAsync(remove, new ExceptionId(made.Value.Id))).Ok);
        Assert.Equal("not_found", (await rig.RunAsync(remove, new ExceptionId(made.Value.Id))).Error!.Code);

        // the history tells who and what, both ways
        var lines = await rig.Db.QueryAsync("select who_kind, who_id, action, stack, target from history order by id", r => (r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)), default);
        Assert.Equal([("person", "Test Owner", "stack.exception_grant", "edge", "bind_mount /srv/edge/data -> /data rw for registry.example.com/edge/web"), ("person", "Test Owner", "stack.exception_remove", "edge", "bind_mount /srv/edge/data -> /data rw for registry.example.com/edge/web")], lines);
    }

    [Fact]
    public async Task A_caddy_like_stack_is_refused_until_the_owner_allows_each_thing_and_refused_again_after_a_removal()
    {
        await using var rig = await StartAsync();
        var (before, _) = await rig.GetAsync("/adopt/edge");
        Assert.Contains("Allow as an exception", before);                                                           // a button on each refusal
        Assert.Contains("/stacks/edge/exceptions/new?kind=bind_mount&amp;value=%2Fsrv%2Fedge%2Fdata&amp;target=%2Fdata&amp;image=registry.example.com%2Fedge%2Fweb&amp;from=adopt", before);
        Assert.Contains("Allow these exceptions and take over", before);                                           // everything is grantable: one click for all (decision 80)
        var seen = "0".PadLeft(32, '0');
        Assert.NotEqual(HttpStatusCode.SeeOther, (await rig.PostAsync("/adopt/edge", ("kind", "core"), ("note", ""), ("seen", seen))).Response.StatusCode);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));

        var ids = new List<Guid>();
        foreach (var g in EdgeGrants) ids.Add((await rig.RunAsync(rig.Service<GrantException>(), g)).Value.Id);

        var (after, _) = await rig.GetAsync("/adopt/edge");
        Assert.Contains("is allowed by an exception.", after);                                                      // shown as such
        Assert.DoesNotContain("Allow as an exception", after);
        Assert.Contains("name=\"seen\"", after);
        Assert.Contains("Allow as an exception", (await rig.GetAsync("/adopt/edge2")).Html);                       // another stack has no part in it

        var (_, response) = await rig.PostAsync("/adopt/edge", ("kind", "core"), ("note", ""), ("seen", SeenField().Match(after).Groups[1].Value));
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stacks where name = 'edge'", default));

        // a deploy looks at the same grants: the plan passes now, and fails its check once one is taken back
        Assert.True((await rig.RunAsync(rig.Service<PlanStackUpdate>(), new UpdateInput("edge"))).Ok);
        Assert.True((await rig.RunAsync(rig.Service<RemoveException>(), new ExceptionId(ids[0]))).Ok);
        var plan = await rig.RunAsync(rig.Service<PlanStackUpdate>(), new UpdateInput("edge"));
        Assert.Equal("unsafe_compose", plan.Error!.Code);
        Assert.Contains("web:bind_mount", plan.Error.Message);
    }

    [Fact]
    public async Task A_running_stack_with_many_refusals_is_taken_over_in_one_click_and_every_grant_is_recorded()
    {
        await using var rig = await StartAsync(("arr", ArrConfig));
        var (page, _) = await rig.GetAsync("/adopt/arr");
        Assert.Contains("Allow these exceptions and take over", page);
        Assert.Contains("The stack may read and write the folder /srv/arr/radarr", page);
        Assert.Contains("The stack may name a container sabnzbd", page);
        Assert.DoesNotContain("network proxy", page);                                                            // the shared network is no refusal
        Assert.DoesNotContain("A network named like a protected stack", page);
        var seen = SeenField().Match(page).Groups[1].Value;

        // without the click on the new button nothing is granted and nothing is taken over
        Assert.NotEqual(HttpStatusCode.SeeOther, (await rig.PostAsync("/adopt/arr", ("kind", "core"), ("note", ""), ("seen", seen))).Response.StatusCode);
        // an AI or a key cannot use it, the grants stay out
        var kind = new AdoptInput("arr", "core", "", seen, true);
        Assert.Contains((await rig.RunAsync(rig.Service<AdoptStackByPerson>(), kind, Via.Token)).Error!.Code, new[] { "person_only", "auth.none" });
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stack_exceptions", default));
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));
        Assert.Equal("changed", (await rig.RunAsync(rig.Service<AdoptStackByPerson>(), kind with { Seen = "0".PadLeft(32, '0') })).Error!.Code);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stack_exceptions", default));       // a refused take-over takes its grants back

        var (_, response) = await rig.PostAsync("/adopt/arr", ("kind", "core"), ("note", "the media stack"), ("seen", seen), ("with", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stacks where name = 'arr'", default));
        var grants = await rig.Db.QueryAsync("select kind, value from stack_exceptions where stack = 'arr' order by kind, value", r => r.GetString(0) + " " + r.GetString(1), default);
        Assert.Equal(["bind_mount /srv/arr/radarr", "bind_mount /srv/arr/sabnzbd", "bind_mount /srv/arr/sonarr", "container_name radarr", "container_name sabnzbd", "container_name sonarr"], grants);
        var lines = await rig.Db.QueryAsync("select action from history order by id", r => r.GetString(0), default);
        Assert.Equal(6, lines.Count(a => a == "stack.exception_grant"));
        Assert.Single(lines, "stack.adopt");
    }

    [Fact]
    public async Task A_refusal_no_exception_can_allow_still_blocks_the_one_click()
    {
        await using var rig = await StartAsync(("hard", HardConfig));
        var (page, _) = await rig.GetAsync("/adopt/hard");
        Assert.DoesNotContain("Allow these exceptions and take over", page);
        Assert.Contains("This stack cannot be taken over as it is.", page);
        var (_, response) = await rig.PostAsync("/adopt/hard", ("kind", "foreign"), ("note", ""), ("seen", "0".PadLeft(32, '0')), ("with", "1"));
        Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stack_exceptions", default));
        var seen = SeenField().Match((await rig.GetAsync("/adopt/hard")).Html).Groups[1].Value;
        Assert.Equal("", seen);                                                                                   // no form at all
    }

    private const string PlainConfig = "{\"name\":\"plain\",\"services\":{\"web\":{\"image\":\"registry.example.com/plain/web:1.0\"}}}";

    [Fact]
    public async Task Take_over_all_lists_what_it_takes_and_what_it_leaves_out_and_takes_exactly_those_one_by_one()
    {
        await using var rig = await StartAsync(("arr", ArrConfig), ("plain", PlainConfig), ("caddy", PlainConfig.Replace("\"plain\"", "\"caddy\"")), ("hard", HardConfig), ("secretive", PlainConfig.Replace("\"plain\"", "\"secretive\"")));
        // the settings beside the file of "secretive" cannot be read (a folder where the file should be)
        Directory.CreateDirectory(Path.Combine(rig.Root.FullName, "secretive", ".env"));

        var (list, _) = await rig.GetAsync("/adopt");
        Assert.Contains("href=\"/adopt/all\"", list);

        var (page, response) = await rig.GetAsync("/adopt/all");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        KeepsItsBudget("/adopt/all", response);
        var take = page[..page.IndexOf("Left out:", StringComparison.Ordinal)];
        var out_ = page[page.IndexOf("Left out:", StringComparison.Ordinal)..];
        foreach (var name in new[] { "plain", "edge", "edge2" }) Assert.Contains("<b>" + name + "</b>", take);
        Assert.Contains("cap_add NET_ADMIN", take);
        foreach (var name in new[] { "arr", "caddy", "docker-app", "hard", "secretive", "demo", "shop" }) { Assert.Contains("<b>" + name + "</b>", out_); Assert.DoesNotContain("<b>" + name + "</b>", take); }
        Assert.Contains("A core or protected stack", out_);
        Assert.Contains("no exception can allow", out_);
        Assert.Contains("settings file could not be read", out_);
        Assert.Contains("rebuilt, or its settings have no value", out_);                                          // demo and shop have no file to read (decision 148)
        Assert.Contains("To be taken over: 3", take);

        // neither the plan nor the take-over is a tool, and a key cannot take a stack over with its exceptions
        foreach (var type in new[] { typeof(ReadAdoptAll), typeof(AdoptStackByPerson) })
            Assert.NotNull(type.GetCustomAttributes(typeof(NoToolAttribute), false).SingleOrDefault());
        var edgeSeen = SeenField().Match((await rig.GetAsync("/adopt/edge")).Html).Groups[1].Value;
        Assert.Contains((await rig.RunAsync(rig.Service<AdoptStackByPerson>(), new AdoptInput("edge", "foreign", "", edgeSeen, true), Via.Token)).Error!.Code, new[] { "person_only", "auth.none" });
        Assert.Equal(0L, await rig.Db.ScalarAsync<long>("select count(*) from stacks", default));

        var fields = new List<(string, string)>();
        foreach (Match m in Regex.Matches(page, @"name=""(seen_[a-z0-9]+)"" value=""([0-9a-f]{32})""")) fields.Add((m.Groups[1].Value, m.Groups[2].Value));
        Assert.Equal(3, fields.Count);
        Assert.DoesNotContain(fields, f => f.Item1 is "seen_arr" or "seen_caddy" or "seen_hard" or "seen_secretive");
        // a stack whose fingerprint is wrong fails alone, the others go through
        fields[fields.FindIndex(f => f.Item1 == "seen_plain")] = ("seen_plain", "0".PadLeft(32, '0'));
                var (result, post) = await rig.PostAsync("/adopt/all", [.. fields]);
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Contains("Taken over: 2 of 3", result);
        Assert.Contains("The file changed after it was shown", result);
        var names = await rig.Db.QueryAsync("select name from stacks order by name", r => r.GetString(0), default);
        Assert.Equal(["edge", "edge2"], names);
        Assert.Equal(2, (await rig.Db.QueryAsync("select action from history", r => r.GetString(0), default)).Count(a => a == "stack.adopt"));
    }

    [Fact]
    public async Task Taking_an_exception_back_makes_the_next_look_refuse_it_again()
    {
        await using var rig = await StartAsync();
        var made = await rig.RunAsync(rig.Service<GrantException>(), new NewException("edge2", "cap_add", "NET_ADMIN", "", false, false, "", Edge));
        var (allowed, _) = await rig.GetAsync("/adopt/edge2");
        Assert.Contains("cap_add NET_ADMIN", allowed);
        Assert.DoesNotContain("A capability beyond the usual set cannot be added.", allowed);                      // allowed, so the rule's words are not shown
        Assert.True((await rig.RunAsync(rig.Service<RemoveException>(), new ExceptionId(made.Value.Id))).Ok);
        var (html, _) = await rig.GetAsync("/adopt/edge2");
        Assert.Contains("A capability beyond the usual set cannot be added.", html);
        Assert.DoesNotContain("is allowed by an exception.", html);
    }

    [Fact]
    public async Task The_pages_work_without_script_say_the_risk_in_a_sentence_and_keep_their_budgets()
    {
        await using var rig = await StartAsync();
        var ask = "/stacks/edge2/exceptions/new?kind=bind_mount&value=%2Fsrv%2Fx&target=%2Fh";
        var (page, response) = await rig.GetAsync(ask);
        KeepsItsBudget(ask, response);
        Assert.Contains("The stack may read and write the folder /srv/x of the machine (inside the container: /h).", page);
        Assert.Contains("A flaw in the program can then reach these files of the machine.", page);
        Assert.Contains("name=\"below\"", page);
        Assert.Contains("name=\"_token\"", page);
        foreach (var bad in new[] { "/stacks/edge2/exceptions/new", "/stacks/edge2/exceptions/new?kind=port&value=0", "/stacks/Bad%20Name/exceptions/new?kind=port&value=81", "/stacks/edge2/exceptions/new?kind=bind_mount&value=%2F&target=%2Fh" })
            Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync(bad)).Response.StatusCode);

        var (_, posted) = await rig.PostAsync("/stacks/edge2/exceptions/new", ("kind", "bind_mount"), ("value", "/srv/x"), ("target", "/h"), ("below", "1"), ("note", "needed for the data"), ("from", ""));
        Assert.Equal(HttpStatusCode.SeeOther, posted.StatusCode);
        Assert.Equal("/stacks/edge2?tab=exceptions", posted.Headers.Location!.OriginalString);
        var row = (await rig.Db.QueryAsync("select stack, kind, value, target, read_only, below, granted_by, note from stack_exceptions", r => (r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.GetBoolean(5), r.GetString(6), r.GetString(7)), default)).Single();
        Assert.Equal(("edge2", "bind_mount", "/srv/x", "/h", false, true, "Test Owner", "needed for the data"), row);

        var (_, fromAdopt) = await rig.PostAsync("/stacks/edge2/exceptions/new", ("kind", "port"), ("value", "80"), ("target", ""), ("note", ""), ("from", "adopt"));
        Assert.Equal("/adopt/edge2", fromAdopt.Headers.Location!.OriginalString);
        var (again, failed) = await rig.PostAsync("/stacks/edge2/exceptions/new?kind=port&value=80", ("kind", "port"), ("value", "80"), ("target", ""), ("note", ""), ("from", ""));
        Assert.NotEqual(HttpStatusCode.SeeOther, failed.StatusCode);
        Assert.Contains("already allowed", again);

        // the stack's tab lists them with the sentence and a way to take each back
        // the old tab is the exceptions card of the editor now (a person who writes is led there); the card itself is the editor's page, tested with a kept stack
        var list = "/stacks/edge2?tab=exceptions";
        var tabResponse = (await rig.GetAsync(list)).Response;
        Assert.Equal(HttpStatusCode.SeeOther, tabResponse.StatusCode);
        Assert.Equal("/stacks/edge2/edit#exceptions", tabResponse.Headers.Location!.OriginalString);
        var id = (await rig.Db.QueryAsync("select id from stack_exceptions where kind = 'port'", r => r.GetGuid(0), default)).Single().ToString("N");

        var remove = $"/stacks/edge2/exceptions/{id}/remove";
        var (question, questionResponse) = await rig.GetAsync(remove);
        KeepsItsBudget(remove, questionResponse);
        Assert.Contains("The stack may publish the port 80 of the machine.", question);
        Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync("/stacks/edge2/exceptions/" + Guid.NewGuid().ToString("N") + "/remove")).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rig.GetAsync("/stacks/edge/exceptions/" + id + "/remove")).Response.StatusCode);      // an exception of another stack is not found here
        var (_, wrong) = await rig.PostAsync("/stacks/edge/exceptions/" + id + "/remove");      // a POST names the stack too: another stack's exception is not removed
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stack_exceptions where kind = 'port'", default));
        var (_, gone) = await rig.PostAsync(remove);
        Assert.Equal(HttpStatusCode.SeeOther, gone.StatusCode);
        Assert.Equal(1L, await rig.Db.ScalarAsync<long>("select count(*) from stack_exceptions", default));
    }
}
