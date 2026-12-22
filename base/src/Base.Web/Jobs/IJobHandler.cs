using System.Text.Json;

namespace Base.Web;

/// <summary>One job as its handler sees it: the row of the queue. <see cref="Tries"/> counts this run (1 for the first).</summary>
public sealed record JobContext(long Id, string Kind, string Key, JsonElement Payload, int Tries)
{
    /// <summary>The payload as an object of <typeparamref name="T"/> (web defaults for the names); null for a payload of null.</summary>
    public T? PayloadAs<T>() => Payload.Deserialize<T>(JobPayload.Options);
}

/// <summary>
/// What an app registers for one kind of job (<c>services.AddSingleton&lt;IJobHandler, MyHandler&gt;()</c>; one handler per kind, a second one for the same kind stops the start). The worker (<see cref="JobWorker"/>)
/// calls <see cref="RunAsync"/> for a due job of this kind, one job at a time in the process. A handler that returns has done the job; one that throws is tried again after a back-off until <see cref="MaxTries"/> runs
/// were made, then the job is failed; one that throws <see cref="JobLaterException"/> is put off without counting the run. A handler must be safe to run twice (a run that was cut off by a restart is run again) and should watch the token: it is cancelled when the lease runs out or the server stops.
/// </summary>
public interface IJobHandler
{
    /// <summary>The kind this handler works: 1 to 60 characters of a-z, 0-9, dot, dash and underscore.</summary>
    string Kind { get; }

    /// <summary>How long one run may take. A run that is longer is cancelled and counts as failed; a run whose process died is taken again after this time.</summary>
    TimeSpan Lease => Jobs.DefaultLease;

    /// <summary>How many runs a job gets before it is failed.</summary>
    int MaxTries => Jobs.DefaultMaxTries;

    Task RunAsync(JobContext job, CancellationToken ct);
}
