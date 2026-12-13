using System.Net.Sockets;

namespace DockerApp.Docker;

/// <summary>
/// The two directions of an attached terminal (slice 9, decision 77): what Docker's <c>exec start</c> turns the connection into after its <c>101 Switching Protocols</c>. With a terminal (<c>Tty</c>) the bytes are raw, no frames: what is
/// read is what the program wrote, what is written is what a keyboard sends. Disposing closes the connection, which ends the terminal's program (its pty hangs up).
/// </summary>
public sealed class ExecStream : IAsyncDisposable
{
    private readonly NetworkStream _stream;

    internal ExecStream(NetworkStream stream) => _stream = stream;

    /// <summary>Reads what the program wrote: 0 when it has ended (or the connection is closed).</summary>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        try { return await _stream.ReadAsync(buffer, ct); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException) { return 0; }
    }

    /// <summary>Sends keys to the program.</summary>
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        try { await _stream.WriteAsync(data, ct); await _stream.FlushAsync(ct); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException) { throw new IOException("The terminal is closed.", e); }
    }

    public ValueTask DisposeAsync()
    {
        _stream.Dispose();
        return ValueTask.CompletedTask;
    }
}
