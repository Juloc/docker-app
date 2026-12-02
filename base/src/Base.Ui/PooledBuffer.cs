using System.Buffers;

namespace Base.Ui;

/// <summary>
/// The buffer a page is written into: an array rented from the shared pool and given back after the answer left. It grows by renting a larger one,
/// so a page that stays within its budget (100 kB) costs no allocation beyond this small object.
/// </summary>
public sealed class PooledBuffer(int capacity = 16 * 1024) : IBufferWriter<byte>, IDisposable
{
    private byte[]? _buffer = ArrayPool<byte>.Shared.Rent(capacity);
    private int _length;

    public int WrittenCount => _length;
    public ReadOnlyMemory<byte> WrittenMemory => _buffer.AsMemory(0, _length);
    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _length);

    public void Advance(int count)
    {
        if (count < 0 || _length + count > Buffer.Length) throw new ArgumentOutOfRangeException(nameof(count));
        _length += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Ensure(sizeHint);
        return Buffer.AsMemory(_length);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Ensure(sizeHint);
        return Buffer.AsSpan(_length);
    }

    private byte[] Buffer => _buffer ?? throw new ObjectDisposedException(nameof(PooledBuffer));

    private void Ensure(int hint)
    {
        var buffer = Buffer;
        var need = Math.Max(hint, 1);
        if (buffer.Length - _length >= need) return;
        var bigger = ArrayPool<byte>.Shared.Rent(Math.Max(buffer.Length * 2, _length + need));
        buffer.AsSpan(0, _length).CopyTo(bigger);
        ArrayPool<byte>.Shared.Return(buffer);
        _buffer = bigger;
    }

    public void Dispose()
    {
        if (_buffer is { } b) ArrayPool<byte>.Shared.Return(b);
        _buffer = null;
    }
}
