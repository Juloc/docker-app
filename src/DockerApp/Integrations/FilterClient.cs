using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerApp;

/// <summary>The commands without a field that this app uses: all reads (DESIGN 4.3, 4.10). Each is a fixed line; no text of a person or of Docker ever becomes a command.</summary>
public enum FilterCommand { Ping, Versions, List, Images, Stats }

/// <summary>The filter's answer: <see cref="Ok"/> and the parsed <see cref="Data"/>, or a fixed <see cref="Code"/> (the filter's, or "unreachable" and "bad_answer" of this side).</summary>
public sealed record FilterAnswer(bool Ok, string Code, JsonElement Data);

/// <summary>
/// Speaks to the filter over its unix socket (the volume only this app and the filter mount): one line of JSON in, lines out (progress lines, then one with a code), one connection per request. Never throws; a failure is a code.
/// A name that goes into a line is checked against the filter's own pattern first, and the line is written by a JSON writer, never by joining text. The socket is <c>DOCKER_FILTER_SOCKET</c> or <c>/run/filter/filter.sock</c>.
/// </summary>
public sealed partial class FilterClient(IConfiguration configuration)
{
    private const int MaxAnswer = 4 * 1024 * 1024;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20), ReadLimit = TimeSpan.FromSeconds(15), WriteLimit = TimeSpan.FromSeconds(170), FollowLimit = TimeSpan.FromSeconds(130);

    /// <summary>The filter's own pattern for a name (a container or a Compose project).</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z")]
    public static partial Regex NamePattern();

    public string SocketPath => configuration["DOCKER_FILTER_SOCKET"] is { Length: > 0 } p ? p : "/run/filter/filter.sock";

    private static byte[] Line(FilterCommand c) => Encoding.ASCII.GetBytes(c switch
    {
        FilterCommand.Ping => "{\"cmd\":\"ping\"}\n",
        FilterCommand.Versions => "{\"cmd\":\"versions\"}\n",
        FilterCommand.List => "{\"cmd\":\"list\"}\n",
        FilterCommand.Images => "{\"cmd\":\"images\"}\n",
        FilterCommand.Stats => "{\"cmd\":\"stats\"}\n",
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    });

    /// <summary>A line with a command and its fields, made by a JSON writer.</summary>
    internal static byte[] Line(string cmd, params (string Name, object Value)[] fields)
    {
        var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("cmd", cmd);
            foreach (var (name, value) in fields)
                if (value is int n) w.WriteNumber(name, n); else if (value is bool b) w.WriteBoolean(name, b); else w.WriteString(name, (string)value);
            w.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    public Task<FilterAnswer> AskAsync(FilterCommand command, CancellationToken ct) => RoundTripAsync(Line(command), Limit, null, ct);

    /// <summary>The last lines of a container's log (1 to 200).</summary>
    public Task<FilterAnswer> LogsAsync(string name, int lines, bool protectedOk, CancellationToken ct) =>
        NamePattern().IsMatch(name) && lines is >= 1 and <= 200 ? RoundTripAsync(Line("logs", [("name", name), ("lines", lines), .. Trusted(protectedOk)]), ReadLimit, null, ct) : Task.FromResult(Failed("bad_value"));

    /// <summary>The log of a protected container (the core's) may hold setup codes: only a caller who may write says <c>protected_ok</c>; for everybody else the field is left out.</summary>
    private static (string, object)[] Trusted(bool protectedOk) => protectedOk ? [("protected_ok", true)] : [];

    /// <summary>
    /// A log as it grows: <paramref name="onLine"/> gets each line ({t, s, m}) until the filter ends the follow (about two minutes) or the token is cancelled; the answer is the filter's last line.
    /// </summary>
    public Task<FilterAnswer> FollowAsync(string name, int lines, bool protectedOk, Action<JsonElement> onLine, CancellationToken ct) =>
        NamePattern().IsMatch(name) && lines is >= 0 and <= 200
            ? RoundTripAsync(Line("logs.follow", [("name", name), ("lines", lines), .. Trusted(protectedOk)]), FollowLimit, p => { if (p.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Object) onLine(l); }, ct)
            : Task.FromResult(Failed("bad_value"));

    /// <summary>
    /// Start, stop or restart one container (<paramref name="scope"/> is "container") or every container of a Compose project ("project"). <paramref name="onProgress"/> gets each progress line (phase, name, state).
    /// The answer data lists what was stopped, started, left as it was and what failed.
    /// </summary>
    public Task<FilterAnswer> ActAsync(string scope, string verb, string target, Action<JsonElement> onProgress, CancellationToken ct) =>
        scope is "container" or "project" && verb is "start" or "stop" or "restart" && NamePattern().IsMatch(target)
            ? RoundTripAsync(Line(scope + "." + verb, (scope == "project" ? "project" : "name", target)), WriteLimit, p => { if (p.TryGetProperty("progress", out var x) && x.ValueKind == JsonValueKind.Object) onProgress(x); }, ct)
            : Task.FromResult(Failed("bad_value"));

    private async Task<FilterAnswer> RoundTripAsync(byte[] line, TimeSpan limitTime, Action<JsonElement>? progress, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(limitTime);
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
                // whole lines only: each is a progress line, or the last one with a code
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

    /// <summary>One line of the filter: null for a progress line (given to <paramref name="progress"/>), the answer for the last one, a bad answer for what is not JSON.</summary>
    private static FilterAnswer? Parse(byte[] line, Action<JsonElement>? progress)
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
            var codeText = code.GetString()!;
            if (ok.ValueKind == JsonValueKind.True && root.TryGetProperty("data", out var data)) return new FilterAnswer(true, "ok", data.Clone());
            // a code of the filter is a short word; anything else is not the filter
            return codeText.Length is > 0 and <= 32 && codeText.All(ch => ch is >= 'a' and <= 'z' or '_') ? Failed(codeText) : Failed("bad_answer");
        }
        catch (JsonException) { return Failed("bad_answer"); }
    }

    private static FilterAnswer Failed(string code) => new(false, code, default);
}
