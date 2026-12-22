using Microsoft.AspNetCore.Http;

namespace Base.Service;

/// <summary>Reads a request body up to a limit and refuses the rest with 413 (a body without a declared length is cut off while it is read).</summary>
public sealed class LimitedBody(Stream inner, long max) : Stream
{
    private long _read;

    /// <summary>The stream this one limits; a second wrap replaces the limit instead of stacking a new one on the old.</summary>
    public Stream Inner => inner;

    /// <summary>How many bytes have been read so far.</summary>
    public long BytesRead => _read;

    private int Count(int n)
    {
        _read += n;
        if (_read > max) throw new BadHttpRequestException("The request is too large.", StatusCodes.Status413PayloadTooLarge);
        return n;
    }

    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Count(await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken));
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => Count(await inner.ReadAsync(buffer, cancellationToken));

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
