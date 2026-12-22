namespace Base.Web;

/// <summary>
/// A handler throws this when its work cannot be done now but can later (a budget of another server is used up): the job goes back to waiting and starts again at <paramref name="until"/>. The run does not count as a try and is no error
/// (nothing is reported and nothing is kept as <c>last_error</c>). The worker keeps the time between 5 seconds and 24 hours from now. A handler must not swallow it with a <c>catch (Exception)</c>.
/// </summary>
public sealed class JobLaterException(DateTimeOffset until) : Exception("The job is put off.")
{
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(5), Longest = TimeSpan.FromHours(24);

    public DateTimeOffset Until { get; } = until;
}
