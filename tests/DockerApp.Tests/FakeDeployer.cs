using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DockerApp.Tests;

/// <summary>A stand-in for the deployer on a unix socket: it checks the signature like the real one (a line that is not signed with the key is answered with <c>bad_signature</c>), records the jobs it was sent, and answers from a delegate.</summary>
internal sealed class FakeDeployer : IAsyncDisposable
{
    public static readonly byte[] Key = Encoding.ASCII.GetBytes(new string('k', 40));
    private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("fakedeployer");

    public string Path { get; }
    public string KeyPath { get; }
    public string HealthPath { get; }
    public List<JsonElement> Jobs { get; } = [];
    public TimeSpan Delay { get; set; }

    /// <summary>What the fake answers (one line of JSON) to a command and its job.</summary>
    public Func<string, JsonElement, string> Answer { get; set; } = (_, _) => "{\"ok\":true,\"code\":\"ok\",\"data\":{}}";

    public FakeDeployer(string health = "{}")
    {
        Path = System.IO.Path.Combine(_dir.FullName, "d.sock");
        KeyPath = System.IO.Path.Combine(_dir.FullName, "signing.key");
        HealthPath = System.IO.Path.Combine(_dir.FullName, "health.json");
        File.WriteAllBytes(KeyPath, Key);
        File.WriteAllText(HealthPath, health);
        _listener.Bind(new UnixDomainSocketEndPoint(Path));
        _listener.Listen(16);
        _loop = Task.Run(AcceptAsync);
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested) { var peer = await _listener.AcceptAsync(_stop.Token); _ = Task.Run(() => ServeAsync(peer)); }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task ServeAsync(Socket peer)
    {
        using (peer)
        {
            try
            {
                var buffer = new byte[16 * 1024];
                var n = await peer.ReceiveAsync(buffer, _stop.Token);
                using var envelope = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, n).TrimEnd('\n'));
                var text = envelope.RootElement.GetProperty("job").GetString()!;
                var sig = Convert.ToHexString(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
                string reply;
                if (sig != envelope.RootElement.GetProperty("sig").GetString()) reply = "{\"ok\":false,\"code\":\"bad_signature\"}";
                else
                {
                    var job = JsonDocument.Parse(text).RootElement.Clone();
                    lock (Jobs) Jobs.Add(job);
                    if (Delay > TimeSpan.Zero) await Task.Delay(Delay, _stop.Token);
                    reply = Answer(job.GetProperty("cmd").GetString()!, job);
                }
                await peer.SendAsync(Encoding.UTF8.GetBytes(reply + "\n"), _stop.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or JsonException) { }
        }
    }

    public string[] Cmds() { lock (Jobs) return [.. Jobs.Select(j => j.GetProperty("cmd").GetString()!)]; }

    private bool _disposed;

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        _listener.Dispose();
        try { await _loop; } catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
        _dir.Delete(true);
    }
}
