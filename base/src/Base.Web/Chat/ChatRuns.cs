using Base.Service;
using Base.Ui;

namespace Base.Web;

/// <summary>
/// The answers that run, so that a page loaded again or a lost connection finds its answer (<see cref="ChatRun"/>). In memory, per person and chat: only the person who started a run finds it, one runs per chat,
/// a finished one stays ten minutes, and the number is bounded. A restart forgets them; the app has stored what it needs. Registered by the base: a service takes it in its constructor.
/// </summary>
public sealed class ChatRuns(TextCatalog texts, Assets assets, TimeProvider clock, Zones? zones = null, ShellInfo? shell = null)
{
    private const int PerPerson = 8, All = 200;
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(10), Longest = TimeSpan.FromMinutes(30);

    private readonly Lock _gate = new();
    private readonly Dictionary<(Guid Person, string Chat), ChatRun> _runs = [];

    /// <summary>
    /// A new run for this chat; null while one runs (the answer is then <c>409 turn_running</c>), or while too many run. <paramref name="language"/> is what the page sent (<c>lang</c>), used for a person who has not chosen one.
    /// </summary>
    public ChatRun? Start(Caller caller, string chat, string question, string? language = null, bool canAgain = false)
    {
        var chosen = caller.Language == Caller.DefaultLanguage ? language : caller.Language;
        lock (_gate)
        {
            Sweep();
            var key = (caller.UserId, chat);
            if (_runs.TryGetValue(key, out var old) && old.State == ChatState.Running) return null;
            if (_runs.Count(r => r.Key.Person == caller.UserId && r.Value.State == ChatState.Running) >= PerPerson || _runs.Count >= All) return null;
            var run = new ChatRun(question, texts.For(chosen, null), assets, shell?.FilledIcons ?? false, zones?.For(caller), clock) { CanAgain = canAgain };
            _runs[key] = run;
            return run;
        }
    }

    /// <summary>The run of this chat of this person, running or just ended; with <paramref name="question"/> only when it answers that question.</summary>
    public ChatRun? Find(Caller caller, string chat, string? question = null)
    {
        lock (_gate)
        {
            Sweep();
            return _runs.TryGetValue((caller.UserId, chat), out var run) && (question is null || run.Question == question) ? run : null;
        }
    }

    private void Sweep()
    {
        var now = clock.GetUtcNow();
        foreach (var (key, run) in _runs.ToArray())
        {
            if (run.State == ChatState.Running && now - run.Started > Longest) run.Fail();
            else if (run.State != ChatState.Running && now - run.Ended > Kept) { _runs.Remove(key); run.Dispose(); }
        }
    }
}
