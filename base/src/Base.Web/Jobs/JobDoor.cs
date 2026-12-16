using Base.Accounts;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web;

/// <summary>The path of the door that lets a hub follow the jobs with steps of this app (listed with its proof in <see cref="RawDoors.All"/>; no own door and no declared endpoint may lie on it).</summary>
public static class JobPaths
{
    public const string Events = "/api/jobs/v1";
}

/// <summary>
/// The door of the jobs with steps (decision 785): <c>GET /api/jobs/v1?job=&lt;id&gt;&amp;since=&lt;seq&gt;&amp;wait=&lt;seconds&gt;</c> answers the events of ONE run after <c>since</c>; without <c>job</c> it answers the list of runs that changed after the global cursor <c>since</c>.
/// <c>wait</c> (0 to 25, default 0) makes it a long poll: it holds the answer until there is something new. Its proof is the key of a connected app that holds the scope <c>jobs</c> (<see cref="ConnectScope.Jobs"/>, which the app lists in its
/// <c>ConnectOptions.Scopes</c>) as a Bearer token, like an own door of SEC-07: the session cookie is never read, no Origin or form token is asked, wrong keys are counted per address, a right key is never locked out, and anything but a passing key is 401.
/// It reads only (GET), only the runs and events of THIS app that the app itself runs (a run whose actor is a person is not listed, answers 404 and no answer names an actor), with at most 16 waits at a time of all callers and 8 of one, and a run's events only for the run that was asked for. It is no tool of the AI door and has no <c>[Tool]</c> service.
/// </summary>
internal static class JobDoor
{
    public static void MapJobDoor(this IEndpointRouteBuilder app) => app.MapGet(JobPaths.Events, HandleAsync).ExcludeFromDescription();

    private static async Task HandleAsync(HttpContext ctx, ConnectedApps connected, JobRuns runs)
    {
        if (!await connected.PassAsync(ctx, ConnectScope.JobsKey))
        {
            ctx.Response.Headers.WWWAuthenticate = "Bearer";
            await JobJson.Fail(ctx, StatusCodes.Status401Unauthorized, "unauthorized", "A key with the right to follow jobs is needed.");
            return;
        }
        var caller = ConnectedApps.Current(ctx)?.Id.ToString() ?? "?";           // the waiting is counted per caller
        var job = ctx.Request.Query["job"];
        if (job.Count == 0) { await runs.WriteDoorListAsync(ctx, caller); return; }
        if (job.Count != 1 || !long.TryParse(job[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)) { await JobJson.Bad(ctx); return; }
        await runs.WriteDoorAnswerAsync(ctx, id, caller);
    }
}
