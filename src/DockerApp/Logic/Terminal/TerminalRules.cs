using System.Globalization;
using System.Text;

namespace DockerApp.Terminal;

/// <summary>The limits of the terminals, from the installation's settings (OPS-03), each held inside its range.</summary>
public sealed record TerminalLimits(int MaxSessions, TimeSpan Idle, TimeSpan MaxAge, int KeepDays)
{
    public static readonly TerminalLimits Default = new(TerminalRules.DefaultMaxSessions, TimeSpan.FromMinutes(TerminalRules.DefaultIdleMinutes), TimeSpan.FromMinutes(TerminalRules.DefaultMaxMinutes), TerminalRules.DefaultKeepDays);
}

/// <summary>
/// The rules of the terminals, pure (slice 9, decision 77): the settings and their ranges, the bounds that keep memory and the recording small, the shape of an id, and what a screen's bytes are as plain text (for an AI that reads, and for the
/// page of a recording). Nothing here reads a clock, a socket or the database.
/// </summary>
public static class TerminalRules
{
    public const string MaxSessionsKey = "terminal.maxSessions", IdleMinutesKey = "terminal.idleMinutes", MaxMinutesKey = "terminal.maxMinutes", KeepDaysKey = "terminal.keepDays";

    public const int DefaultMaxSessions = 4, MinMaxSessions = 1, MaxMaxSessions = 20,
        DefaultIdleMinutes = 15, MinIdleMinutes = 1, MaxIdleMinutes = 240,
        DefaultMaxMinutes = 120, MinMaxMinutes = 5, MaxMaxMinutes = 1440,
        DefaultKeepDays = 7, MinKeepDays = 1, MaxKeepDays = 90;

    /// <summary>What a session keeps of the output for a reader that comes late or lost a piece (256 KiB), what its recording keeps in all (2 MiB of output), what one send may carry (16 KiB) and what one read of the engine gives (8 KiB).</summary>
    public const int MaxBuffer = 256 * 1024, MaxRecording = 2 * 1024 * 1024, MaxInput = 16 * 1024, ReadChunk = 8 * 1024;

    /// <summary>How long a session that ended stays known (so a reader that comes a moment late still learns how it ended).</summary>
    public static readonly TimeSpan EndedKept = TimeSpan.FromMinutes(2);

    /// <summary>The words a session ends with (the history's close line and the recording say them): the person or the AI closed it, the shell ended, nobody typed for too long, it ran too long, the app stopped.</summary>
    public static readonly string[] Reasons = ["closed", "ended", "idle", "too_long", "shutdown", "lost"];

    /// <summary>The kind of an outbox message that tells the owner an AI opened a terminal (decision 64).</summary>
    public const string AiOpenedMessage = "terminal.ai_open";

    public static bool IsId(string? id) => id is { Length: 32 } && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static int Int(IReadOnlyDictionary<string, string> stored, string key, int min, int max, int fallback) =>
        stored.TryGetValue(key, out var json) && int.TryParse(json, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, min, max) : fallback;

    /// <summary>The limits from the stored installation settings (JSON by key); anything missing or unreadable is the default, a wrong number is clamped.</summary>
    public static TerminalLimits Read(IReadOnlyDictionary<string, string> stored) => new(
        Int(stored, MaxSessionsKey, MinMaxSessions, MaxMaxSessions, DefaultMaxSessions),
        TimeSpan.FromMinutes(Int(stored, IdleMinutesKey, MinIdleMinutes, MaxIdleMinutes, DefaultIdleMinutes)),
        TimeSpan.FromMinutes(Int(stored, MaxMinutesKey, MinMaxMinutes, MaxMaxMinutes, DefaultMaxMinutes)),
        Int(stored, KeepDaysKey, MinKeepDays, MaxKeepDays, DefaultKeepDays));

