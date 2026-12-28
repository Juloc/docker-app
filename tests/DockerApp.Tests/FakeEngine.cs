using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DockerApp.Tests;

/// <summary>
/// A stand-in for the Docker Engine on a unix socket (Kestrel, HTTP/1.1): it answers the calls the app makes from made-up containers in memory and records every request line. The machine it pretends to be: a stack "demo" of
/// two containers, a stack "shop" that is stopped, the core's "caddy", the app's own project "docker-app" (its short id is <see cref="SelfId"/>, which a test hands to the app as <c>DOCKER_SELF_ID</c>), a container that is not
/// shown (no label) and one whose name is no plain name. A start or a stop changes the state it reports. Made-up data only; what a test wants to change is a property.
/// </summary>
internal sealed class FakeEngine : IAsyncDisposable
{
    private sealed record Box(int N, string Name, Dictionary<string, string> Labels, string Image, int ImageN, string State, string? Health);

    private readonly WebApplication _app;
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("fakeengine");
    private readonly Dictionary<int, string> _state = [];
    private readonly Dictionary<int, Box> _boxes;

    public string Path { get; }

    /// <summary>The volumes of the machine by name (mutable: a delete removes, a create adds). "demo_data" is mounted by a container; "orphan" is not.</summary>
    private readonly Dictionary<string, Dictionary<string, string>> _volumes = new() { ["demo_data"] = new() { ["com.docker.compose.project"] = "demo" }, ["orphan"] = [] };

    /// <summary>A network of the machine (decision 87): its driver, address range, whether it is internal, its Compose project label and the numbers of the containers on it.</summary>
    public sealed record Net(string Name, string Driver, string? Subnet, bool Internal, string? Project, int[] Members);

    private readonly List<Net> _nets =
    [
        new("bridge", "bridge", "172.17.0.0/16", false, null, []), new("host", "host", null, false, null, []), new("none", "null", null, false, null, []),
        new("demo_default", "bridge", "172.18.1.0/24", false, "demo", [1, 2]), new("db-intern", "bridge", "172.18.9.0/24", true, null, [2]), new("shop_default", "bridge", "172.18.2.0/24", false, "shop", []),
        new("docker-app_default", "bridge", "172.18.3.0/24", false, "docker-app", [4]), new("caddy_default", "bridge", "172.18.4.0/24", false, "caddy", [5]),
    ];

    /// <summary>The names of the networks now.</summary>
    public string[] NetworkNames() { lock (_nets) return [.. _nets.Select(n => n.Name)]; }

    public bool HasNetworkNamed(string name) { lock (_nets) return _nets.Any(n => n.Name == name); }

    public Net? NetworkOf(string name) { lock (_nets) return _nets.FirstOrDefault(n => n.Name == name); }

    /// <summary>A network a test adds (nothing on it unless <paramref name="members"/> says).</summary>
    public void AddNetwork(string name, bool isInternal = false, params int[] members) { lock (_nets) _nets.Add(new(name, "bridge", "172.30.0.0/24", isInternal, null, members)); }

