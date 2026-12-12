using System.Buffers;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Base.Web.Files;

/// <summary>How many uploads one person may have running at once (FILE-01): each holds a temporary file until it is done, and the quota only counts what is stored.</summary>
public sealed class FileUploads
{
    public const int PerPerson = 3;

    private readonly ConcurrentDictionary<Guid, int> _running = new();

    /// <summary>A place for one more upload of the person, or null when they have <see cref="PerPerson"/> running. Dispose it when the upload ends, however it ends.</summary>
    public IDisposable? TryEnter(Guid person)
    {
        var now = _running.AddOrUpdate(person, 1, (_, n) => n + 1);
        if (now <= PerPerson) return new Place(this, person);
        Leave(person);
        return null;
    }

    private void Leave(Guid person)
    {
        if (_running.AddOrUpdate(person, 0, (_, n) => n - 1) <= 0) _running.TryRemove(new KeyValuePair<Guid, int>(person, 0));
    }

    private sealed class Place(FileUploads owner, Guid person) : IDisposable
    {
        private int _left;
        public void Dispose() { if (Interlocked.Exchange(ref _left, 1) == 0) owner.Leave(person); }
    }
}

/// <summary>
/// The three doors of the file part (decision 407), none of them a page and each listed in <c>RawDoors.Files</c> with its proof (SEC-03):
/// <list type="bullet">
/// <item><c>POST /files/upload</c> (session): a multipart form that <see cref="FileDrop"/> draws, streamed. The origin and the fetch site are checked first (SEC-04), then the session, then the limits and the quota; the FIRST part must be the session's form token and
/// no byte of a file is read before it is right. The file is written to a temporary file while it is counted and hashed, and the upload stops (and the temporary file goes) the moment it is larger than the setting or the person's space would be used up (FILE-01). The answer is
/// always a redirect to a local path (the <c>return</c> field, default <c>/files</c>) with a hint, so it works without script.</item>
/// <item><c>GET /files/{id}</c> (session): the owner's download, or a person the app's <see cref="IFileAccess"/> lets read it (FILE-03).</item>
/// <item><c>GET /f/{token}</c> (the token of a link): the public door (FILE-04), only for an app with <see cref="FilesOptions.Share"/>.</item>
/// </list>
/// </summary>
internal static class FileDoors
{
    /// <summary>Room the multipart framing and the few small fields need beyond the file: a request of <c>MaxFile + Slack</c> bytes at most is read.</summary>
    private const int Slack = 256 * 1024;

    /// <summary>The largest declared body any person may send before the settings are even read: the largest allowed file plus the slack.</summary>
    private static readonly long HardCap = FileRules.Bytes(FileRules.MaxMbLimit) + Slack;

    private const int PerMinute = 60, MissesPerMinute = 10, FieldBytes = 1024;

    public static void MapFileDoors(this IEndpointRouteBuilder app, FilesOptions options)
    {
        app.MapPost(FilePaths.Upload, UploadAsync).ExcludeFromDescription();
        app.MapGet(FilePaths.DownloadPattern, DownloadAsync).ExcludeFromDescription();
        app.MapGet(FilePaths.ThumbPattern, ThumbAsync).ExcludeFromDescription();
        if (options.Share) app.MapGet(FilePaths.PublicPattern, PublicAsync).ExcludeFromDescription();
    }

    internal static ErrorPages Errors(HttpContext ctx) => ctx.RequestServices.GetRequiredService<ErrorPages>();

