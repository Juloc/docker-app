namespace DockerApp.Backup;

/// <summary>
/// The one lock of the work that must never overlap: a machine backup, a restore from a backup (decision 203) and the test restore (decision 206; the test inside a backup run goes under that run's hold). Each takes it in ONE call that also says who holds it, so the check and the take have no gap between them; a backup never starts while a restore
/// runs (it would copy half-replaced data and a stopped stack), and a restore never starts while a backup runs. The holder is a fixed word, <see cref="Backup"/>, <see cref="Restore"/> or <see cref="Test"/>.
/// </summary>
public sealed class MachineJobLock
{
    public const string Backup = "backup", Restore = "restore", Test = "test";

    private readonly object _gate = new();
    private string? _holder;

    /// <summary>Takes the lock for <paramref name="who"/>; false when anyone holds it (see <see cref="Holder"/>).</summary>
    public bool TryTake(string who)
    {
        lock (_gate)
        {
            if (_holder is not null) return false;
            _holder = who;
            return true;
        }
    }

    public void Release(string who)
    {
        lock (_gate) if (_holder == who) _holder = null;
    }

    /// <summary>Who holds the lock now, or null.</summary>
    public string? Holder { get { lock (_gate) return _holder; } }
}
