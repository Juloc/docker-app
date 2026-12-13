using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace DockerApp.Docker;

/// <summary>
/// The check through the proxy, the way a person comes in (DEPLOY-TOOLS 5): connect to the proxy's address (<c>DOCKER_HEALTH_CONNECT</c>, default 127.0.0.1) on the row's port, ask for the host name (with TLS, checked normally, when the row says so) and read the status line. No redirect is
/// followed, no body kept, fifteen seconds for the whole check, the handshake included. False for anything but the status the row names. Virtual so a test can say what the proxy answers.
/// </summary>
public class HealthProbe(IConfiguration configuration)
{
    /// <summary>The time for the whole check (connect, handshake, answer).</summary>
    public TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(15);

    public virtual async Task<bool> OkAsync(DeployHealth health, CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Limit);
            using var client = new TcpClient();
            await client.ConnectAsync(configuration["DOCKER_HEALTH_CONNECT"] is { Length: > 0 } c ? c : "127.0.0.1", health.Port, limit.Token);
            Stream stream = client.GetStream();
            if (health.Tls)
            {
                var tls = new SslStream(stream);
                stream = tls;
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = health.Host }, limit.Token);
            }
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {health.Path} HTTP/1.1\r\nHost: {health.Host}\r\nConnection: close\r\nUser-Agent: docker-app\r\n\r\n"), limit.Token);
            var buffer = new byte[64];
            var n = await stream.ReadAsync(buffer, limit.Token);
            var head = Encoding.ASCII.GetString(buffer, 0, n).Split(' ', 3);
            return head.Length >= 2 && head[0].StartsWith("HTTP/", StringComparison.Ordinal) && int.TryParse(head[1], out var status) && status == health.Status;
        }
        catch (Exception e) when (e is IOException or SocketException or System.Security.Authentication.AuthenticationException or ObjectDisposedException || e is OperationCanceledException && !ct.IsCancellationRequested) { return false; }
    }
}
