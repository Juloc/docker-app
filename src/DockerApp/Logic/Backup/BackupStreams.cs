using System.IO.Pipelines;
using System.Security.Cryptography;

namespace DockerApp.Backup;

/// <summary>
/// A read-only wrapper over the plain content of one piece of the machine backup (decision 188): it counts the bytes and hashes them with SHA-256 as the encryption reads them, so the manifest gets the size and the fingerprint of the PLAIN content
/// without a second pass and without a file. Nothing is kept: only the count and the running hash.
/// </summary>
internal sealed class HashingReadStream(Stream inner) : Stream
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private string? _sha;

    /// <summary>The bytes read so far.</summary>
    public long Size { get; private set; }

    /// <summary>The SHA-256 of what was read, lower-case hex; the hash ends here (call it once, after the last read).</summary>
    public string Sha256() => _sha ??= Convert.ToHexStringLower(_hash.GetHashAndReset());

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int Seen(Span<byte> buffer, int n)
    {
        if (n > 0) { _hash.AppendData(buffer[..n]); Size += n; }
        return n;
    }

    public override int Read(byte[] buffer, int offset, int count) => Seen(buffer.AsSpan(offset, count), inner.Read(buffer, offset, count));

    public override int Read(Span<byte> buffer) => Seen(buffer, inner.Read(buffer));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var n = await inner.ReadAsync(buffer, ct);
        return Seen(buffer.Span, n);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hash.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// A read-only wrapper that watches the progress of whoever reads it. <see cref="SourceIdle"/> is how long a read has been waiting for a byte (the process or the pipe that is read is silent); <see cref="WorkIdle"/> is how long the reader has been away from the
/// stream since its last read ended (the target or the consumer is busy with the bytes it got and does not come back). The two never run together, so a slow source and a stalled consumer are told apart.
/// </summary>
internal sealed class WatchedReadStream(Stream inner) : Stream
{
    private long _readStarted, _readEnded = Environment.TickCount64;
    private volatile bool _inRead;

    private static TimeSpan Since(long tick) => TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - tick));

    public TimeSpan SourceIdle => _inRead ? Since(Interlocked.Read(ref _readStarted)) : TimeSpan.Zero;

    public TimeSpan WorkIdle => _inRead ? TimeSpan.Zero : Since(Interlocked.Read(ref _readEnded));

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private void Begin() { Interlocked.Exchange(ref _readStarted, Environment.TickCount64); _inRead = true; }

    private void End() { Interlocked.Exchange(ref _readEnded, Environment.TickCount64); _inRead = false; }

    public override int Read(byte[] buffer, int offset, int count)
    {
        Begin();
        try { return inner.Read(buffer, offset, count); }
        finally { End(); }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        Begin();
        try { return await inner.ReadAsync(buffer, ct); }
        finally { End(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>The end of one target in the fan-out: a bounded pipe (a few records in memory, nothing on a disk) that the target's put reads, and the flags the two sides share.</summary>
internal sealed class StreamSink
{
    /// <summary>At most about one megabyte waits in the pipe: the slowest target holds the others back by that much, never by more.</summary>
    private static readonly PipeOptions Options = new(pauseWriterThreshold: 1 << 20, resumeWriterThreshold: 1 << 19, minimumSegmentSize: 64 * 1024, useSynchronizationContext: false);

    public Pipe Pipe { get; } = new(Options);

    /// <summary>The target's put has ended (it took the file or it failed): nothing is written to it any more.</summary>
    public volatile bool Dead;

    /// <summary>The producer failed: the put that fails now is not the target's fault.</summary>
    public volatile bool Aborted;

    public Task Put { get; set; } = Task.CompletedTask;
}

/// <summary>Every target of the fan-out is gone: nobody takes the file any more.</summary>
internal sealed class NoTargetLeft : Exception;

/// <summary>
/// A write-only stream that copies what is written to the pipe of every sink that is still alive (the encrypted bytes of one piece go to every target as they are made). A write waits while a pipe is full. A sink whose reader has ended is dropped from
/// then on; when none is left the write throws <see cref="NoTargetLeft"/>. <see cref="Written"/> counts the bytes of the stream itself, once.
/// </summary>
internal sealed class FanOutStream(IReadOnlyList<StreamSink> sinks) : Stream
{
    public long Written { get; private set; }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
        var taken = false;
        foreach (var sink in sinks)
        {
            if (sink.Dead) continue;
            var result = await sink.Pipe.Writer.WriteAsync(buffer, ct);
            if (result.IsCompleted || result.IsCanceled && sink.Dead) sink.Dead = true; else taken = true;      // a cancelled flush is the end of a target that stalled: it is dropped
        }
        Written += buffer.Length;
        if (!taken) throw new NoTargetLeft();
    }
}
