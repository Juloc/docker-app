using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;

namespace DockerApp.Backup;

/// <summary>
/// The poll of the job panel on the page of the backup: <c>GET /api/backup/job/{id}?since=n&amp;wait=s</c> answers the events of ONE run of the machine backup (the JSON of <see cref="JobRuns.WriteAnswerAsync"/>). A raw door of the app
/// (<c>DoorProof.Session</c>): the session and the permission of the page (<c>base.settings</c>) are checked here (SEC-03), and a run of any other kind is "no such job".
/// </summary>
public static class BackupDoors
{
    public const string Job = "/api/backup/job/{id}";

    /// <summary>The same poll for a restore from a machine backup (decision 203): <c>GET /api/restore/job/{id}</c>.</summary>
    public const string RestoreJob = "/api/restore/job/{id}";

    public static readonly RawDoor[] Doors = [new("GET", Job, DoorProof.Session), new("GET", RestoreJob, DoorProof.Session)];

    public static string JobHref(long id) => "/api/backup/job/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string RestoreHref(long id) => "/api/restore/job/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static void MapBackupDoors(this IEndpointRouteBuilder app)
    {
        Map(app, Job, BackupDesk.JobKind);
        Map(app, RestoreJob, RestoreRules.JobKind);
    }

    private static void Map(IEndpointRouteBuilder routes, string path, string kind) => routes.MapGet(path, async (HttpContext ctx, string id, JobRuns runs) =>
    {
        SecurityHeaders.Apply(ctx);
        ctx.Response.Headers.CacheControl = "no-store";
        var errors = ctx.RequestServices.GetRequiredService<ErrorPages>();
        if (!RequestChecks.FetchSiteOk(ctx.Request)) { await errors.WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused.")); return Results.Empty; }
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var request = ctx.Request;
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        // the session of a window of the desk counts too, and a renewed one goes back to the browser (as in the base's own doors)
        var cookie = Cookies.ReadSession(app, request);
        var caller = await scope.ResolveCallerAsync(cookie.Value, ctx.RequestAborted);
        if (scope.NewSessionToken is { } fresh) Cookies.WriteSession(ctx.Response, request, app, fresh, cookie.Framed);
        if (caller is null) { await errors.WriteAsync(ctx, Error.Unauthorized()); return Results.Empty; }
        if (!scope.Allows(BasePermissions.Settings)) { await errors.WriteAsync(ctx, Error.Forbidden("forbidden", "Not allowed."), caller); return Results.Empty; }
        await scope.Sql.ReleaseAsync();
        if (!long.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var run) || await runs.FindAsync(run, ctx.RequestAborted) is not { } found || found.Kind != kind) { await errors.WriteAsync(ctx, Error.NotFound(), caller); return Results.Empty; }
        await runs.WriteAnswerAsync(ctx, run);
        return Results.Empty;
    }).ExcludeFromDescription();
}