    /// <summary>The session check of a door that is no page (also the desk's icon door): the caller, or the 401 is already written and null comes back.</summary>
    internal static async Task<(RequestScope Scope, Caller Caller)?> SessionAsync(HttpContext ctx)
    {
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        scope.SetClient(ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx));
        var request = ctx.Request;
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        var caller = await scope.ResolveCallerAsync(request.Cookies[Cookies.SessionName(app, request.IsHttps)], ctx.RequestAborted);
        if (scope.NewSessionToken is { } fresh) ctx.Response.Cookies.Append(Cookies.SessionName(app, request.IsHttps), fresh, Cookies.Options(request, TimeSpan.FromDays(Cookies.SessionDays)));
        if (caller is null) { await Errors(ctx).WriteAsync(ctx, Error.Unauthorized()); return null; }
        return (scope, caller);
    }

    // ---- upload ----

    /// <summary>The words of what went wrong, as the keys of the texts the next page shows (<c>files.err_*</c>).</summary>
    private static string HintFor(string code) => code switch
    {
        "files.too_large" => "files.err_too_large",
        "files.quota" => "files.err_quota",
        "files.too_many" => "files.err_too_many",
        "files.empty" => "files.err_empty",
        "files.none" => "files.err_none",
        "files.busy" => "files.err_busy",
        _ => "files.err_failed",
    };

    private static IResult Back(HttpContext ctx, string to, string hint)
    {
        var request = ctx.Request;
        ctx.Response.Cookies.Append(Cookies.HintName(ctx.RequestServices.GetRequiredService<AppId>(), request.IsHttps), HintCookie.Encode(hint, [], null), Cookies.Options(request, TimeSpan.FromSeconds(30)));
        return new SeeOther(to);
    }

    private sealed class SeeOther(string to) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx)
        {
            ctx.Response.StatusCode = StatusCodes.Status303SeeOther;
            ctx.Response.Headers.Location = to;
            ctx.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        }
    }

    private static async Task<string?> ReadFieldAsync(MultipartSection section, CancellationToken ct)
    {
        var buffer = new byte[FieldBytes + 1];
        var n = 0;
        while (n < buffer.Length)
        {
            var read = await section.Body.ReadAsync(buffer.AsMemory(n), ct);
            if (read == 0) break;
            n += read;
        }
        return n > FieldBytes ? null : System.Text.Encoding.UTF8.GetString(buffer, 0, n);
    }

    private static async Task<IResult> UploadAsync(HttpContext ctx, ReadFileUse readUse, SaveFile save, FileDisk disk, FileUploads uploads, IEnumerable<IFileObserver> observers, ILogger<FileUploads> log)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        ctx.Response.Headers.CacheControl = "no-store";
        // SEC-04 (a) and (b), by headers alone: from the app's own page, before the database is asked
        if (!RequestChecks.SameOriginForm(request) || !RequestChecks.FetchSiteOk(request)) { await Errors(ctx).WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused.")); return Results.Empty; }
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var media) || !media.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(media.Boundary).Value is not { Length: > 0 and <= 70 } boundary)
        { await Errors(ctx).WriteAsync(ctx, Error.Invalid("invalid", "The form could not be read.")); return Results.Empty; }
        if (request.ContentLength > HardCap) { await Errors(ctx).WriteAsync(ctx, new Error(ErrorKind.TooLarge, "too_large", "The request is too large.")); return Results.Empty; }

        if (await SessionAsync(ctx) is not { } session) return Results.Empty;
        var (scope, caller) = session;
        var use = await scope.Run(readUse, default, ct);
        if (!use.Ok) { await Errors(ctx).WriteAsync(ctx, use.Error!, caller); return Results.Empty; }
        var limits = use.Value;

        using var place = uploads.TryEnter(caller.UserId);
        // what is refused from here on is a redirect with its words: the person lands on the page they came from
        var back = "/files";
        if (place is null) return Back(ctx, back, HintFor("files.busy"));
        if (request.ContentLength > limits.MaxFile + Slack) return Back(ctx, back, HintFor("files.too_large"));
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } cap) cap.MaxRequestBodySize = limits.MaxFile + Slack;
        request.Body = new LimitedBody(request.Body, limits.MaxFile + Slack);

        string? tempPath = null;
        var placed = Guid.Empty;
        try
        {
            var reader = new MultipartReader(boundary, request.Body) { HeadersCountLimit = 16, HeadersLengthLimit = 8 * 1024 };
            var ownerKey = "";
            var tokenSeen = false;
            MultipartSection? section;
            while ((section = await reader.ReadNextSectionAsync(ct)) is not null)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) || !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase)) continue;
                var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
                // SEC-04 (c): the session's token is the FIRST part; nothing of a file is read before it is right
                if (!tokenSeen)
                {
                    if (name != RequestChecks.TokenField || !RequestChecks.TokenEquals(await ReadFieldAsync(section, ct), caller.FormToken)) { await Errors(ctx).WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused."), caller); return Results.Empty; }
                    tokenSeen = true;
                    continue;
                }
                var isFile = disposition.FileName.HasValue || disposition.FileNameStar.HasValue;
                if (!isFile)
                {
                    var value = await ReadFieldAsync(section, ct);
                    if (value is null) continue;
                    if (name == "owner" && FileRules.OwnerKeyOk(value)) ownerKey = value;
                    else if (name == "return" && RequestChecks.IsLocalPath(value) && value.Length <= 300) back = value;
                    continue;
                }
                if (name != "file") continue;

                // the file: written to a temporary file, counted, hashed and judged by its first bytes while it streams (FILE-01, FILE-02)
                var shownName = FileNames.Clean(HeaderUtilities.RemoveQuotes(disposition.FileNameStar).Value ?? HeaderUtilities.RemoveQuotes(disposition.FileName).Value);
                var declared = FileKinds.CleanDeclared(section.ContentType);
                string? failed = null;
                long total = 0;
                var head = new byte[FileKinds.HeadBytes];
                var headLength = 0;
                var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = ArrayPool<byte>.Shared.Rent(80 * 1024);
                try
                {
                    await using var temp = disk.NewTemp(out tempPath);
                    int read;
                    while ((read = await section.Body.ReadAsync(buffer.AsMemory(), ct)) > 0)
                    {
                        total += read;
                        if (total > limits.MaxFile) { failed = "files.too_large"; break; }
                        if (limits.Used + total > limits.Quota) { failed = "files.quota"; break; }       // the early check: the one that holds is in SaveFile, under the lock of the person
                        if (headLength < head.Length) { var take = Math.Min(read, head.Length - headLength); Array.Copy(buffer, 0, head, headLength, take); headLength += take; }
                        sha.AppendData(buffer, 0, read);
                        await temp.WriteAsync(buffer.AsMemory(0, read), ct);
                    }
                    if (failed is null) await temp.FlushAsync(ct);
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }

                if (failed is null && total == 0) failed = "files.empty";
                if (failed is not null) return Back(ctx, back, HintFor(failed));       // the temporary file goes in the finally below

                var id = Guid.NewGuid();
                disk.Place(tempPath!, id);
                placed = id;
                tempPath = null;
                var draft = new FileDraft(id, ownerKey, shownName, FileKinds.Served(FileKinds.Sniff(head.AsSpan(0, headLength))), declared, total, sha.GetHashAndReset());
                var saved = await scope.Run(save, draft, ct);
                if (!saved.Ok)
                {
                    disk.Delete(id);
                    placed = Guid.Empty;
                    return Back(ctx, back, HintFor(saved.Error!.Code));
                }
                placed = Guid.Empty;       // stored: from here on the sweep and the purge own the bytes
                foreach (var observer in observers)
                {
                    try { await observer.SavedAsync(saved.Value, disk.PathOf(id), ct); }
                    catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "A file observer failed for a stored file; the file stays."); }
                }
                return Back(ctx, back, "files.saved");
            }
            return Back(ctx, back, HintFor(tokenSeen ? "files.none" : "files.failed"));
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { return Back(ctx, "/files", HintFor("files.too_large")); }
        catch (Exception e) when (e is BadHttpRequestException or InvalidDataException or IOException && !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "An upload could not be read.");
            return Back(ctx, "/files", HintFor("files.failed"));
        }
        finally
        {
            if (tempPath is not null) FileDisk.DeleteTemp(tempPath);
            if (placed != Guid.Empty) disk.Delete(placed);
        }
    }

    // ---- download ----

    private static async Task<IResult> DownloadAsync(HttpContext ctx, Guid id, OpenFile open, FileDisk disk, ILogger<FileDisk> log)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (await SessionAsync(ctx) is not { } session) return Results.Empty;
        var (scope, caller) = session;
        var found = await scope.Run(open, id, ctx.RequestAborted);
        if (!found.Ok) { await Errors(ctx).WriteAsync(ctx, found.Error!, caller); return Results.Empty; }
        await scope.Sql.ReleaseAsync();       // a long download must not hold the request's connection
        return await ServeAsync(ctx, disk, found.Value, ctx.Request.Query["inline"] == "1", log);
    }

    // the picture icon of the base (image) as a stand-alone drawing: an <img> does not inherit the page's colour, so the stroke is a mid grey that reads on light and dark
    private static readonly byte[] PlaceholderThumb = System.Text.Encoding.UTF8.GetBytes(
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"#8a8f98\" stroke-width=\"1.6\" stroke-linecap=\"round\" stroke-linejoin=\"round\">"
        + "<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2.5\"/><circle cx=\"9\" cy=\"9.5\" r=\"1.6\"/><path d=\"M3.5 17.5l5.5-5.5 4 4 2.5-2.5 5 5\"/></svg>");

    /// <summary>
    /// The thumbnail of a picture (FILE-06): the same session, the same rule of who may read (<see cref="OpenFile"/>: the owner, or a person the app's <see cref="IFileAccess"/> lets in) and the same strict headers as the file; WebP and nothing else,
    /// <c>Cache-Control: private</c>, and a 404 (the same one as for a file that is not there) when the file is not a picture; a picture without a thumbnail (yet) gets the picture icon as an SVG, never cached, so a list that wrote its <c>&lt;img&gt;</c> shows no broken image.
    /// </summary>
    private static async Task<IResult> ThumbAsync(HttpContext ctx, Guid id, OpenFile open, FileDisk disk)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (await SessionAsync(ctx) is not { } session) return Results.Empty;
        var (scope, caller) = session;
        var found = await scope.Run(open, id, ctx.RequestAborted);
        if (!found.Ok) { await Errors(ctx).WriteAsync(ctx, found.Error!, caller); return Results.Empty; }
        await scope.Sql.ReleaseAsync();
        var wants = FileThumbnails.Wants(found.Value.MediaType);
        var stream = wants ? disk.OpenThumb(id) : null;
        if (stream is null && !wants) { await Errors(ctx).WriteAsync(ctx, Error.NotFound()); return Results.Empty; }
        var headers = ctx.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox; frame-ancestors 'none'";
        headers["X-Content-Type-Options"] = "nosniff";
        // a picture whose thumbnail is not there (not made yet, refused, or a seeded file without bytes): the page already wrote its <img>, so the answer is the picture icon, not a 404 and a broken image; never cached, so the real one shows as soon as it exists
        if (stream is null) return Results.Bytes(PlaceholderThumb, "image/svg+xml");
        headers.CacheControl = "private";
        return Results.Stream(stream, "image/webp", null, null, new EntityTagHeaderValue("\"" + Convert.ToHexString(found.Value.Sha256).ToLowerInvariant()[..32] + "t\""), enableRangeProcessing: false);
    }

    /// <summary>
    /// Serves a stored file (FILE-03): the sniffed type and only that, <c>nosniff</c> (already on every answer), a content policy that allows nothing and puts the answer in a sandbox, <c>attachment</c> with the encoded name unless the person asked for inline and the
    /// type is on the list of <see cref="FileKinds.Inline"/>, ranges and an ETag of the content hash. The name in the header is encoded by the framework from the cleaned name; no other text of a request or a row is in a header.
    /// </summary>
    private static async Task<IResult> ServeAsync(HttpContext ctx, FileDisk disk, StoredFile file, bool wantInline, ILogger log)
    {
        var stream = disk.Open(file.Id);
        if (stream is null)
        {
            log.LogWarning("The bytes of a stored file are missing on disk (file {Id}).", file.Id);
            await Errors(ctx).WriteAsync(ctx, Error.NotFound());
            return Results.Empty;
        }
        var type = FileKinds.Served(file.MediaType);
        var inline = wantInline && FileKinds.Inline.Contains(type);
        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        disposition.SetHttpFileName(file.Name);
        var headers = ctx.Response.Headers;
        headers.ContentDisposition = disposition.ToString();
        // a PDF is drawn by the browser's own viewer, which a sandbox would stop; everything else is sandboxed with no source at all
        headers.ContentSecurityPolicy = inline && type == "application/pdf" ? "default-src 'none'; frame-ancestors 'none'" : "default-src 'none'; style-src 'unsafe-inline'; sandbox; frame-ancestors 'none'";
        headers["X-Content-Type-Options"] = "nosniff";
        headers.CacheControl = "private, no-store";
        return Results.Stream(stream, type, null, null, new EntityTagHeaderValue("\"" + Convert.ToHexString(file.Sha256).ToLowerInvariant()[..32] + "\""), enableRangeProcessing: true);
    }

    // ---- the public door ----

    private static async Task<IResult> PublicAsync(HttpContext ctx, string token, OpenSharedFile open, FileDisk disk, RateLimit limit, ILogger<FileDisk> log)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var address = ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx).Address;
        // every request of an address counts; a miss counts once more against a smaller budget, so guessing is slow and an owner's real link is never in the way
        if (!limit.Allow("flink", address, PerMinute, out var wait)) { await Errors(ctx).WriteAsync(ctx, Error.TooMany(wait)); return Results.Empty; }
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var found = await scope.Run(open, token, ctx.RequestAborted);
        if (!found.Ok)
        {
            if (!limit.Allow("flink-miss", address, MissesPerMinute, out var slow)) await Errors(ctx).WriteAsync(ctx, Error.TooMany(slow));
            else await Errors(ctx).WriteAsync(ctx, Error.NotFound());      // unknown, expired, revoked, used up, a deleted file, a blocked person: one answer
            return Results.Empty;
        }
        // the public door never shows a file in the browser: it is always a download (FILE-04)
        return await ServeAsync(ctx, disk, found.Value, wantInline: false, log);
    }
}