    private static string NetworkId(string name) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("network-" + name))).ToLowerInvariant();

    /// <summary>A helper container of a copy: what it was made with, and its exit code once it ran.</summary>
    public sealed record Helper(string Id, string Name, string Image, string[] Cmd, (string Type, string Source, string Target, bool ReadOnly)[] Mounts, bool NoNetwork, bool ReadonlyRootfs, int? Exit, Dictionary<string, string>? Labels = null, long Memory = 0, int Pids = 0, (string Target, long Size)[]? Tmpfs = null);

    /// <summary>What each bind mount of a helper held when the helper started: its target, whether it was read-only, and the names of the files in it.</summary>
    public sealed record HelperView(string Image, string Target, bool ReadOnly, string[] Files);

    public List<HelperView> Views { get; } = [];

    /// <summary>The next volume archive is made while a file changes: tar exits 1, the archive stays, the marker file says so.</summary>
    public bool TarChanged { get; set; }

    private readonly Dictionary<string, Helper> _helpers = [];
    private bool _pulled;

    /// <summary>The helpers made so far (a removed one stays in the list, with the call that removed it in <see cref="Seen"/>).</summary>
    public List<Helper> Made { get; } = [];

    /// <summary>The files helpers put into volumes: "volume/name" to the text and the owner they were given.</summary>
    public Dictionary<string, (string Text, string Owner)> Files { get; } = [];

    /// <summary>When set, a helper container ends with exit code 1 and writes nothing.</summary>
    public bool HelperFails { get; set; }

    private readonly Dictionary<string, (string[] Env, string WorkingDir)> _configs = [];

    /// <summary>Puts an image (a reference as the app asks for it, <c>name@sha256:...</c>) on the machine with its own environment and working folder (<c>Config.Env</c>, <c>Config.WorkingDir</c>). An image that was not put here is not on the machine until a pull; a pulled one has no environment and no working folder.</summary>
    public void SetImageConfig(string reference, string[] env, string workingDir) { lock (_configs) _configs[reference] = (env, workingDir); }

    /// <summary>The references that were pulled (name@tag), in order.</summary>
    public List<string> Pulled { get; } = [];

    /// <summary>When set, the busybox image is already on the machine (no pull).</summary>
    public bool ImageThere { get => _pulled; set => _pulled = value; }

    /// <summary>The size the machine says the volume "orphan" has (-1: not known).</summary>
    public long OrphanSize { get; set; } = -1;

    /// <summary>The names of the volumes now.</summary>
    /// <summary>The volumes a delete refuses as in use (a container mounts them); a test of the way back with data empties it, as `docker compose down` would.</summary>
    public HashSet<string> VolumesInUse { get; } = ["demo_data"];

    public string[] VolumeNames() { lock (_volumes) return [.. _volumes.Keys.Order(StringComparer.Ordinal)]; }

    public Dictionary<string, string> VolumeLabels(string name) { lock (_volumes) return new(_volumes[name]); }

    public bool HasVolume(string name) { lock (_volumes) return _volumes.ContainsKey(name); }

    /// <summary>Makes a volume a test needs (a file of a restore lands in it).</summary>
    public void AddVolume(string name) { lock (_volumes) _volumes[name] = []; }

    /// <summary>A volume with the labels Compose gives it.</summary>
    public void AddVolume(string name, string project, string key) { lock (_volumes) _volumes[name] = new() { ["com.docker.compose.project"] = project, ["com.docker.compose.volume"] = key }; }

    /// <summary>The names of the containers still on the machine.</summary>
    public bool HasContainer(string name) => _boxes.Values.Any(b => b.Name == name);

    /// <summary>Sets one label on every container of a project (where its file is, for example).</summary>
    public void LabelAll(string project, string name, string value) { foreach (var b in _boxes.Values.Where(b => b.Labels.GetValueOrDefault("com.docker.compose.project") == project)) b.Labels[name] = value; }

    /// <summary>Takes the containers of a Compose project away (what a real <c>compose down</c> does).</summary>
    public void RemoveProject(string project) { foreach (var n in _boxes.Where(b => b.Value.Labels.GetValueOrDefault("com.docker.compose.project") == project).Select(b => b.Key).ToList()) _boxes.Remove(n); }

    /// <summary>
    /// What the next connections to the events stream say, one script each (lines of JSON; <see cref="Hold"/> keeps the stream open until the client goes; a script that ends closes the stream). With no script the stream says one old
    /// <c>die</c> of demo-web-1 and a line that is no JSON.
    /// </summary>
    public System.Collections.Concurrent.ConcurrentQueue<string[]> EventScripts { get; } = new();
    public const string Hold = "<hold>";
    private int _eventConnections;
    private readonly List<string> _eventSince = [];

    /// <summary>How often the events stream was opened, and the <c>since</c> of each.</summary>
    public int EventConnections => Volatile.Read(ref _eventConnections);
    public string[] EventSinces() { lock (_eventSince) return [.. _eventSince]; }

    /// <summary>One line of the events stream for a container of a Compose project (made-up): the action ("die", "kill", "oom", "health_status: unhealthy"), the container's name and number, the second, the exit code of a die.</summary>
    public static string Event(string action, string name, int n, DateTimeOffset at, string project = "demo", int? exit = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Type"] = "container", ["Action"] = action, ["time"] = at.ToUnixTimeSeconds(),
            ["Actor"] = new Dictionary<string, object> { ["ID"] = ContainerId(n), ["Attributes"] = new Dictionary<string, string>(new[] { KeyValuePair.Create("name", name), KeyValuePair.Create("com.docker.compose.project", project) }.Concat(exit is { } e ? [KeyValuePair.Create("exitCode", e.ToString())] : [])) },
        });

    /// <summary>Every request, as "METHOD /path?query", in order.</summary>
    public List<string> Seen { get; } = [];

    /// <summary>When set, a start or a stop is answered with a failure (500).</summary>
    public bool RefuseWrites { get; set; }

    /// <summary>The health of the demo stack's web container ("healthy", "unhealthy").</summary>
    public string Health { get; set; } = "healthy";

    /// <summary>A pause before a start or a stop is answered, so a test can look at the job while it runs.</summary>
    public TimeSpan WriteDelay { get; set; }

    /// <summary>The API version the engine says it speaks.</summary>
    public string ApiVersion { get; set; } = "1.52";

    /// <summary>What /info answers: a size over the app's cap, or something that is no JSON.</summary>
    public bool Oversize { get; set; }
    public bool Garbage { get; set; }

    /// <summary>The number of lines of a log (the error line comes after them).</summary>
    public int LogLines { get; set; } = 1;

    /// <summary>Text added to every line of a log, so a few lines are over the byte cap.</summary>
    public string LogPad { get; set; } = "";

    /// <summary>A line that the log of every container ends with (before the error line), to see what a tool does with a secret in a log.</summary>
    public string? LogExtra { get; set; }

    /// <summary>A container with a terminal sends plain text instead of frames.</summary>
    public bool PlainLogs { get; set; }

    /// <summary>A value of the demo containers' environment that must never reach a page.</summary>
    public const string Secret = "hunter2-not-a-real-secret";

    public static string ContainerId(int n) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("container-" + n))).ToLowerInvariant();
    public static string ImageId(int n) => "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("image-" + n))).ToLowerInvariant();
    public static string Digest(int n) => "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("digest-" + n))).ToLowerInvariant();

    /// <summary>The short id of the app's own container in this machine.</summary>
    /// <summary>The environment lines a test gives one added container (by name); without it the clean container has its three.</summary>
    public Dictionary<string, string[]> EnvOf { get; } = [];

    /// <summary>The volume mounts a test gives one added container (by name): the volume's name and where it is mounted.</summary>
    public Dictionary<string, (string Volume, string Target, string? Subpath, bool ReadOnly)[]> MountsOf { get; } = [];

    /// <summary>The networks a test puts a container on (by its name), each with the names it answers to there (<c>Aliases</c>, <c>DNSNames</c>).</summary>
    public Dictionary<string, Dictionary<string, string[]>> NamesOn { get; } = [];

    /// <summary>Folders of the machine a container holds, beside the volumes of <see cref="MountsOf"/>.</summary>
    public Dictionary<string, (string Source, string Target, bool ReadOnly)[]> BindsOf { get; } = [];

    /// <summary>Containers (by name) that exit again whenever they are started or restarted: they never come back.</summary>
    public HashSet<string> StaysDown { get; } = [];

    public static string SelfId => ContainerId(4)[..12];

    private static Dictionary<string, string> Compose(string project, string service, string? depends = null)
    {
        var labels = new Dictionary<string, string> { ["com.docker.compose.project"] = project, ["com.docker.compose.service"] = service, ["secret.label"] = "left-out" };      // a label the app does not read
        if (depends is not null) labels["com.docker.compose.depends_on"] = depends;
        return labels;
    }

    /// <summary>A project of one container that a test adds to the machine (a clean one: one environment secret, one named volume of its own, one port on this machine only). Its project label and any extra labels are the test's; the number starts at 100.</summary>
    public string AddProject(string project, string service, string state, Dictionary<string, string>? extra = null, string? image = null)
    {
        var n = 100 + _boxes.Count;
        var labels = Compose(project, service);
        labels.Remove("secret.label");
        foreach (var (k, v) in extra ?? []) labels[k] = v;
        var name = project + "-" + service + "-1";
        _boxes[n] = new Box(n, name, labels, image ?? "registry.example.com/" + project + "/" + service + ":1.0", n, state, null);
        lock (_state) _state[n] = state;
        return name;
    }

    /// <summary>A loose container of the family (it has the app's label and no Compose project, so it is in the stack "apps"); the number starts at 100.</summary>
    public string AddLoose(string name, string app, string state = "running")
    {
        var n = 100 + _boxes.Count;
        _boxes[n] = new Box(n, name, new Dictionary<string, string> { ["io.julos.kind"] = "app", ["io.julos.app"] = app }, "registry.example.com/" + app + ":1.0", n, state, null);
        lock (_state) _state[n] = state;
        return name;
    }

    /// <summary>A running container that belongs to no Compose project (made by hand), with the volume mounts a test gives it through <see cref="MountsOf"/>.</summary>
    public string AddPlain(string name, string image)
    {
        var n = 100 + _boxes.Count;
        _boxes[n] = new Box(n, name, [], image, n, "running", null);
        lock (_state) _state[n] = "running";
        return name;
    }

    public FakeEngine()
    {
        _boxes = new[]
        {
            new Box(1, "demo-web-1", Compose("demo", "web", "db:service_started:false"), "registry.example.com/demo/web:1.0", 1, "running", "web"),
            new Box(2, "demo-db-1", Compose("demo", "db"), "postgres:18", 2, "running", "healthy"),
            new Box(3, "shop-api-1", Compose("shop", "api"), "registry.example.com/shop/api:2.0", 3, "exited", null),
            new Box(4, "docker-app-app-1", Compose("docker-app", "app"), "registry.example.com/docker-app:1", 4, "running", "healthy"),
            new Box(5, "caddy-caddy-1", Compose("caddy", "caddy"), "caddy:2", 5, "running", null),
            new Box(6, "hand-made", [], "alpine:3", 6, "running", null),
            new Box(7, "bad name;x", Compose("demo", "x"), "alpine:3", 6, "running", null),
        }.ToDictionary(b => b.N);
        foreach (var b in _boxes.Values) _state[b.N] = b.State;
        foreach (var n in _boxes.Values.Select(b => b.ImageN).Distinct()) _imgs[ImageId(n)] = ([ "x/y:" + n ], 1000 * n);
        _imgs[DanglingId] = ([], 5000);
        Path = System.IO.Path.Combine(_dir.FullName, "docker.sock");
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.ListenUnixSocket(Path, listen => listen.Use(TakeExecStarts)));
        _app = builder.Build();
        _app.Run(Handle);
        _app.Start();
    }


    // ---- the terminal of slice 9: an exec in a running container whose shell echoes what it gets

    /// <summary>An exec the app made: its container, the command and whether it asked for a terminal.</summary>
    public sealed record Exec(string Id, string Container, string[] Cmd, bool Tty);

    private readonly Dictionary<string, Exec> _execs = [];
    private readonly Dictionary<string, (bool Running, int Exit)> _execState = [];
    private readonly List<(string Id, int Rows, int Cols)> _resizes = [];
    private readonly System.Text.StringBuilder _execInput = new();
    private int _execStarts;

    /// <summary>What the shell of an exec says first (a prompt), and after each line.</summary>
    public string Prompt { get; set; } = "demo$ ";

    /// <summary>The execs made so far, in order.</summary>
    public Exec[] Execs() { lock (_execs) return [.. _execs.Values]; }

    /// <summary>How many times an exec was started (attached).</summary>
    public int ExecStarts => Volatile.Read(ref _execStarts);

    /// <summary>What the shells got, as text, in order (every exec together).</summary>
    public string ExecInput() { lock (_execInput) return _execInput.ToString(); }

    public (string Id, int Rows, int Cols)[] Resizes() { lock (_resizes) return [.. _resizes]; }

    /// <summary>Whether the shells of the execs still run (a test waits for the end that its close made).</summary>
    public bool AnyShellRuns() { lock (_execState) return _execState.Values.Any(s => s.Running); }

    /// <summary>When set, starting an exec is answered with a failure (500).</summary>
    public bool ExecStartFails { get; set; }

    /// <summary>
    /// An exec's start is a hijacked connection: the client sends a request WITH a body (Docker's client does, and its daemon allows it) and a <c>Connection: Upgrade</c>, which Kestrel does not upgrade. So this stand-in takes the connection
    /// before Kestrel's HTTP: a first line that is the start of an exec is answered here, with <c>101</c>, and then the shell runs on the raw pipes; every other request is handed on untouched.
    /// </summary>
    private ConnectionDelegate TakeExecStarts(ConnectionDelegate next) => async ctx =>
    {
        var reader = ctx.Transport.Input;
        string? line = null;
        while (true)
        {
            var read = await reader.ReadAsync();
            var buffer = read.Buffer;
            var text = Encoding.ASCII.GetString(buffer.Slice(0, Math.Min(buffer.Length, 256)).ToArray());
            var end = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (end >= 0 || read.IsCompleted || buffer.Length >= 256)
            {
                if (end >= 0) line = text[..end];
                reader.AdvanceTo(buffer.Start);                      // nothing consumed or examined: whoever reads next gets the same bytes
                break;
            }
            reader.AdvanceTo(buffer.Start, buffer.End);              // not a whole line yet: wait for more
        }
        var m = line is null ? null : System.Text.RegularExpressions.Regex.Match(line, @"^POST /v1\.47/exec/([0-9a-f]{64})/start HTTP/1\.1$");
        if (m is not { Success: true }) { await next(ctx); return; }
        // consume the head and the body that follows it
        var head = new StringBuilder();
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await reader.ReadAsync();
            var one = read.Buffer.Slice(0, 1).ToArray();
            head.Append((char)one[0]);
            reader.AdvanceTo(read.Buffer.GetPosition(1));
        }
        var length = int.Parse(System.Text.RegularExpressions.Regex.Match(head.ToString(), @"Content-Length: (\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value);
        while (length > 0)
        {
            var read = await reader.ReadAsync();
            var take = (int)Math.Min(length, read.Buffer.Length);
            reader.AdvanceTo(read.Buffer.GetPosition(take));
            length -= take;
        }
        var id = m.Groups[1].Value;
        lock (Seen) Seen.Add("POST /v1.47/exec/" + id + "/start");
        bool known;
        lock (_execs) known = _execs.ContainsKey(id);
        var output = ctx.Transport.Output;
        if (!known || ExecStartFails)
        {
            await output.WriteAsync(Encoding.ASCII.GetBytes(known ? "HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\n\r\n" : "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n"));
            return;
        }
        await output.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 101 UPGRADED\r\nContent-Type: application/vnd.docker.raw-stream\r\nConnection: Upgrade\r\nUpgrade: tcp\r\n\r\n"));
        await ShellAsync(ctx, id);
    };

    private async Task ShellAsync(ConnectionContext ctx, string id)
    {
        lock (_execState) _execState[id] = (true, 0);
        Interlocked.Increment(ref _execStarts);
        var reader = ctx.Transport.Input;
        var output = ctx.Transport.Output;
        var line = new StringBuilder();
        var exit = 0;
        try
        {
            await output.WriteAsync(Encoding.UTF8.GetBytes(Prompt));
            while (true)
            {
                var read = await reader.ReadAsync();
                var text = Encoding.UTF8.GetString(read.Buffer.ToArray());
                reader.AdvanceTo(read.Buffer.End);
                if (text.Length == 0 && read.IsCompleted) break;
                lock (_execInput) _execInput.Append(text);
                var reply = new StringBuilder();
                foreach (var ch in text)
                {
                    if (ch == '\u0003') { line.Clear(); reply.Append("^C\r\n").Append(Prompt); continue; }
                    if (ch != '\r') { line.Append(ch); reply.Append(ch); continue; }
                    var typed = line.ToString();
                    line.Clear();
                    reply.Append("\r\n");
                    if (typed == "exit") { exit = 3; await output.WriteAsync(Encoding.UTF8.GetBytes(reply.ToString())); return; }
                    if (typed == "big") reply.Append(string.Concat(Enumerable.Range(0, 40_000).Select(i => "line " + i + " xxxxxxxxxx\r\n")));
                    else if (typed == "colors") reply.Append("\u001b[31mred\u001b[0m and \u001b[1;32mgreen\u001b[0m\r\n");
                    else if (typed.Length > 0) reply.Append("got: ").Append(typed).Append("\r\n");
                    reply.Append(Prompt);
                }
                await output.WriteAsync(Encoding.UTF8.GetBytes(reply.ToString()));
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        finally { lock (_execState) _execState[id] = (false, exit); }
    }

    public string[] Requests() { lock (Seen) return [.. Seen]; }

    /// <summary>The requests that change something (the POSTs).</summary>
    public string[] Writes() => [.. Requests().Where(r => r.StartsWith("POST"))];

    public void Clear() { lock (Seen) Seen.Clear(); }

    public string StateOf(string name) { lock (_state) return _state[_boxes.Values.First(b => b.Name == name).N]; }

    // ---- the answers

    private string StateNow(Box b) { lock (_state) return _state[b.N]; }

    private string? HealthOf(Box b) => b.Health == "web" ? Health : b.Health;

    private readonly Dictionary<string, string> _images = [];

    /// <summary>The images of the machine by id: their tags (mutable: a removal of a tag takes it away) and their size. The ones the containers are made from, one without a tag (<see cref="DanglingId"/>), and with <see cref="ExtraImages"/> two more: an unused one with a tag and an unused one with two tags.</summary>
    private readonly Dictionary<string, (List<string> Tags, long Size)> _imgs = [];

    public static string DanglingId => ImageId(99);
    public static string UnusedId => ImageId(77);
    public static string TwoTagsId => ImageId(78);

    private bool _extra;

    /// <summary>When set, two more unused images are on the machine (a tagged one, and one with two tags).</summary>
    public bool ExtraImages
    {
        get => _extra;
        set
        {
            _extra = value;
            lock (_imgs)
            {
                if (value) { _imgs[UnusedId] = (["unused/old:1"], 300); _imgs[TwoTagsId] = (["multi/app:1", "multi/app:latest"], 400); }
                else { _imgs.Remove(UnusedId); _imgs.Remove(TwoTagsId); }
            }
        }
    }

    /// <summary>The bytes of the build cache that no build uses (a prune takes it away and says so).</summary>
    public long CacheBytes { get; set; }

    /// <summary>When set, a pull is answered with an error in the stream.</summary>
    public bool PullFails { get; set; }

    /// <summary>An image a test puts on the machine (nothing uses it).</summary>
    public void AddImage(string name, long size) { lock (_imgs) _imgs[ImageId(1000 + _imgs.Count)] = ([name], size); }

    public string[] ImageTags(string id) { lock (_imgs) return _imgs.TryGetValue(id, out var i) ? [.. i.Tags] : []; }

    public bool HasImage(string id) { lock (_imgs) return _imgs.ContainsKey(id); }

    /// <summary>What a container runs now: the image its box was made with, or the one a stand-in <c>docker compose up</c> put there (POST /_fake/image, not counted as a request).</summary>
    private string ImageOf(Box b) { lock (_images) return _images.GetValueOrDefault(b.Name, b.Image); }

    /// <summary>The image a container runs now, from a test.</summary>
    public string ImageNow(string container) => ImageOf(_boxes.Values.First(b => b.Name == container));

    /// <summary>The same, from a test. A container that gets a <see cref="BrokenImages"/> image restarts again and again; one that restarted and gets another image runs.</summary>
    public void SetImage(string container, string image)
    {
        lock (_images) _images[container] = image;
        var box = _boxes.Values.FirstOrDefault(b => b.Name == container);
        if (box is null) return;
        if (BrokenImages.Contains(image)) SetState(container, "restarting");
        else if (StateNow(box) == "restarting") SetState(container, "running");
    }

    /// <summary>Images that never start.</summary>
    public HashSet<string> BrokenImages { get; } = [];

    public void SetState(string container, string state) { lock (_state) _state[_boxes.Values.First(b => b.Name == container).N] = state; }

    private object Summary(Box b) => new { Id = ContainerId(b.N), Names = new[] { "/" + b.Name }, Labels = b.Labels, State = StateNow(b), Image = ImageOf(b), ImageID = ImageId(b.ImageN) };

    /// <summary>Further fields a test puts into the inspect of a container (by its name): of <c>HostConfig</c> and of <c>Config</c>.</summary>
    public Dictionary<string, Dictionary<string, object?>> HostOf { get; } = [];

    public Dictionary<string, Dictionary<string, object?>> ConfigOf { get; } = [];

    private object Inspect(Box b)
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(Plainly(b))!.AsObject();
        foreach (var (section, extra) in new[] { ("HostConfig", HostOf), ("Config", ConfigOf) })
            if (extra.TryGetValue(b.Name, out var fields))
                foreach (var (name, value) in fields) node[section]![name] = System.Text.Json.JsonSerializer.SerializeToNode(value);
        return node;
    }

    private object Plainly(Box b)
    {
        var state = StateNow(b);
        var clean = b.N >= 100;
        var project = b.Labels.GetValueOrDefault("com.docker.compose.project", "x");
        return new
        {
            Id = ContainerId(b.N), Name = "/" + b.Name, Image = ImageId(b.ImageN), RestartCount = 0, Created = "2026-12-01T10:00:00Z",
            Config = new
            {
                Image = ImageOf(b), Labels = b.Labels, Env = clean ? EnvOf.GetValueOrDefault(b.Name) ?? new[] { "TOKEN=" + Secret, "MODE=prod", "PATH=/usr/bin" } : new[] { "SECRET=" + Secret, "DB_HOST=postgres-host-value", "EMPTY" }, User = clean ? "" : "1000:1000",
                Healthcheck = clean ? null : new { Test = new[] { "CMD-SHELL", "curl -f http://localhost/health" }, Interval = 30_000_000_000L, Timeout = 5_000_000_000L, Retries = 3 },
            },
            State = new { Status = state, Running = state is "running" or "paused", Paused = state == "paused", ExitCode = 0, OOMKilled = false, StartedAt = state is "running" or "paused" ? DateTimeOffset.UtcNow.AddMinutes(-5).ToString("o") : "0001-01-01T00:00:00Z", Health = HealthOf(b) is { } h ? new { Status = h } : null },
            HostConfig = new
            {
                Mounts = MountsOf.TryGetValue(b.Name, out var asked) ? asked.Select(m => (object)new { Type = "volume", Source = m.Volume, Target = m.Target, ReadOnly = m.ReadOnly, VolumeOptions = m.Subpath is null ? null : new { Subpath = m.Subpath } }).Concat((BindsOf.GetValueOrDefault(b.Name) ?? []).Select(m => (object)new { Type = "bind", Source = m.Source, Target = m.Target, ReadOnly = m.ReadOnly })).ToArray() : null,
                RestartPolicy = new { Name = clean ? "unless-stopped" : "always" }, NetworkMode = clean ? project + "_default" : "demo_default", Privileged = false, CapAdd = clean ? Array.Empty<string>() : new[] { "NET_ADMIN" },
                PortBindings = clean ? new Dictionary<string, object[]> { ["80/tcp"] = [new { HostIp = "127.0.0.1", HostPort = "8081" }] } : b.N == 1 ? new Dictionary<string, object[]> { ["8080/tcp"] = [new { HostIp = "", HostPort = "18080" }], ["53/udp"] = [new { HostIp = "127.0.0.1", HostPort = "5353" }] } : [],
            },
            Mounts = MountsOf.TryGetValue(b.Name, out var given)
                ? given.Select(m => (object)new { Type = "volume", Name = m.Volume, Source = "/var/lib/docker/volumes/" + m.Volume + "/_data", Destination = m.Target, RW = !m.ReadOnly }).Concat((BindsOf.GetValueOrDefault(b.Name) ?? []).Select(m => (object)new { Type = "bind", Source = m.Source, Destination = m.Target, RW = !m.ReadOnly })).ToArray()
                : clean
                ? new object[] { new { Type = "volume", Name = project + "_data", Source = "/var/lib/docker/volumes/" + project + "_data/_data", Destination = "/data", RW = true } }
                : b.N == 1
                ? new object[] { new { Type = "volume", Name = "demo_data", Source = "/var/lib/docker/volumes/demo_data/_data", Destination = "/data", RW = true }, new { Type = "bind", Source = "/srv/config", Destination = "/config", RW = false } }
                : [],
            NetworkSettings = new { Networks = NamesOn.TryGetValue(b.Name, out var on)
                ? on.ToDictionary(n => n.Key, n => (object)new { IPAddress = "172.18.0.2", Aliases = n.Value, DNSNames = n.Value })
                : new Dictionary<string, object> { [clean ? project + "_default" : "demo_default"] = new { IPAddress = "172.18.0.2" } } },
        };
    }

    private object Stats(Box b) => new
    {
        cpu_stats = new { cpu_usage = new { total_usage = 1_100_000L }, system_cpu_usage = 11_000_000L, online_cpus = 4 },
        precpu_stats = new { cpu_usage = new { total_usage = b.N == 1 ? 1_000_000L : 1_090_000L }, system_cpu_usage = 10_000_000L, online_cpus = 4 },
        memory_stats = new { usage = 300L << 20, limit = 1L << 30, stats = new { inactive_file = 100L << 20 } },
        networks = new { eth0 = new { rx_bytes = 1000 * b.N, tx_bytes = 500 * b.N } },
        blkio_stats = new { io_service_bytes_recursive = new object[] { new { op = "read", value = 4096 * b.N }, new { op = "Write", value = 1024 * b.N } } },
    };

    private static byte[] Frame(int stream, string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var frame = new byte[8 + data.Length];
        frame[0] = (byte)stream;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(4), (uint)data.Length);
        data.CopyTo(frame, 8);
        return frame;
    }

    private (string[] Tags, long Size)? ImageOf(string id)
    {
        lock (_imgs) return _imgs.TryGetValue(id, out var known) ? (known.Tags.ToArray(), known.Size) : null;
    }

    private byte[] Log(IEnumerable<(int Stream, string Text)> lines) => PlainLogs ? Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l.Text))) : [.. lines.SelectMany(l => Frame(l.Stream, l.Text))];

    private Box? Find(string idOrName) => _boxes.Values.FirstOrDefault(b => b.Name == idOrName || ContainerId(b.N) == idOrName || ContainerId(b.N).StartsWith(idOrName) && idOrName.Length >= 12);

    private static Task Json(HttpContext c, object body, int status = 200)
    {
        c.Response.StatusCode = status;
        c.Response.ContentType = "application/json";
        return c.Response.WriteAsync(JsonSerializer.Serialize(body));
    }

    private async Task Handle(HttpContext c)
    {
        if (c.Request.Method == "POST" && c.Request.Path == "/_fake/project") { AddProject(c.Request.Query["project"]!, c.Request.Query["service"]!, "running", image: c.Request.Query["image"]!); c.Response.StatusCode = 204; return; }
        if (c.Request.Method == "POST" && c.Request.Path == "/_fake/image") { SetImage(c.Request.Query["name"]!, c.Request.Query["image"]!); c.Response.StatusCode = 204; return; }
        var line = c.Request.Method + " " + c.Request.Path + c.Request.QueryString;
        lock (Seen) Seen.Add(line);
        var path = c.Request.Path.Value!;
        // only the version and the ping are asked without the pinned prefix; anything else without it is refused, as an engine refuses a client of another version
        if (path.StartsWith("/v1.47/", StringComparison.Ordinal)) path = path["/v1.47".Length..];
        else if (path is not ("/version" or "/_ping")) { await Json(c, new { message = "client version is not the pinned one" }, 400); return; }
        var parts = path.Trim('/').Split('/');
        var query = c.Request.Query;

        if (c.Request.Method == "GET")
        {
            switch (path)
            {
                case "/_ping": c.Response.ContentType = "text/plain"; await c.Response.WriteAsync("OK"); return;
                case "/version": await Json(c, new { Version = "29.1.0", ApiVersion, MinAPIVersion = "1.44", Os = "linux", Arch = "amd64" }); return;
                case "/info":
                    if (Oversize) { c.Response.ContentType = "application/json"; await c.Response.WriteAsync("{\"NCPU\":4,\"pad\":\"" + new string('x', 5 * 1024 * 1024) + "\"}"); return; }
                    if (Garbage) { await c.Response.WriteAsync("this is not json"); return; }
                    await Json(c, new { NCPU = 4, MemTotal = 8L << 30 });
                    return;
                case "/containers/json":
                    await Json(c, _boxes.Values.Where(b => query["all"] == "1" || StateNow(b) == "running").Select(Summary));
                    return;
                case "/images/json":
                    object[] list;
                    lock (_imgs) list = [.. _imgs.Select(i => (object)new { Id = i.Key, RepoTags = i.Value.Tags.Count == 0 ? null : i.Value.Tags.ToArray(), Size = i.Value.Size, Created = i.Key == DanglingId ? 1_700_000_100 : 1_700_000_000 })];
                    await Json(c, list);
                    return;
                case "/system/df":
                    object[] vols;
                    lock (_volumes) vols = [.. _volumes.Select(v => v.Key == "demo_data"
                        ? (object)new { Name = v.Key, Driver = "local", Mountpoint = "/var/lib/docker/volumes/demo_data/_data", Labels = v.Value, UsageData = new { Size = 4096, RefCount = 1 } }
                        : new { Name = v.Key, Driver = "local", Mountpoint = "", Labels = v.Value, UsageData = new { Size = v.Key == "orphan" ? OrphanSize : -1, RefCount = 0 } })];
                    object[] dfImages, dfContainers;
                    long layers;
                    lock (_imgs)
                    {
                        dfImages = [.. _imgs.Select(i => (object)new { Id = i.Key, RepoTags = i.Value.Tags.Count == 0 ? null : i.Value.Tags.ToArray(), Size = i.Value.Size, Containers = _boxes.Values.Count(b => ImageId(b.ImageN) == i.Key) })];
                        layers = _imgs.Values.Sum(i => i.Size);
                    }
                    dfContainers = [.. _boxes.Values.Select(b => (object)new { Id = ContainerId(b.N), Names = new[] { "/" + b.Name }, Labels = b.Labels, State = StateNow(b), ImageID = ImageId(b.ImageN), SizeRw = 100L * b.N })];
                    await Json(c, new { Volumes = vols, Images = dfImages, Containers = dfContainers, LayersSize = layers, BuildCache = CacheBytes > 0 ? new object[] { new { ID = "cache1", InUse = false, Size = CacheBytes }, new { ID = "cache2", InUse = true, Size = 5000 } } : Array.Empty<object>() });
                    return;
                case "/events":
                    c.Response.ContentType = "application/json";
                    Interlocked.Increment(ref _eventConnections);
                    lock (_eventSince) _eventSince.Add(c.Request.Query["since"].ToString());
                    if (!EventScripts.TryDequeue(out var script))
                    {
                        await c.Response.WriteAsync("{\"Type\":\"container\",\"Action\":\"die\",\"Actor\":{\"ID\":\"" + ContainerId(1) + "\",\"Attributes\":{\"name\":\"demo-web-1\"}},\"time\":1780000000}\n");
                        await c.Response.WriteAsync("not json at all\n");
                        return;
                    }
                    foreach (var scripted in script)
                    {
                        if (scripted == Hold) { await c.Response.Body.FlushAsync(); try { await Task.Delay(Timeout.Infinite, c.RequestAborted); } catch (OperationCanceledException) { } return; }
                        await c.Response.WriteAsync(scripted + "\n");
                        await c.Response.Body.FlushAsync();
                    }
                    return;
            }
            if (path == "/networks")
            {
                object[] list;
                lock (_nets) list = [.. _nets.Select(n => (object)new { Id = NetworkId(n.Name), Name = n.Name, Driver = n.Driver, Containers = new { } })];
                await Json(c, list);
                return;
            }
            if (parts is ["networks", var netId])
            {
                Net? net;
                lock (_nets) net = _nets.FirstOrDefault(n => NetworkId(n.Name) == netId);
                if (net is null) { await Json(c, new { message = "no such network" }, 404); return; }
                var containers = net.Members.Select(m => _boxes[m]).ToDictionary(b => ContainerId(b.N), b => (object)new { Name = b.Name, IPv4Address = "172.18.0." + (b.N + 1) + "/24", Secret });
                await Json(c, new { Id = netId, Name = net.Name, Driver = net.Driver, Internal = net.Internal, Labels = net.Project is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["com.docker.compose.project"] = net.Project },
                    IPAM = new { Config = net.Subnet is null ? Array.Empty<object>() : new object[] { new { Subnet = net.Subnet, Gateway = "172.18.0.1" } } }, Containers = containers });
                return;
            }
            if (parts is ["volumes", var vname])
            {
                Dictionary<string, string>? labels;
                lock (_volumes) _volumes.TryGetValue(Uri.UnescapeDataString(vname), out labels);
                if (labels is null) { await Json(c, new { message = "no such volume" }, 404); return; }
                await Json(c, new { Name = Uri.UnescapeDataString(vname), Driver = "local", Labels = labels });
                return;
            }
            if (parts is ["images", var configured, "json"] && Uri.UnescapeDataString(configured) is var configuredRef && !configuredRef.StartsWith("busybox@", StringComparison.Ordinal))
            {
                (string[] Env, string WorkingDir)? config;
                lock (_configs) config = _configs.TryGetValue(configuredRef, out var found) ? found : null;
                if (config is null) lock (Pulled) { if (Pulled.Contains(configuredRef)) config = ([], ""); }
                if (config is { } there)
                {
                    await Json(c, new { Id = ImageId(60), RepoTags = Array.Empty<string>(), Config = new { Env = there.Env, WorkingDir = there.WorkingDir }, Size = 1000, Os = "linux", Architecture = "amd64" });
                    return;
                }
            }
            if (parts is ["images", var helperImage, "json"] && Uri.UnescapeDataString(helperImage) is var helperRef && (helperRef.StartsWith("busybox@", StringComparison.Ordinal) || helperRef.StartsWith("postgres:", StringComparison.Ordinal) && !_boxes.Values.Any(b => b.Image == helperRef)))
            {
                if (!_pulled) { await Json(c, new { message = "no such image" }, 404); return; }
                await Json(c, new { Id = ImageId(50), RepoTags = Array.Empty<string>(), Size = 1000, Os = "linux", Architecture = "amd64" });
                return;
            }
            if (parts is ["images", var image, "json"] && _boxes.Values.FirstOrDefault(b => ImageId(b.ImageN) == Uri.UnescapeDataString(image)) is { } owner)
            {
                await Json(c, new { Id = ImageId(owner.ImageN), RepoTags = new[] { owner.Image }, RepoDigests = new[] { owner.Image[..owner.Image.LastIndexOf(':')] + "@" + Digest(owner.ImageN) }, Config = new { Labels = new Dictionary<string, string> { ["org.opencontainers.image.version"] = owner.ImageN + ".0" }, Env = new[] { "PATH=/usr/bin" } }, Size = 1000, Os = "linux", Architecture = "amd64" });
                return;
            }
            if (parts is ["images", var listed, "json"] && Uri.UnescapeDataString(listed) is var listedId && ImageOf(listedId) is { } known)
            {
                await Json(c, new { Id = listedId, RepoTags = known.Tags, Size = known.Size, Os = "linux", Architecture = "amd64" });
                return;
            }
            if (parts is ["containers", var id, var what] && Find(Uri.UnescapeDataString(id)) is { } box)
            {
                switch (what)
                {
                    case "json": await Json(c, Inspect(box)); return;
                    case "stats": await Json(c, Stats(box)); return;
                    case "logs":
                        var tail = int.TryParse(query["tail"], out var t) ? t : 100;
                        var lines = Enumerable.Range(1, LogLines).Select(i => (1, $"2026-12-03T10:00:{i % 60:00}.000000000Z ready <b>now</b> {i}{LogPad}\n")).Append((2, "2026-12-03T10:01:00.000000000Z \u001b[31ma warning\u001b[0m\u0007\n")).Concat(LogExtra is null ? [] : [(1, "2026-12-03T10:01:30.000000000Z " + LogExtra + "\n")]).ToList();
                        lines = tail == 0 ? [] : [.. lines.TakeLast(tail)];
                        c.Response.ContentType = "application/vnd.docker.multiplexed-stream";
                        await c.Response.Body.WriteAsync(Log(lines));
                        if (query["follow"] == "1")
                        {
                            await c.Response.Body.FlushAsync();
                            await Task.Delay(50);
                            await c.Response.Body.WriteAsync(Log([(1, "2026-12-03T10:02:00.000000000Z live line\n")]));
                        }
                        return;
                }
            }
            if (parts is ["exec", var jid, "json"])
            {
                (bool Running, int Exit) st;
                lock (_execState) { if (!_execState.TryGetValue(jid, out st)) st = (false, 0); }
                await Json(c, new { Running = st.Running, ExitCode = st.Running ? (int?)null : st.Exit });
                return;
            }
            await Json(c, new { message = "no such thing" }, 404);
            return;
        }

        if (c.Request.Method == "POST" && parts is ["containers", var xid, "exec"])
        {
            if (Find(Uri.UnescapeDataString(xid)) is not { } xbox) { await Json(c, new { message = "no such container" }, 404); return; }
            if (StateNow(xbox) != "running") { await Json(c, new { message = "container is not running" }, 409); return; }
            using var xdoc = await JsonDocument.ParseAsync(c.Request.Body);
            var xroot = xdoc.RootElement;
            string eid;
            lock (_execs)
            {
                eid = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("exec-" + _execs.Count))).ToLowerInvariant();
                _execs[eid] = new Exec(eid, xbox.Name, [.. xroot.GetProperty("Cmd").EnumerateArray().Select(x => x.GetString()!)], xroot.TryGetProperty("Tty", out var tty) && tty.GetBoolean());
            }
            await Json(c, new { Id = eid }, 201);
            return;
        }
        if (c.Request.Method == "POST" && parts is ["exec", var zid, "resize"])
        {
            bool known;
            lock (_execs) known = _execs.ContainsKey(zid);
            if (!known) { c.Response.StatusCode = 404; return; }
            lock (_resizes) _resizes.Add((zid, int.Parse(query["h"]!), int.Parse(query["w"]!)));
            c.Response.StatusCode = 200;
            return;
        }
        if (c.Request.Method == "POST" && parts is ["containers", var cid, var verb and ("start" or "stop" or "restart" or "pause" or "unpause")] && HelperOf(cid) is null)
        {
            if (Find(Uri.UnescapeDataString(cid)) is not { } target) { await Json(c, new { message = "no such container" }, 404); return; }
            if (WriteDelay > TimeSpan.Zero) await Task.Delay(WriteDelay);
            if (RefuseWrites) { await Json(c, new { message = "boom" }, 500); return; }
            lock (_state)
            {
                var running = _state[target.N] == "running";
                if (verb == "pause" && !running || verb == "unpause" && _state[target.N] != "paused") { c.Response.StatusCode = 409; return; }
                if (verb is "pause" or "unpause") { _state[target.N] = verb == "pause" ? "paused" : "running"; c.Response.StatusCode = 204; return; }
                if (verb == "start" && running || verb == "stop" && !running) { c.Response.StatusCode = 304; return; }
                _state[target.N] = verb == "stop" || StaysDown.Contains(target.Name) ? "exited" : "running";
            }
            c.Response.StatusCode = 204;
            return;
        }
        if (c.Request.Method == "POST" && path == "/images/create")
        {
            _pulled = true;
            var pulledName = c.Request.Query["fromImage"].ToString();
            var pulledTag = c.Request.Query["tag"].ToString();
            if (!PullFails) lock (Pulled) Pulled.Add(pulledName + "@" + pulledTag);
            if (PullFails) { await c.Response.WriteAsync("{\"status\":\"Pulling from x\"}\n{\"errorDetail\":{\"message\":\"denied\"},\"error\":\"denied\"}\n"); return; }
            // layers as Docker streams them: each one says "Pulling fs layer", then bars (dropped by the app), then "Pull complete"
            await c.Response.WriteAsync("{\"status\":\"Pulling from x\",\"id\":\"1\"}\n{\"status\":\"Pulling fs layer\",\"id\":\"abc123def456\"}\n{\"status\":\"Downloading\",\"id\":\"abc123def456\",\"progress\":\"[=>   ]\"}\n{\"status\":\"Downloading\",\"id\":\"abc123def456\",\"progress\":\"[===> ]\"}\n{\"status\":\"Pull complete\",\"id\":\"abc123def456\"}\n{\"status\":\"Status: Downloaded newer image for x\"}\n");
            return;
        }
        if (c.Request.Method == "POST" && path == "/build/prune")
        {
            var gone = CacheBytes;
            CacheBytes = 0;
            await Json(c, new { CachesDeleted = new[] { "cache1" }, SpaceReclaimed = gone });
            return;
        }
        if (c.Request.Method == "POST" && path == "/volumes/create")
        {
            using var doc = await JsonDocument.ParseAsync(c.Request.Body);
            var made = doc.RootElement.GetProperty("Name").GetString()!;
            var labels = new Dictionary<string, string>();
            if (doc.RootElement.TryGetProperty("Labels", out var given) && given.ValueKind == JsonValueKind.Object) foreach (var l in given.EnumerateObject()) labels[l.Name] = l.Value.GetString() ?? "";
            lock (_volumes) _volumes[made] = labels;
            await Json(c, new { Name = made, Driver = "local" }, 201);
            return;
        }
        if (c.Request.Method == "POST" && path == "/networks/create")
        {
            using var doc = await JsonDocument.ParseAsync(c.Request.Body);
            var made = doc.RootElement.GetProperty("Name").GetString()!;
            var isInternal = doc.RootElement.TryGetProperty("Internal", out var flag) && flag.ValueKind == JsonValueKind.True;
            lock (_nets)
            {
                if (_nets.Any(n => n.Name == made)) { c.Response.StatusCode = 409; return; }
                _nets.Add(new(made, "bridge", "172.31." + _nets.Count + ".0/24", isInternal, null, []));
            }
            await Json(c, new { Id = NetworkId(made), Warning = "" }, 201);
            return;
        }
        if (c.Request.Method == "DELETE" && parts is ["networks", var nid])
        {
            lock (_nets)
            {
                if (_nets.FirstOrDefault(n => NetworkId(n.Name) == nid) is not { } gone) { c.Response.StatusCode = 404; return; }
                if (gone.Name is "bridge" or "host" or "none") { c.Response.StatusCode = 403; return; }
                if (gone.Members.Length > 0) { c.Response.StatusCode = 409; return; }
                _nets.Remove(gone);
            }
            c.Response.StatusCode = 204;
            return;
        }
        if (c.Request.Method == "POST" && path == "/containers/create")
        {
            using var doc = await JsonDocument.ParseAsync(c.Request.Body);
            var root = doc.RootElement;
            var host = root.GetProperty("HostConfig");
            var name = c.Request.Query["name"].ToString();
            var id = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("helper-" + name))).ToLowerInvariant();
            var mounts = host.GetProperty("Mounts").EnumerateArray().Select(m => (m.GetProperty("Type").GetString()!, m.GetProperty("Source").GetString()!, m.GetProperty("Target").GetString()!, m.GetProperty("ReadOnly").GetBoolean())).ToArray();
            var h = new Helper(id, name, root.GetProperty("Image").GetString()!, [.. root.GetProperty("Cmd").EnumerateArray().Select(x => x.GetString()!)], mounts, root.GetProperty("NetworkDisabled").GetBoolean() && host.GetProperty("NetworkMode").GetString() == "none", host.GetProperty("ReadonlyRootfs").GetBoolean(), null, root.TryGetProperty("Labels", out var labels) ? labels.EnumerateObject().ToDictionary(l => l.Name, l => l.Value.GetString() ?? "") : null,
                host.TryGetProperty("Memory", out var mem) ? mem.GetInt64() : 0, host.TryGetProperty("PidsLimit", out var pl) ? pl.GetInt32() : 0,
                [.. host.GetProperty("Mounts").EnumerateArray().Where(m => m.GetProperty("Type").GetString() == "tmpfs").Select(m => (m.GetProperty("Target").GetString()!, m.TryGetProperty("TmpfsOptions", out var to) && to.TryGetProperty("SizeBytes", out var sz) ? sz.GetInt64() : 0L))]);
            lock (_helpers) { _helpers[id] = h; Made.Add(h); }
            await Json(c, new { Id = id }, 201);
            return;
        }
        if (c.Request.Method == "POST" && parts is ["containers", var hid, var hverb and ("start" or "wait")] && HelperOf(hid) is { } helper)
        {
            if (hverb == "start") { RunHelper(helper); c.Response.StatusCode = 204; return; }
            await Json(c, new { StatusCode = helper.Exit ?? 0 });
            return;
        }
        if (c.Request.Method == "DELETE" && parts is ["containers", var did])
        {
            if (HelperOf(did) is { } gone) { lock (_helpers) _helpers.Remove(gone.Id); c.Response.StatusCode = 204; return; }
            if (Find(Uri.UnescapeDataString(did)) is not { } victim) { await Json(c, new { message = "no such container" }, 404); return; }
            if (StateNow(victim) == "running" && c.Request.Query["force"] != "1") { await Json(c, new { message = "is running" }, 409); return; }
            _boxes.Remove(victim.N);
            c.Response.StatusCode = 204;
            return;
        }
        if (c.Request.Method == "DELETE" && parts.Length >= 2 && parts[0] == "images")
        {
            var reference = Uri.UnescapeDataString(string.Join('/', parts[1..]));
            lock (_imgs)
            {
                var id = _imgs.ContainsKey(reference) ? reference : _imgs.FirstOrDefault(i => i.Value.Tags.Contains(reference)).Key;
                if (id is null) { c.Response.StatusCode = 404; return; }
                if (_boxes.Values.Any(b => ImageId(b.ImageN) == id)) { c.Response.StatusCode = 409; return; }
                var (tags, _) = _imgs[id];
                if (reference == id && tags.Count > 1) { c.Response.StatusCode = 409; return; }
                if (reference != id) tags.Remove(reference);
                if (reference == id || tags.Count == 0) _imgs.Remove(id);
            }
            c.Response.StatusCode = 200;
            await c.Response.WriteAsync("[]");
            return;
        }
        if (c.Request.Method == "DELETE" && parts is ["volumes", var vid])
        {
            var vn = Uri.UnescapeDataString(vid);
            lock (_volumes)
            {
                if (!_volumes.ContainsKey(vn)) { c.Response.StatusCode = 404; return; }
                if (VolumesInUse.Contains(vn)) { c.Response.StatusCode = 409; return; }
                _volumes.Remove(vn);
            }
            c.Response.StatusCode = 204;
            return;
        }
        await Json(c, new { message = "not allowed" }, 405);
    }

    private Helper? HelperOf(string id) { lock (_helpers) return _helpers.GetValueOrDefault(Uri.UnescapeDataString(id)); }

    /// <summary>What the helper's command does to the files of the backup folder (the bind mount at /backup): a backup writes the archive and its fingerprint file, a restore wants both there.</summary>
    private void RunHelper(Helper h)
    {
        var code = 0;
        if (h.Cmd[2] == VolumeCopies.MergeScript)
        {
            // a put-back beside a database's folders: the stand-in only asks that the archive is there; what the script does to files is not played
            var archive = System.IO.Path.Combine(h.Mounts.First(m => m.Target == "/backup").Source, h.Cmd[3]);
            lock (_helpers) _helpers[h.Id] = h with { Exit = HelperFails || !File.Exists(archive) ? 1 : 0 };
            return;
        }
        if (h.Cmd[2].Contains("cp \"/put/", StringComparison.Ordinal))
        {
            // the helper of a file put into a volume: the file is read from the bind mount (mode and owner as asked) and kept as the volume's content
            var from = System.IO.Path.Combine(h.Mounts.First(m => m.Target == "/put").Source, h.Cmd[3]);
            var volume = h.Mounts.First(m => m.Target == "/vol").Source;
            if (HelperFails || !File.Exists(from)) code = 1;
            else lock (Files) Files[volume + "/" + (h.Cmd[6].Length > 0 ? h.Cmd[6] + "/" : "") + h.Cmd[4]] = (File.ReadAllText(from), h.Cmd[5]);
            lock (_helpers) _helpers[h.Id] = h with { Exit = code };
            return;
        }
        if (h.Cmd[2].StartsWith("rm -f", StringComparison.Ordinal))
        {
            lock (Files) Files.Remove(h.Mounts.First(m => m.Target == "/vol").Source + "/" + (h.Cmd[4].Length > 0 ? h.Cmd[4] + "/" : "") + h.Cmd[3]);
            lock (_helpers) _helpers[h.Id] = h with { Exit = HelperFails ? 1 : 0 };
            return;
        }
        if (h.Cmd[2].Contains("tar tzf", StringComparison.Ordinal) || h.Cmd[2].Contains("pg_restore --list", StringComparison.Ordinal))
        {
            // the test restore of the machine backup (decision 188): the decrypted file is in the folder at /t; a restore leaves what a real one would (the list and the number of tables)
            lock (Views) foreach (var m in h.Mounts.Where(m => m.Type == "bind")) Views.Add(new HelperView(h.Image, m.Target, m.ReadOnly, Directory.Exists(m.Source) ? [.. Directory.GetFiles(m.Source).Select(System.IO.Path.GetFileName).OfType<string>()] : []));
            var folder = (h.Mounts.FirstOrDefault(m => m.Target == "/t").Source ?? h.Mounts.First(m => m.Target == "/in").Source);
            var outFolder = h.Mounts.FirstOrDefault(m => m.Target == "/out").Source ?? folder;
            if (HelperFails || !File.Exists(System.IO.Path.Combine(folder, h.Cmd[3]))) code = 1;
            else if (h.Cmd[2].Contains("pg_restore --list", StringComparison.Ordinal)) { File.WriteAllText(System.IO.Path.Combine(outFolder, "list.txt"), "; made-up list\n"); File.WriteAllText(System.IO.Path.Combine(outFolder, "count.txt"), "3\n"); }
            lock (_helpers) _helpers[h.Id] = h with { Exit = code };
            return;
        }
        var backup = h.Mounts.FirstOrDefault(m => m.Target == "/backup").Source;
        var file = h.Cmd[3];
        if (HelperFails) code = 1;
        else if (h.Cmd[2].Contains("tar czf", StringComparison.Ordinal)) { File.WriteAllText(System.IO.Path.Combine(backup, file), "made-up archive"); File.WriteAllText(System.IO.Path.Combine(backup, file + ".sha256"), Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(System.IO.Path.Combine(backup, file)))) + "  " + file + "\n"); if (TarChanged && h.Cmd[2].Contains("r=$?", StringComparison.Ordinal)) File.WriteAllText(System.IO.Path.Combine(backup, file + ".changed"), ""); }
        else if (!File.Exists(System.IO.Path.Combine(backup, file))) code = 1;          // a restore needs the archive (the fingerprint comes as an argument; the app checks the side file of a copy itself)
        lock (_helpers) _helpers[h.Id] = h with { Exit = code };
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _dir.Delete(true);
    }
}
