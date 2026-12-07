using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace DockerApp.Docker;

/// <summary>
/// Docker's log stream into lines. A container without a terminal sends frames (a header of eight bytes: the stream, three zeros, the length); one with a terminal sends plain text. Every line is cut to a length,
/// loses its colour codes and control characters, and comes out as a <see cref="LogLine"/>: the time Docker wrote, whether it came from the error stream, and the message. A frame larger than <see cref="MaxFrame"/>
/// is refused (<see cref="InvalidDataException"/>), so a wrong stream cannot make the app hold a gigabyte.
/// </summary>
public sealed partial class LogDecoder(Action<LogLine> emit)
{
    public const int MaxFrame = 1024 * 1024, LineChars = 500;

    [GeneratedRegex(@"^([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{8,20}Z) (.*)\z", RegexOptions.Singleline)] private static partial Regex Stamp();
    [GeneratedRegex(@"\x1b\[[0-9;?]*[ -/]*[@-~]")] private static partial Regex Ansi();
    [GeneratedRegex(@"[\x00-\x08\x0b-\x1f\x7f-\x9f]")] private static partial Regex Control();

    private readonly List<byte> _buffer = [];
    private bool? _frames;                                      // null: not yet known
    private readonly byte[][] _partial = [[], [], []];          // by stream: 1 out, 2 err

    public void Feed(ReadOnlySpan<byte> data)
    {
        _buffer.AddRange(data.ToArray());
        while (true)
        {
            if (_frames is null)
            {
                if (_buffer.Count < 8) return;
                _frames = _buffer[0] is 0 or 1 or 2 && _buffer[1] == 0 && _buffer[2] == 0 && _buffer[3] == 0;
            }
            if (_frames == false)
            {
                var all = _buffer.ToArray();
                _buffer.Clear();
                Lines(1, all);
                return;
            }
            if (_buffer.Count < 8) return;
            var size = BinaryPrimitives.ReadUInt32BigEndian(_buffer.GetRange(4, 4).ToArray());
            if (size > MaxFrame) throw new InvalidDataException("A frame of the log stream is too large.");
            if (_buffer.Count < 8 + size) return;
            var stream = _buffer[0];
            var payload = _buffer.GetRange(8, (int)size).ToArray();
            _buffer.RemoveRange(0, 8 + (int)size);
            Lines(stream == 2 ? 2 : 1, payload);
        }
    }

    private void Lines(int stream, byte[] payload)
    {
        var parts = new List<byte[]>();
        var joined = new List<byte>(_partial[stream]);
        joined.AddRange(payload);
        var start = 0;
        for (var i = 0; i < joined.Count; i++)
            if (joined[i] == (byte)'\n') { parts.Add(joined.GetRange(start, i - start).ToArray()); start = i + 1; }
        var rest = joined.GetRange(start, joined.Count - start).ToArray();
        if (rest.Length > 8 * LineChars) { parts.Add(rest); rest = []; }          // a line that never ends is cut here
        _partial[stream] = rest;
        foreach (var part in parts) emit(Line(stream, part));
    }

    /// <summary>The end of the stream: what is left of a line is a line.</summary>
    public void Finish()
    {
        if (_frames is null && _buffer.Count > 0) { var all = _buffer.ToArray(); _buffer.Clear(); Lines(1, all); }
        foreach (var stream in new[] { 1, 2 })
            if (_partial[stream].Length > 0) { var rest = _partial[stream]; _partial[stream] = []; emit(Line(stream, rest)); }
    }

    private static LogLine Line(int stream, byte[] raw)
    {
        var line = Encoding.UTF8.GetString(raw).TrimEnd('\r');
        var when = "";
        if (Stamp().Match(line) is { Success: true } m) { when = m.Groups[1].Value; line = m.Groups[2].Value; }
        line = Control().Replace(Ansi().Replace(line, ""), " ");
        return new LogLine(when, stream == 2, line.Length > LineChars ? line[..LineChars] : line);
    }
}
