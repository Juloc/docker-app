using System.Text;

namespace DockerApp.Docker;

/// <summary>
/// Reads the lines of a stream that has no end (the engine's events) without ever holding more than <paramref name="max"/> bytes of one line: a line that is longer is <see cref="TooLong"/> and the stream is not read further, so a misbehaving
/// socket cannot make the app allocate without bound (a plain <c>ReadLineAsync</c> would first read the whole line and only then be measured).
/// </summary>
public sealed class BoundedLines(Stream stream, int max)
{
    private readonly byte[] _buffer = new byte[8 * 1024];
    private readonly MemoryStream _line = new();
    private int _at, _end;

    /// <summary>Set when a line was longer than the limit: <see cref="ReadAsync"/> then gives null.</summary>
    public bool TooLong { get; private set; }

    /// <summary>The next line (without its line break), or null when the stream ended or a line was too long. A last line without a break counts as a line.</summary>
    public async Task<string?> ReadAsync(CancellationToken ct)
    {
        if (TooLong) return null;
        while (true)
        {
            if (_at == _end)
            {
                _end = await stream.ReadAsync(_buffer, ct);
                _at = 0;
                if (_end == 0)
                {
                    if (_line.Length == 0) return null;
                    return Take();
                }
            }
            var found = Array.IndexOf(_buffer, (byte)'\n', _at, _end - _at);
            var stop = found < 0 ? _end : found;
            if (_line.Length + (stop - _at) > max) { TooLong = true; return null; }
            _line.Write(_buffer, _at, stop - _at);
            if (found < 0) { _at = _end; continue; }
            _at = found + 1;
            return Take();
        }
    }

    private string Take()
    {
        var text = Encoding.UTF8.GetString(_line.GetBuffer(), 0, (int)_line.Length).TrimEnd('\r');
        _line.SetLength(0);
        return text;
    }
}