    /// <summary>
    /// What a terminal's bytes say as text, for a reader that is not a screen: the escape sequences (colours, cursor moves, titles) are left out, a carriage return before a line feed goes, a lone one starts the line again (what follows
    /// replaces it), a backspace takes the character before it, the bell and other control characters go. It is a text, not a picture of the screen: a program that draws with the cursor (an editor) is not readable this way.
    /// </summary>
    public static string Plain(string text)
    {
        var lines = new List<StringBuilder> { new() };
        var line = lines[0];
        var col = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\u001b')
            {
                i = SkipEscape(text, i);
                continue;
            }
            switch (ch)
            {
                case '\n': lines.Add(line = new StringBuilder()); col = 0; break;
                case '\r': col = 0; break;
                case '\b': if (col > 0) col--; break;
                case '\t': Put(line, ref col, ' '); while (col % 8 != 0) Put(line, ref col, ' '); break;
                default:
                    if (ch >= ' ' && ch != '\u007f') Put(line, ref col, ch);
                    break;
            }
        }
        return string.Join('\n', lines.Select(l => l.ToString().TrimEnd(' ')));
    }

    private static void Put(StringBuilder line, ref int col, char ch)
    {
        if (col < line.Length) line[col] = ch;
        else { while (line.Length < col) line.Append(' '); line.Append(ch); }
        col++;
    }

    /// <summary>The index of the last character of the escape sequence that starts at <paramref name="at"/> (CSI, OSC, a two-character escape).</summary>
    private static int SkipEscape(string text, int at)
    {
        if (at + 1 >= text.Length) return at;
        var next = text[at + 1];
        if (next == '[')
        {
            var i = at + 2;
            while (i < text.Length && text[i] is >= (char)0x20 and <= (char)0x3f) i++;       // parameters and intermediates
            return i < text.Length ? i : text.Length - 1;
        }
        if (next == ']')
        {
            for (var i = at + 2; i < text.Length; i++)
            {
                if (text[i] == '\u0007') return i;
                if (text[i] == '\u001b' && i + 1 < text.Length && text[i + 1] == '\\') return i + 1;
            }
            return text.Length - 1;
        }
        return at + 1;
    }
}

/// <summary>
/// What a session keeps of its output (slice 9): the newest <see cref="TerminalRules.MaxBuffer"/> bytes with the offset of the first one, so a reader asks "from offset N" and gets what came since (or what is left of it: <see cref="Read"/> says
/// when the oldest part was already dropped). Memory is bounded by the cap and nothing else. One writer, many readers: guarded by its own lock.
/// </summary>
public sealed class TerminalBuffer(int cap = TerminalRules.MaxBuffer)
{
    private readonly object _gate = new();
    private byte[] _data = new byte[4096];
    private int _length;

    /// <summary>The offset of the first byte held; <see cref="End"/> is the offset after the last one (the total ever written).</summary>
    public long Start { get; private set; }

    public long End { get { lock (_gate) return Start + _length; } }

    public void Append(ReadOnlySpan<byte> bytes)
    {
        lock (_gate)
        {
            if (bytes.Length >= cap) { Start += _length + (bytes.Length - cap); _length = 0; bytes = bytes[^cap..]; }
            var need = _length + bytes.Length;
            if (need > cap)
            {
                var drop = need - cap;
                Buffer.BlockCopy(_data, drop, _data, 0, _length - drop);
                _length -= drop;
                Start += drop;
            }
            if (_length + bytes.Length > _data.Length) Array.Resize(ref _data, Math.Min(cap, Math.Max(_data.Length * 2, _length + bytes.Length)));
            bytes.CopyTo(_data.AsSpan(_length));
            _length += bytes.Length;
        }
    }

    /// <summary>The bytes from an offset on (at most <paramref name="max"/>), the offset they really start at (later than asked when the oldest part is gone) and the offset to ask next.</summary>
    public (byte[] Bytes, long From, long Next) Read(long from, int max = int.MaxValue)
    {
        lock (_gate)
        {
            var begin = Math.Clamp(from, Start, Start + _length);
            var count = (int)Math.Min(Start + _length - begin, max);
            var bytes = _data.AsSpan((int)(begin - Start), count).ToArray();
            return (bytes, begin, begin + count);
        }
    }
}
