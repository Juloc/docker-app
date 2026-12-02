using System.Net.Sockets;
using System.Text.Json;

namespace DockerApp;

/// <summary>The commands of the filter this app uses in step D1: all reads (DESIGN 4.3). Each is a fixed line; no text of a person or of Docker ever becomes a command.</summary>
public enum FilterCommand { Ping, Versions, List, Images }

/// <summary>The filter's answer: <see cref="Ok"/> and the parsed <see cref="Data"/>, or a fixed <see cref="Code"/> (the filter's, or "unreachable" and "bad_answer" of this side).</summary>
public sealed record FilterAnswer(bool Ok, string Code, JsonElement Data);

/// <summary>
/// Speaks to the filter over its unix socket (the volume only this app and the filter mount): one line of JSON in, one line out, one connection per request. Never throws; a failure is a code.
/// The socket is <c>DOCKER_FILTER_SOCKET</c> or <c>/run/filter/filter.sock</c>.
/// </summary>
public sealed class FilterClient(IConfiguration configuration)
{
    private const int MaxAnswer = 4 * 1024 * 1024;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public string SocketPath => configuration["DOCKER_FILTER_SOCKET"] is { Length: > 0 } p ? p : "/run/filter/filter.sock";

    private static byte[] Line(FilterCommand c) => System.Text.Encoding.ASCII.GetBytes(c switch
    {
        FilterCommand.Ping => "{\"cmd\":\"ping\"}\n",
        FilterCommand.Versions => "{\"cmd\":\"versions\"}\n",
        FilterCommand.List => "{\"cmd\":\"list\"}\n",
        FilterCommand.Images => "{\"cmd\":\"images\"}\n",
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    });

    public async Task<FilterAnswer> AskAsync(FilterCommand command, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), limit.Token);
            await socket.SendAsync(Line(command), limit.Token);
            var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            while (true)
            {
                var n = await socket.ReceiveAsync(chunk, limit.Token);
                if (n == 0) break;
                buffer.Write(chunk, 0, n);
                if (buffer.Length > MaxAnswer) return Failed("bad_answer");
                if (chunk[n - 1] == (byte)'\n') break;
            }
            using var doc = JsonDocument.Parse(buffer.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("ok", out var ok) || !root.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.String) return Failed("bad_answer");
            var codeText = code.GetString()!;
            if (ok.ValueKind == JsonValueKind.True && root.TryGetProperty("data", out var data)) return new FilterAnswer(true, "ok", data.Clone());
            // a code of the filter is a short word; anything else is not the filter
            return codeText.Length is > 0 and <= 32 && codeText.All(ch => ch is >= 'a' and <= 'z' or '_') ? Failed(codeText) : Failed("bad_answer");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Failed("unreachable"); }
        catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException or InvalidOperationException) { return Failed("unreachable"); }
        catch (JsonException) { return Failed("bad_answer"); }
    }

    private static FilterAnswer Failed(string code) => new(false, code, default);
}
