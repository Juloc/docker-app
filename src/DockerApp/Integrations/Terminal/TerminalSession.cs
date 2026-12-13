using DockerApp.Docker;
using DockerApp.Stacks;

namespace DockerApp.Terminal;

/// <summary>
/// One open terminal (slice 9): the attached exec, what it wrote (a bounded buffer), what is waiting to be recorded, and the marks the limits look at. Everything that changes is guarded: the writes by one gate, the recording by its own lock, the
/// marks by interlocked numbers. The class has no rules of its own; <see cref="TerminalHub"/> is the one that decides.
/// </summary>
internal sealed class TerminalSession(Guid id, string container, string containerId, string? stack, Actor owner, string execId, ExecStream stream, DateTimeOffset started, TerminalLimits limits)
{
    public Guid Id { get; } = id;
    public string Key { get; } = id.ToString("N");
    public string Container { get; } = container;
    public string ContainerId { get; } = containerId;
    public string? Stack { get; } = stack;
    public Actor Owner { get; } = owner;
    public string ExecId { get; } = execId;
    public ExecStream Stream { get; } = stream;
    public DateTimeOffset Started { get; } = started;
    public TerminalLimits Limits { get; } = limits;
    public TerminalBuffer Buffer { get; } = new();
    public SemaphoreSlim WriteGate { get; } = new(1, 1);
    public CancellationTokenSource Stop { get; } = new();
    public Task Reader { get; set; } = Task.CompletedTask;

    private long _lastActive = started.UtcTicks;
    private int _finished;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>How it ended (a word of <see cref="TerminalRules.Reasons"/>); set by whoever ends it first.</summary>
    public string? Reason { get; private set; }
    public int? Exit { get; set; }
    public DateTimeOffset? Ended { get; set; }
    public bool IsEnded => Volatile.Read(ref _finished) != 0;

    private int _closed;
    /// <summary>The closing work is done too (exit code known, recording and row written): what a reader is told is "ended" only then, so it never sees an end without its exit code.</summary>
    public bool IsClosed => Volatile.Read(ref _closed) != 0;
    public void MarkClosed() => Volatile.Write(ref _closed, 1);

    public DateTimeOffset LastActive => new(Interlocked.Read(ref _lastActive), TimeSpan.Zero);

    public void Touch(DateTimeOffset now) => Interlocked.Exchange(ref _lastActive, now.UtcTicks);

    /// <summary>Claims the end: true for the one caller that does it (the reason is its word).</summary>
    public bool TryFinish(string reason)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return false;
        Reason = reason;
        return true;
    }

    /// <summary>Wakes the readers that wait for something new.</summary>
    public void Signal() => Interlocked.Exchange(ref _changed, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    public Task Changed => _changed.Task;

    // ---- the recording: what is waiting to be written, and how much has been kept

    private readonly object _recording = new();
    private readonly List<TerminalFrame> _pending = [];
    private int _pendingBytes, _nextSeq;
    private long _recordedOutput;

    public long InputBytes { get; private set; }
    public long OutputBytes { get; private set; }
    public bool Truncated { get; private set; }

    /// <summary>Notes input: only its size is kept (what is typed at a prompt that does not echo must not be stored).</summary>
    public void RecordInput(DateTimeOffset at, int bytes)
    {
        lock (_recording)
        {
            InputBytes += bytes;
            _pending.Add(new TerminalFrame(at, 'i', bytes, null));
        }
    }

    /// <summary>Notes output, up to the cap of the recording (<see cref="TerminalRules.MaxRecording"/>): what passes it is counted and not kept, and the recording says it was cut. Output that follows output is one frame (up to 32 KiB).</summary>
    public void RecordOutput(DateTimeOffset at, ReadOnlySpan<byte> bytes)
    {
        lock (_recording)
        {
            OutputBytes += bytes.Length;
            var room = (int)Math.Max(0, TerminalRules.MaxRecording - _recordedOutput);
            if (room < bytes.Length) Truncated = true;
            var keep = bytes[..Math.Min(room, bytes.Length)];
            if (keep.Length == 0) return;
            _recordedOutput += keep.Length;
            if (_pending.Count > 0 && _pending[^1] is { Dir: 'o', Data: { } last } && last.Length + keep.Length <= 32 * 1024)
            {
                var merged = new byte[last.Length + keep.Length];
                last.CopyTo(merged, 0);
                keep.CopyTo(merged.AsSpan(last.Length));
                _pending[^1] = _pending[^1] with { Bytes = merged.Length, Data = merged };
            }
            else _pending.Add(new TerminalFrame(at, 'o', keep.Length, keep.ToArray()));
            _pendingBytes += keep.Length;
        }
    }

    public int PendingBytes { get { lock (_recording) return _pendingBytes; } }

    public bool HasPending { get { lock (_recording) return _pending.Count > 0; } }

    /// <summary>Takes what waits (and the number of its first frame); the caller writes it, and puts it back with <see cref="Restore"/> when that failed.</summary>
    public (int First, List<TerminalFrame> Frames) TakePending()
    {
        lock (_recording)
        {
            var frames = new List<TerminalFrame>(_pending);
            var first = _nextSeq;
            _nextSeq += frames.Count;
            _pending.Clear();
            _pendingBytes = 0;
            return (first, frames);
        }
    }

    public void Restore(int first, List<TerminalFrame> frames)
    {
        lock (_recording)
        {
            _pending.InsertRange(0, frames);
            _nextSeq = first;
            _pendingBytes += frames.Sum(f => f.Data?.Length ?? 0);
        }
    }
}
