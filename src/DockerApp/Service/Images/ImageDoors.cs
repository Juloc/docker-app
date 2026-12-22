using System.Globalization;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web;

namespace DockerApp.Images;

/// <summary>
/// The two doors of a build's page (decision 208): <c>GET /api/images/builds/{job}/job</c>, the poll of the job panel, and <c>GET /api/images/builds/{build}/log</c>, the kept log as a file. Both take a signed-in person who may read the app; the log is
/// masked where it is made.
/// </summary>
public static class ImageDoors
{
    public const string Job = "/api/images/builds/{id}/job", Log = "/api/images/builds/{id}/log";

    public static readonly RawDoor[] Doors = [new("GET", Job, DoorProof.Session), new("GET", Log, DoorProof.Session)];

    public static string JobHref(long job) => "/api/images/builds/" + job.ToString(CultureInfo.InvariantCulture) + "/job";

    public static string LogHref(long build) => "/api/images/builds/" + build.ToString(CultureInfo.InvariantCulture) + "/log";

    public static void MapImageDoors(this IEndpointRouteBuilder app)
    {
        Map(app, Job, async (ctx, number) =>
        {
            var runs = ctx.RequestServices.GetRequiredService<JobRuns>();
            if (await runs.FindAsync(number, ctx.RequestAborted) is not { Kind: BuildDesk.JobKind }) return false;
            await runs.WriteAnswerAsync(ctx, number);
            return true;
        });
        Map(app, Log, async (ctx, number) =>
        {
            var store = ctx.RequestServices.GetRequiredService<BuildStore>();
            var live = ctx.RequestServices.GetRequiredService<BuildDesk>().Live(number);
            IReadOnlyList<BuildLine> lines;
            if (live is not null) lines = live.Snapshot().Lines;
            else
            {
                await using var tx = await SqlTx.BeginAsync(ctx.RequestServices.GetRequiredService<Npgsql.NpgsqlDataSource>(), ctx.RequestAborted);
                lines = await store.LogAsync(tx, number, ctx.RequestAborted);
            }
            if (lines.Count == 0) return false;
            var text = new StringBuilder();
            foreach (var l in lines) text.Append(l.At.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append(' ').Append(l.Text).Append('\n');
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            ctx.Response.Headers.ContentDisposition = "attachment; filename=\"build-" + number.ToString(CultureInfo.InvariantCulture) + ".log\"";
            await ctx.Response.WriteAsync(text.ToString(), ctx.RequestAborted);
            return true;
        });
    }

    private static void Map(IEndpointRouteBuilder routes, string path, Func<HttpContext, long, Task<bool>> answer) => routes.MapGet(path, async (HttpContext ctx, string id) =>
    {
        SecurityHeaders.Apply(ctx);
        ctx.Response.Headers.CacheControl = "no-store";
        var errors = ctx.RequestServices.GetRequiredService<ErrorPages>();
        if (!RequestChecks.FetchSiteOk(ctx.Request)) { await errors.WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused.")); return Results.Empty; }
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        var caller = await scope.ResolveCallerAsync(ctx.Request.Cookies[Cookies.SessionName(app, ctx.Request.IsHttps)], ctx.RequestAborted);
        if (caller is null) { await errors.WriteAsync(ctx, Error.Unauthorized()); return Results.Empty; }
        if (!scope.Allows("docker.read")) { await errors.WriteAsync(ctx, Error.Forbidden("forbidden", "Not allowed."), caller); return Results.Empty; }
        await scope.Sql.ReleaseAsync();
        if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || !await answer(ctx, number)) await errors.WriteAsync(ctx, Error.NotFound(), caller);
        return Results.Empty;
    }).ExcludeFromDescription();
}
