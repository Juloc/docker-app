namespace Base.Accounts;

/// <summary>
/// The emergency access against a lock-out (decision 384): while it is open there is ONE code, new at every opening (the format and the checks of <see cref="SetupCode"/>: compared in constant time, dead after one use),
/// and the page <c>/emergency</c> exists. It opens only at the start of the server, when a person with access to the server asked for it by a file in the data folder (<c>EmergencyOpener</c>), and for <see cref="Window"/> from then on.
/// Nothing of it is stored: a restart forgets it, and no code stands anywhere but in the log line of that start.
/// </summary>
public sealed class EmergencyAccess(TimeProvider clock)
{
    /// <summary>So long the page stays open after the start that opened it.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(30);

    private readonly object _gate = new();
    private SetupCode? _code;
    private DateTimeOffset _until;

    /// <summary>Opens the window with a new code and returns it (for the log line of the start, nowhere else).</summary>
    public string Open()
    {
        lock (_gate)
        {
            _code = new SetupCode();
            _until = clock.GetUtcNow() + Window;
            return _code.Value;
        }
    }

    /// <summary>The code of the open window, or null when it was never opened, has run out or was closed.</summary>
    public SetupCode? Current
    {
        get
        {
            lock (_gate)
            {
                if (_code is not null && clock.GetUtcNow() >= _until) _code = null;
                return _code;
            }
        }
    }

    /// <summary>Closes the window for good (after an administrator was made).</summary>
    public void Close()
    {
        lock (_gate) _code = null;
    }
}
