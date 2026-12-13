using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web.Files;

/// <summary>
/// The answer of a raw door or a page of the app that is a file behind the session (decision 586): a picture, a drawing, an export. Every answer is written by the one writer of all file answers (<see cref="FileHeaders"/>, the same as for a stored file): <c>Cache-Control:
/// private, no-store</c>, <c>X-Content-Type-Options: nosniff</c>, a <c>Content-Disposition</c> (a name given: <c>attachment</c> with the name cleaned and encoded as RFC 6266 asks, <c>filename*</c> for a name that is not plain ASCII; no name: <c>inline</c>) and a content
/// policy that allows nothing and sandboxes the answer, with <c>frame-ancestors</c> as the pages have it (the connected hub when the app is embeddable, else nobody). A drawing or a page that a browser would RUN (<c>image/svg+xml</c>, <c>text/html</c>) is therefore never
/// shown inline outside that sandbox; the one exception is an inline PDF, which the browser's own viewer cannot draw in a sandbox. A stream is copied in small pieces, never held whole in memory, and closed on every road out.
/// <para>
/// The permission is checked BEFORE any byte: a door maps <c>GET</c> with <see cref="GuardedAsync"/>, which asks for the session and the permission first and only then lets the app's code look the file up and make the answer (SEC-03). The door is declared in
/// <see cref="BaseAppOptions.RawDoors"/> with <see cref="DoorProof.Session"/>. A page answers a file with <c>PageContext.File</c> (a GET) or <c>PageResult.File</c> (a post); its own guard is the page's. A service answers JSON.
/// </para>
/// </summary>
public sealed class FileAnswer : Base.Ui.IFileAnswer
{
    private readonly byte[]? _bytes;
    private readonly Stream? _stream;
    private readonly long? _length;
    private readonly string _type;
    private readonly string? _name;

    private FileAnswer(byte[]? bytes, Stream? stream, long? length, string contentType, string? downloadName)
    {
        if (!ValidType(contentType)) throw new ArgumentException("The content type is of the form type/subtype (letters, digits and . + -), without parameters.", nameof(contentType));
        _bytes = bytes;
        _stream = stream;
        _length = length;
        _type = contentType.ToLowerInvariant();
        _name = downloadName is null ? null : FileNames.Clean(downloadName);
    }

    /// <summary>An answer of bytes the app holds. With a <paramref name="downloadName"/> it is a download of that name, without one it is shown inline (a drawing or a page only inside the sandbox, see the type).</summary>
    public static FileAnswer Bytes(byte[] data, string contentType, string? downloadName = null) =>
        new(data ?? throw new ArgumentNullException(nameof(data)), null, data.LongLength, contentType, downloadName);

    /// <summary>
    /// An answer read from <paramref name="stream"/> and copied to the person in small pieces (a file, an export that is made while it is sent); the answer closes the stream when it is done, and also when the person goes away. <paramref name="length"/> is the number of
    /// bytes when the app knows it (it is then the <c>Content-Length</c>; a seekable stream tells it itself), else the answer is sent in pieces of unknown size. A name makes it a download, as for <see cref="Bytes"/>.
    /// </summary>
    public static FileAnswer Stream(Stream stream, string contentType, string? downloadName = null, long? length = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try { return new(null, stream, length ?? (stream.CanSeek ? stream.Length - stream.Position : null), contentType, downloadName); }
        catch { stream.Dispose(); throw; }           // a wrong type is a mistake of the code, and the stream it was given is still closed
    }

    /// <summary>What the app's code gets when the guard has let a person in: the request's scope (to call its services) and the person.</summary>
    public delegate Task<Result<FileAnswer>> Maker(RequestScope scope, Caller caller);

    /// <summary>
    /// The guarded door (SEC-03): <c>GET</c> and <c>HEAD</c> only (a 405 for any other method: a door that changes something checks the form token of SEC-04, and this is not that); the session first (401), then the <paramref name="permission"/> of the door (403,
    /// in memory), and only then <paramref name="make"/> runs, so nothing of the file is looked up, opened or read for a person who may not have it. What <paramref name="make"/> returns as an error (<see cref="Error.NotFound"/> for a file that is not there AND for one the person may not read: the same answer, so the address
    /// tells nobody which files exist; <see cref="Error.Forbidden"/> only where the person knows the thing is there) is written as the app's error page and nothing of the file with it. The database connection of the request is given back before the first byte, so a long download holds none. The permission must be
    /// named: <see cref="Permissions.Session"/> for "any signed-in person", never an empty text.
    /// </summary>
    public static async Task<IResult> GuardedAsync(HttpContext ctx, string permission, Maker make)
    {
        if (string.IsNullOrWhiteSpace(permission)) throw new ArgumentException("A door names its permission.", nameof(permission));
        var errors = FileDoors.Errors(ctx);
        ctx.Response.Headers.CacheControl = "no-store";
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            await errors.WriteAsync(ctx, StatusCodes.Status405MethodNotAllowed, 0, "This address only answers a read.");
            return Results.Empty;
        }
        if (await FileDoors.SessionAsync(ctx) is not { } session) return Results.Empty;
        var (scope, caller) = session;
        if (!scope.Allows(permission)) { await errors.WriteAsync(ctx, Error.Forbidden(), caller); return Results.Empty; }
        var made = await make(scope, caller);
        if (!made.Ok) { await errors.WriteAsync(ctx, made.Error!, caller); return Results.Empty; }
        var answer = made.Value;
        try { await scope.Sql.ReleaseAsync(); }
        catch { await answer.DisposeAsync(); throw; }           // no road out of here leaves the stream open
        return answer;
    }

    private const int Piece = 64 * 1024;

    public async Task ExecuteAsync(HttpContext ctx)
    {
        try
        {
            FileHeaders.Write(ctx, _type, inline: _name is null, _name);
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentType = _type.StartsWith("text/", StringComparison.Ordinal) ? _type + "; charset=utf-8" : _type;
            if (_length is { } length) ctx.Response.ContentLength = length;
            if (HttpMethods.IsHead(ctx.Request.Method)) return;
            if (_bytes is { } bytes) { await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted); return; }
            var buffer = new byte[Piece];
            int read;
            while ((read = await _stream!.ReadAsync(buffer, ctx.RequestAborted)) > 0) await ctx.Response.Body.WriteAsync(buffer.AsMemory(0, read), ctx.RequestAborted);
        }
        finally { await DisposeAsync(); }
    }

    private int _disposed;

    /// <summary>Closes the stream, once: the answer does it itself when it is done or the person is gone, and whoever holds an answer that was never written (a page that gave up) does it too.</summary>
    public ValueTask DisposeAsync() => Interlocked.Exchange(ref _disposed, 1) == 0 && _stream is { } stream ? stream.DisposeAsync() : ValueTask.CompletedTask;

    private static bool ValidType(string type)
    {
        if (string.IsNullOrEmpty(type) || type.Length > 100) return false;
        var slash = type.IndexOf('/');
        return slash > 0 && slash < type.Length - 1 && type.IndexOf('/', slash + 1) < 0 && type.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '+' or '-');
    }
}
