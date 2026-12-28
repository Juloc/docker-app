namespace DockerApp;

/// <summary>
/// A person's click never waits for a registry or a forge: the work runs on under the app's own token, and the answer comes after at most a second. When it was done by then, its own answer; else "behind", and what it does is seen where its result is
/// kept (the history, the row of a source, the list of the tests).
/// </summary>
public static class Behind
{
    public static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(900);

    public static async ValueTask<T> Soon<T>(Task<T> work, T behind, ILogger log)
    {
        if (await Task.WhenAny(work, Task.Delay(Patience)) == work) return await work;
        _ = work.ContinueWith(t => log.LogError(t.Exception, "Work that went on behind a click failed"), TaskContinuationOptions.OnlyOnFaulted);
        return behind;
    }
}
