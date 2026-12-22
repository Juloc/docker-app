namespace Base.Web;

/// <summary>
/// How many requests of the tool door that are, or may be, larger than <see cref="ToolDoorOptions.MaxBodyBytes"/> (a call of a file tool) are being read at one time: at most <see cref="PerCaller"/> of one caller and <see cref="Total"/> of the app, so a few
/// callers cannot hold the memory of many files at once. A request that cannot get a slot is answered 429 <c>busy</c> before its body is read.
/// </summary>
internal sealed class ToolBodySlots
{
    public const int PerCaller = 2, Total = 4;

    private readonly Dictionary<string, int> _by = [];
    private int _total;

    /// <summary>A slot for this caller, or null when the caller or the app has none left. Disposed (once) it is given back.</summary>
    public IDisposable? TryEnter(string caller)
    {
        lock (_by)
        {
            _by.TryGetValue(caller, out var n);
            if (n >= PerCaller || _total >= Total) return null;
            _by[caller] = n + 1;
            _total++;
        }
        return new Slot(this, caller);
    }

    private void Leave(string caller)
    {
        lock (_by)
        {
            _total--;
            if (_by.TryGetValue(caller, out var n)) { if (n <= 1) _by.Remove(caller); else _by[caller] = n - 1; }
        }
    }

    private sealed class Slot(ToolBodySlots owner, string caller) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) owner.Leave(caller); }
    }
}
