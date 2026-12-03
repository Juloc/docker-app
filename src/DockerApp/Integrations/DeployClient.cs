using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DockerApp;

/// <summary>The deployer's answer: <see cref="Ok"/> and the parsed <see cref="Data"/>, or a fixed <see cref="Code"/> (the deployer's, or "unreachable", "bad_answer" and "no_key" of this side).</summary>
public sealed record DeployAnswer(bool Ok, string Code, JsonElement Data);

/// <summary>
/// Speaks to the deployer (DEPLOY-TOOLS 3) over its unix socket, the volume only this app and the deployer mount: one line in, progress lines, then one with a code. Every job is signed: a JSON text of
/// the job (made by a JSON writer, never by joining text) and its HMAC-SHA-256 under the key in a root-owned file, with a job id, a nonce and an expiry of 60 seconds. Never throws; a failure is a code.
/// A field that is a name, a commit or a health row has been checked by the service before it gets here; the deployer checks it again. The socket is <c>DOCKER_DEPLOYER_SOCKET</c> or
/// <c>/run/deployer/deployer.sock</c>, the key <c>DOCKER_DEPLOYER_KEY</c> or <c>/etc/deployer/signing.key</c>.
/// </summary>
public sealed class DeployClient(IConfiguration configuration, TimeProvider time)
{
    private const int MaxAnswer = 1024 * 1024;
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(16);

    public string SocketPath => configuration["DOCKER_DEPLOYER_SOCKET"] is { Length: > 0 } p ? p : "/run/deployer/deployer.sock";
    private string KeyPath => configuration["DOCKER_DEPLOYER_KEY"] is { Length: > 0 } p ? p : "/etc/deployer/signing.key";

    /// <summary>The envelope line for a job: <c>{"job": "&lt;json text&gt;", "sig": "&lt;hex&gt;"}</c>. Public for the tests.</summary>
    public static byte[] Envelope(byte[] key, string cmd, string person, string tool, DateTimeOffset now, params (string Name, object Value)[] fields)
    {
        var body = new MemoryStream();
        using (var w = new Utf8JsonWriter(body))
        {
            w.WriteStartObject();
            w.WriteString("cmd", cmd);
            w.WriteNumber("exp", now.ToUnixTimeSeconds() + 60);
            w.WriteString("id", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant());
            w.WriteString("nonce", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant());
            w.WriteString("person", Cut(person));
            w.WriteString("tool", Cut(tool));
            foreach (var (name, value) in fields)
            {
                switch (value)
                {
                    case bool b: w.WriteBoolean(name, b); break;
                    case int n: w.WriteNumber(name, n); break;
                    case string s: w.WriteString(name, s); break;
                    case DeployHealth h:
                        w.WriteStartObject(name);
                        w.WriteString("host", h.Host); w.WriteString("path", h.Path); w.WriteNumber("status", h.Status); w.WriteBoolean("tls", h.Tls); w.WriteNumber("port", h.Port);
                        w.WriteEndObject();
                        break;
                    default: throw new ArgumentException("unsupported field type", nameof(fields));
                }
            }
            w.WriteEndObject();
        }
        var text = Encoding.UTF8.GetString(body.ToArray());
        var sig = Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        var line = new MemoryStream();
        using (var w = new Utf8JsonWriter(line)) { w.WriteStartObject(); w.WriteString("job", text); w.WriteString("sig", sig); w.WriteEndObject(); }
        line.WriteByte((byte)'\n');
        return line.ToArray();
    }

    private static string Cut(string s) => s.Length <= 64 ? s : s[..64];

    public async Task<DeployAnswer> AskAsync(string cmd, string person, string tool, CancellationToken ct, params (string Name, object Value)[] fields) =>
        await AskAsync(cmd, person, tool, null, ct, fields);

    public async Task<DeployAnswer> AskAsync(string cmd, string person, string tool, Action<JsonElement>? progress, CancellationToken ct, params (string Name, object Value)[] fields)
    {
        byte[] key;
        try { key = (await File.ReadAllBytesAsync(KeyPath, ct)).AsSpan().Trim((byte)'\n').ToArray(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Failed("no_key"); }
        if (key.Length < 32) return Failed("no_key");
        var line = Envelope(key, cmd, person, tool, time.GetUtcNow(), fields);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), limit.Token);
            await socket.SendAsync(line, limit.Token);
            var pending = new List<byte>();
            var chunk = new byte[16 * 1024];
            while (true)
            {
                var n = await socket.ReceiveAsync(chunk, limit.Token);
                if (n == 0) break;
                pending.AddRange(chunk.AsSpan(0, n).ToArray());
                if (pending.Count > MaxAnswer) return Failed("bad_answer");
                int end;
                while ((end = pending.IndexOf((byte)'\n')) >= 0)
                {
                    var one = pending.GetRange(0, end).ToArray();
                    pending.RemoveRange(0, end + 1);
                    if (Parse(one, progress) is { } answer) return answer;
                }
            }
            return pending.Count == 0 ? Failed("bad_answer") : Parse(pending.ToArray(), progress) ?? Failed("bad_answer");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Failed("unreachable"); }
        catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException or InvalidOperationException) { return Failed("unreachable"); }
    }

    /// <summary>One line of the deployer: null for a progress line, else the answer. A code is a short word; anything else is not the deployer.</summary>
    private static DeployAnswer? Parse(byte[] line, Action<JsonElement>? progress)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Failed("bad_answer");
            if (!root.TryGetProperty("code", out var code))
            {
                if (progress is not null) { progress(root.Clone()); return null; }
                return Failed("bad_answer");
            }
            if (!root.TryGetProperty("ok", out var ok) || code.ValueKind != JsonValueKind.String) return Failed("bad_answer");
            var text = code.GetString()!;
            if (text.Length is 0 or > 32 || !text.All(ch => ch is >= 'a' and <= 'z' or '_')) return Failed("bad_answer");
            var data = root.TryGetProperty("data", out var d) ? d.Clone() : default;
            return ok.ValueKind == JsonValueKind.True ? new DeployAnswer(true, "ok", data) : new DeployAnswer(false, text, data);
        }
        catch (JsonException) { return Failed("bad_answer"); }
    }

    private static DeployAnswer Failed(string code) => new(false, code, default);
}
