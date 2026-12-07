using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DockerApp.Machine;

namespace DockerApp.Docker;

/// <summary>
/// The terminal calls of the engine (slice 9, decision 77): make an exec in a running container, start it attached (the connection is hijacked: <c>101</c> and then raw bytes both ways), change its size, ask how it ended. The exec's command is
/// an argument list the app writes, never a text of a person; the container and the exec are named by their full ids.
/// </summary>
public sealed partial class DockerEngine
{
    /// <summary>What an exec runs: the first of <c>/bin/bash</c> and <c>/bin/sh</c> that is there, as an argument list (no text of a person is in it).</summary>
    public static readonly string[] ShellCommand = ["/bin/sh", "-c", "if [ -x /bin/bash ]; then exec /bin/bash; else exec /bin/sh; fi"];

    /// <summary>Makes an exec with a terminal in a running container; the answer is the exec's id. A container that does not run is <c>not_running</c>, one that is not there <c>not_found</c>.</summary>
    public async Task<EngineReply<string>> CreateExecAsync(string containerId, CancellationToken ct)
    {
        if (!EngineParse.ContainerId().IsMatch(containerId)) return EngineReply<string>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<string>.Failed(gate);
        var body = new { AttachStdin = true, AttachStdout = true, AttachStderr = true, Tty = true, Cmd = ShellCommand, Env = new[] { "TERM=xterm-256color" } };
        var raw = await SendAsync(HttpMethod.Post, "/containers/" + containerId + "/exec", "", WriteLimit, 64 * 1024, ct, json: JsonSerializer.Serialize(body));
        if (raw.Code != "ok") return EngineReply<string>.Failed(raw.Code);
        if (raw.Status != 201) return EngineReply<string>.Failed(raw.Status switch { 404 => "not_found", 409 => "not_running", _ => "refused" });
        try
        {
            using var doc = JsonDocument.Parse(raw.Body);
            return doc.RootElement.TryGetProperty("Id", out var id) && id.GetString() is { } text && EngineParse.ContainerId().IsMatch(text) ? EngineReply<string>.Done(text) : EngineReply<string>.Failed("bad_answer");
        }
        catch (JsonException) { return EngineReply<string>.Failed("bad_answer"); }
    }

    /// <summary>
    /// Starts an exec attached: a request with <c>Connection: Upgrade</c> that the engine answers with <c>101</c>, after which the connection carries the terminal's bytes. Written by hand on a socket of its own (an <c>HttpClient</c> would
    /// pool and manage the connection). The head of the answer is read byte by byte up to 8 KiB, so nothing of the terminal is read into the head.
    /// </summary>
    public async Task<EngineReply<ExecStream>> StartExecAsync(string execId, CancellationToken ct)
    {
        if (!EngineParse.ContainerId().IsMatch(execId)) return EngineReply<ExecStream>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<ExecStream>.Failed(gate);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        NetworkStream? stream = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(WriteLimit);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(_socket), limit.Token);
            stream = new NetworkStream(socket, ownsSocket: true);
            var json = Encoding.UTF8.GetBytes("{\"Detach\":false,\"Tty\":true}");
            var head = Encoding.ASCII.GetBytes($"POST /v{Api}/exec/{execId}/start HTTP/1.1\r\nHost: docker\r\nContent-Type: application/json\r\nConnection: Upgrade\r\nUpgrade: tcp\r\nContent-Length: {json.Length}\r\n\r\n");
            await stream.WriteAsync(head, limit.Token);
            await stream.WriteAsync(json, limit.Token);
            await stream.FlushAsync(limit.Token);
            var answer = new List<byte>(256);
            var one = new byte[1];
            while (true)
            {
                if (await stream.ReadAsync(one, limit.Token) == 0 || answer.Count >= 8192) { stream.Dispose(); return EngineReply<ExecStream>.Failed("bad_answer"); }
                answer.Add(one[0]);
                if (answer.Count >= 4 && answer[^4] == '\r' && answer[^3] == '\n' && answer[^2] == '\r' && answer[^1] == '\n') break;
            }
            var first = Encoding.ASCII.GetString([.. answer]).Split("\r\n", 2)[0].Split(' ', 3);
            var status = first.Length > 1 && int.TryParse(first[1], out var s) ? s : 0;
            if (status is not (101 or 200))
            {
                stream.Dispose();
                return EngineReply<ExecStream>.Failed(status switch { 404 => "not_found", 409 => "not_running", 0 => "bad_answer", _ => "refused" });
            }
            return EngineReply<ExecStream>.Done(new ExecStream(stream, []));
        }
        catch (OperationCanceledException) { stream?.Dispose(); socket.Dispose(); if (ct.IsCancellationRequested) throw; return EngineReply<ExecStream>.Failed("timeout"); }
        catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException) { stream?.Dispose(); socket.Dispose(); return EngineReply<ExecStream>.Failed("unreachable"); }
    }

    /// <summary>Tells the exec's terminal how big the screen is (rows 1 to 500, columns 1 to 1000).</summary>
    public async Task<EngineReply<bool>> ResizeExecAsync(string execId, int rows, int cols, CancellationToken ct)
    {
        if (!EngineParse.ContainerId().IsMatch(execId) || rows is < 1 or > 500 || cols is < 1 or > 1000) return EngineReply<bool>.Failed("bad_value");
        if (await GateAsync(ct) is { } gate) return EngineReply<bool>.Failed(gate);
        var raw = await SendAsync(HttpMethod.Post, "/exec/" + execId + "/resize", Query(("h", rows.ToString()), ("w", cols.ToString())), ReadLimit, 64 * 1024, ct);
        if (raw.Code != "ok") return EngineReply<bool>.Failed(raw.Code);
        return raw.Status is 200 or 201 or 204 ? EngineReply<bool>.Done(true) : EngineReply<bool>.Failed(raw.Status == 404 ? "not_found" : "refused");
    }

    /// <summary>How an exec stands: whether it still runs and its exit code (null while it runs).</summary>
    public async Task<EngineReply<ExecState>> InspectExecAsync(string execId, CancellationToken ct)
    {
        if (!EngineParse.ContainerId().IsMatch(execId)) return EngineReply<ExecState>.Failed("bad_value");
        return await GetAsync("/exec/" + execId + "/json", "", ReadLimit, j =>
            j.ValueKind == JsonValueKind.Object && j.TryGetProperty("Running", out var running) && running.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? new ExecState(running.GetBoolean(), j.TryGetProperty("ExitCode", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var n) ? n : null)
                : null, ct);
    }
}

/// <summary>Whether an exec still runs, and how it ended.</summary>
public sealed record ExecState(bool Running, int? ExitCode);
