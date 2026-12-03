using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DockerApp.Tests;

/// <summary>
/// A stand-in for the filter on a unix socket: it records every line it is sent and answers with made-up data (a stack "demo" of two containers, their load, a log, and a restart with progress lines). Made-up data only. What a test wants
/// to change is a property (a refusal for the writing commands, a container that is unhealthy).
/// </summary>
internal sealed class FakeFilter : IAsyncDisposable
{
    private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("fakefilter");

    public string Path { get; }

    /// <summary>The lines it was sent, in order.</summary>
    public List<string> Seen { get; } = [];

    /// <summary>When set, every writing command is answered with this code (<c>protected</c>, <c>busy</c>, ...).</summary>
    public string? RefuseWrites { get; set; }

    /// <summary>The health of the containers of the demo stack ("healthy", "unhealthy").</summary>
    public string Health { get; set; } = "healthy";

    /// <summary>A pause before the writing command's last line, so a test can look at the job while it runs.</summary>
    public TimeSpan WriteDelay { get; set; }

    public FakeFilter()
    {
        Path = System.IO.Path.Combine(_dir.FullName, "f.sock");
        _listener.Bind(new UnixDomainSocketEndPoint(Path));
        _listener.Listen(16);
        _loop = Task.Run(AcceptAsync);
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var peer = await _listener.AcceptAsync(_stop.Token);
                _ = Task.Run(() => ServeAsync(peer));
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private async Task ServeAsync(Socket peer)
    {
        using (peer)
        {
            try
            {
                var buffer = new byte[4096];
                var n = await peer.ReceiveAsync(buffer, _stop.Token);
                var line = Encoding.UTF8.GetString(buffer, 0, n).TrimEnd('\n');
                lock (Seen) Seen.Add(line);
                using var doc = JsonDocument.Parse(line);
                var cmd = doc.RootElement.GetProperty("cmd").GetString()!;
                var lines = Reply(cmd, doc.RootElement);
                for (var i = 0; i < lines.Count; i++)
                {
                    if (i == lines.Count - 1 && cmd.Contains('.') && !cmd.StartsWith("logs") && WriteDelay > TimeSpan.Zero) await Task.Delay(WriteDelay, _stop.Token);
                    await peer.SendAsync(Encoding.UTF8.GetBytes(lines[i] + "\n"), _stop.Token);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or JsonException) { }
        }
    }

    private List<string> Reply(string cmd, JsonElement request)
    {
        string Container(string id, string name, string stack, string service, string image, string state, string health, int started) =>
            "{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"stack\":\"" + stack + "\",\"service\":\"" + service + "\",\"image\":\"" + image + "\",\"state\":\"" + state + "\",\"running\":" + (state == "running" ? "true" : "false") +
            ",\"health\":\"" + health + "\",\"exit_code\":0,\"oom_killed\":false,\"restarts\":0,\"started_at\":\"" + DateTimeOffset.UtcNow.AddSeconds(-started).ToString("o") + "\",\"fingerprints\":[\"sha256:" + new string(id[0], 64) + "\"],\"version\":null}";
        switch (cmd)
        {
            case "list":
                return ["{\"ok\":true,\"code\":\"ok\",\"data\":{\"containers\":[" +
                    Container("a1", "demo-web-1", "demo", "web", "registry.example.com/demo/web:1.0", "running", Health, 300) + "," +
                    Container("b2", "demo-db-1", "demo", "db", "postgres:18", "running", "healthy", 300) + "," +
                    Container("c3", "shop-api-1", "shop", "api", "registry.example.com/shop/api:2.0", "exited", "none", 0) + "]}}"];
            case "versions":
                return ["{\"ok\":true,\"code\":\"ok\",\"data\":{\"filter\":\"0.2.0\",\"api\":\"v1.57\",\"docker\":{\"version\":\"29.1.0\",\"api\":\"1.57\"}}}"];
            case "stats":
                return ["{\"ok\":true,\"code\":\"ok\",\"data\":{\"containers\":[" +
                    "{\"name\":\"demo-web-1\",\"id\":\"a1\",\"cpu_tenths\":400,\"mem_used\":209715200,\"mem_limit\":1073741824,\"net_rx\":1000,\"net_tx\":500,\"io_read\":0,\"io_write\":0}," +
                    "{\"name\":\"demo-db-1\",\"id\":\"b2\",\"cpu_tenths\":100,\"mem_used\":104857600,\"mem_limit\":1073741824,\"net_rx\":10,\"net_tx\":10,\"io_read\":0,\"io_write\":0}]," +
                    "\"host\":{\"cpus\":4,\"mem_total\":8589934592,\"disk_total\":100000000000,\"disk_free\":40000000000}}}"];
            case "logs":
                return ["{\"ok\":true,\"code\":\"ok\",\"data\":{\"lines\":[{\"t\":\"2026-12-03T10:00:01.000000000Z\",\"s\":\"out\",\"m\":\"ready <b>now</b>\"},{\"t\":\"2026-12-03T10:00:02.000000000Z\",\"s\":\"err\",\"m\":\"a warning\"}],\"truncated\":false}}"];
            case "logs.follow":
                return ["{\"line\":{\"t\":\"2026-12-03T10:00:03.000000000Z\",\"s\":\"out\",\"m\":\"live line\"}}", "{\"ok\":true,\"code\":\"ok\",\"data\":{\"ended\":\"closed\"}}"];
        }
        if (cmd.StartsWith("container.") || cmd.StartsWith("project."))
        {
            if (RefuseWrites is { } code) return ["{\"ok\":false,\"code\":\"" + code + "\"}"];
            var verb = cmd[(cmd.IndexOf('.') + 1)..];
            var names = cmd.StartsWith("project.") ? new[] { "demo-web-1", "demo-db-1" } : new[] { request.GetProperty("name").GetString()! };
            var lines = new List<string>();
            foreach (var n in names)
                if (verb != "start") { lines.Add("{\"progress\":{\"phase\":\"stop\",\"name\":\"" + n + "\",\"state\":\"begin\"}}"); lines.Add("{\"progress\":{\"phase\":\"stop\",\"name\":\"" + n + "\",\"state\":\"done\"}}"); }
            if (verb != "stop")
                foreach (var n in names.Reverse())
                { lines.Add("{\"progress\":{\"phase\":\"start\",\"name\":\"" + n + "\",\"state\":\"begin\"}}"); lines.Add("{\"progress\":{\"phase\":\"start\",\"name\":\"" + n + "\",\"state\":\"done\"}}"); }
            lines.Add("{\"ok\":true,\"code\":\"ok\",\"data\":{\"stopped\":[],\"started\":[],\"unchanged\":[],\"failed\":[]}}");
            return lines;
        }
        return ["{\"ok\":false,\"code\":\"unknown_command\"}"];
    }

    public string[] SeenCommands() { lock (Seen) return [.. Seen]; }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Dispose();
        try { await _loop; } catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
        _dir.Delete(true);
    }
}
