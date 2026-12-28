using Microsoft.Net.Http.Headers;
using System.Text;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using DockerApp.Docker;

namespace DockerApp.Machine;

/// <summary>The container, how many of the last lines, and whether the person may also read the logs of protected ones.</summary>
public sealed record LogDownloadIn(string Name, int Lines, bool Trusted);

/// <summary>The recent log of a container as the text of a file.</summary>
public sealed record LogDownload(string Text, bool Truncated);

/// <summary>
/// The recent log of a container (at most <see cref="Max"/> lines) as the text of a file for a download. A log may hold what a program printed, so this shows secrets: it needs <c>docker.read</c> like the page and is never a tool for a model (TOOL-04);
/// the logs of protected containers are for those who may write, as everywhere.
/// </summary>
[NoTool("a log may hold a secret that a program printed")]
public sealed class ReadLogDownload(DockerAccess docker) : Service<LogDownloadIn, LogDownload>
{
    public const int Max = DockerEngine.MaxDownloadLines;

    // Docker is asked (a socket call), so this is not a database read
    public override ServiceInfo Info => new(Op.Execute, "docker.read") { Secret = true };

    protected override Error? Validate(LogDownloadIn input) =>
        !EngineNames.IsPlain(input.Name) ? Error.Invalid("invalid", "That is not the name of a container.") : input.Lines is < 1 or > Max ? Error.Invalid("invalid", "That is not a number of lines.") : null;

    protected override async ValueTask<Result<LogDownload>> Run(Call<LogDownloadIn> c)
    {
        var answer = await docker.RecentLogsAsync(c.In.Name, c.In.Lines, c.In.Trusted, c.Ct);
        if (!answer.Ok) return answer.Code switch
        {
            "not_found" => Error.NotFound(),
            "protected" => Error.Forbidden("log_protected", "This log belongs to the core of the machine and is for people who may write."),
            "busy" => Error.Conflict("log_busy", "Docker is busy."),
            _ => Error.Conflict("log_failed", "Docker could not give the log."),
        };
        var text = new StringBuilder();
        foreach (var line in answer.Value!.Lines) text.Append(LogEvents.FileLine(line)).Append('\n');
        return new LogDownload(text.ToString(), answer.Value.Truncated);
    }
}

/// <summary>The door of the download: <c>GET /api/logs/{name}/download</c>, an attachment of plain text. It is a raw door of the app (<c>DoorProof.Session</c>, listed in <see cref="Doors"/>): the session and the permission are checked here, as the stream of the live log does it (SEC-03).</summary>
public static class LogDoors
{
    public const string Download = "/api/logs/{name}/download";

    public static readonly RawDoor[] Doors = [new("GET", Download, DoorProof.Session)];

    public static string DownloadHref(string name) => "/api/logs/" + Uri.EscapeDataString(name) + "/download";

    public static void MapLogDoors(this IEndpointRouteBuilder app) => app.MapGet(Download, async (HttpContext ctx, string name, ReadLogDownload read, TimeProvider time) =>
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
        var result = await scope.Run(read, new LogDownloadIn(name, ReadLogDownload.Max, scope.Allows("docker.write")), ctx.RequestAborted);
        if (!result.Ok) { await errors.WriteAsync(ctx, result.Error!, caller); return Results.Empty; }
        await scope.Sql.ReleaseAsync();
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(name + "-" + time.GetUtcNow().ToString("yyyyMMdd-HHmmss") + ".log");
        ctx.Response.Headers.ContentDisposition = disposition.ToString();
        ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox; frame-ancestors 'none'";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.Text(result.Value.Text, "text/plain; charset=utf-8");
    }).ExcludeFromDescription();
}
