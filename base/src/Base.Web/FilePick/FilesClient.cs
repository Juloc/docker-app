using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web;

/// <summary>
/// The calls of this app to the Files app (decision 887, contract <c>dateien-pick-vertrag.md</c>), made like every call to another app of the family: the address and the key of the connection (CONTRACT-03), no redirect, no proxy,
/// never a link-local address (<see cref="HubDirectory.CreateHandler"/>), a time limit for the answer's head. The key goes only to the connection's own base address.
/// </summary>
internal sealed class FilesClient : IDisposable
{
    public const string RedeemPath = "/api/files/v1/pick/redeem";

    private readonly HttpClient _http;

    public FilesClient() : this(HubDirectory.CreateHandler()) { }

    /// <summary>For a test: another handler in place of the network.</summary>
    internal FilesClient(HttpMessageHandler handler) => _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>How long the answer's head may take (the bytes follow at their own pace under the caller's token).</summary>
    public TimeSpan HeadLimit { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The body of a redeem ends after this long without a byte.</summary>
    public TimeSpan IdleLimit { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The body of a redeem ends after this long in all.</summary>
    public TimeSpan BodyLimit { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>The most of the answer to a save that is read.</summary>
    internal const int MaxSaveAnswer = 8192;

    public void Dispose() => _http.Dispose();

    private static Error Wrong(string code) => Error.Invalid(code, "The file could not be taken from the Files app.");

    /// <summary>
    /// Redeems a ticket: <c>POST {files}/api/files/v1/pick/redeem</c> with the connect key as Bearer, <c>{ticket, sub}</c> as JSON and <c>X-Max-Bytes</c>. 200 is the bytes (a stream the caller reads and the answer is closed with it); 404 and 409 are
    /// a ticket that is gone or a file that changed (<c>pick_gone</c>), 413 a file over the limit (<c>pick_too_large</c>), 401 and 403 a connection that does not hold the right (<c>pick_unavailable</c>), anything else <c>pick_failed</c>.
    /// A body larger than <paramref name="maxBytes"/> is refused by its length when it says one and is cut by the intake when it does not. A body that stalls (<see cref="IdleLimit"/>) or takes too long (<see cref="BodyLimit"/>) ends with a
    /// <see cref="TimeoutException"/> from the stream, which <see cref="PickedFiles"/> makes a field error.
    /// </summary>
    public async Task<Result<PickOpened>> RedeemAsync(AppConnection files, string ticket, string sub, long maxBytes, CancellationToken ct)
    {
        if (!Uri.TryCreate(files.Base.TrimEnd('/') + RedeemPath, UriKind.Absolute, out var url)) return Wrong("pick_unavailable");
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(new { ticket, sub }), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", files.Key);
        request.Headers.TryAddWithoutValidation("X-Max-Bytes", maxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        HttpResponseMessage? response = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(HeadLimit);
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK: break;
                case HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.Gone: response.Dispose(); return Wrong("pick_gone");
                case HttpStatusCode.RequestEntityTooLarge: response.Dispose(); return Wrong("pick_too_large");
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden: response.Dispose(); return Wrong("pick_unavailable");
                default: response.Dispose(); return Wrong("pick_failed");
            }
            if (response.Content.Headers.ContentLength > maxBytes) { response.Dispose(); return Wrong("pick_too_large"); }
            var stream = await response.Content.ReadAsStreamAsync(ct);
            var name = NameOf(response);
            var opened = new PickOpened(new TimedStream(stream, IdleLimit, BodyLimit), name, "", response);
            response = null;
            return opened;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException && !ct.IsCancellationRequested)
        {
            return Wrong("pick_unavailable");
        }
        finally { response?.Dispose(); }
    }

    /// <summary>A hub subject as it can be told to the Files app: there, at most 200 printable ASCII characters.</summary>
    internal static bool SubOk(string? sub) => sub is { Length: > 0 and <= 200 } && sub.All(c => c > ' ' && c < 127);

    public const string SavePath = "/api/files/v1/save/";

    /// <summary>The longest the bytes of a save may take to go (the answer's head and the body together).</summary>
    public TimeSpan SaveLimit { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Puts the bytes into the slot the Files app made: <c>PUT {files}/api/files/v1/save/{slot}</c>, the connect key as Bearer, <c>X-Hub-Subject</c> of the person, the bytes as the body with their length.
    /// 200 is <c>{ place, path, name, link }</c> (<see cref="FilesSaved"/>); 404 and 409 are a slot that is gone (<c>gone</c>), 413 bytes larger than the slot (<c>too_large</c>), 401 and 403 a connection without the right (<c>unavailable</c>), else <c>failed</c>.
    /// </summary>
    public async Task<Result<FilesSaved>> SaveAsync(AppConnection files, string slot, string sub, Stream content, long length, CancellationToken ct)
    {
        if (!SubOk(sub)) return Error.Forbidden("pick_unavailable", "The person is not connected with the hub.");
        if (!FilePick.TicketOk(slot) || !Uri.TryCreate(files.Base.TrimEnd('/') + SavePath + slot, UriKind.Absolute, out var url)) return Error.Invalid("pick_failed", "The slot is not valid.");
        using var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = new StreamContent(content) };
        request.Content.Headers.ContentLength = length;
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", files.Key);
        request.Headers.TryAddWithoutValidation("X-Hub-Subject", sub);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(SaveLimit);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK: break;
                case HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.Gone: return Error.Conflict("pick_gone", "The slot is gone.");
                case HttpStatusCode.RequestEntityTooLarge: return new Error(ErrorKind.TooLarge, "pick_too_large", "The file is larger than the slot.");
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden: return Error.Forbidden("pick_unavailable", "The Files app refused the connection.");
                default: return Error.Invalid("pick_failed", "The file could not be saved.");
            }
            // never buffered first, and never more than the limit whatever Content-Length says: reading stops at the first byte more
            var answer = new byte[MaxSaveAnswer + 1];
            await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
            var got = await body.ReadAtLeastAsync(answer, answer.Length, throwOnEndOfStream: false, limit.Token);
            if (got > MaxSaveAnswer) return Error.Invalid("pick_failed", "The answer is too large.");
            using var doc = JsonDocument.Parse(answer.AsMemory(0, got));
            string? Text(string name) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return new FilesSaved(Text("name") is { Length: <= 300 } n ? n : null, Text("link"));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException && !ct.IsCancellationRequested)
        {
            return Error.Forbidden("pick_unavailable", "The Files app could not be reached.");
        }
    }

    /// <summary>The name in <c>X-File-Name</c> (RFC 5987: <c>UTF-8''</c> and percent-encoding; a plain value is taken as it is); the intake cleans it again. Empty when there is none.</summary>
    internal static string NameOf(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("X-File-Name", out var values) || values.FirstOrDefault() is not { Length: > 0 and <= 600 } raw) return "";
        const string Prefix = "UTF-8''";
        if (!raw.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return raw;
        try { return Uri.UnescapeDataString(raw[Prefix.Length..]); }
        catch (UriFormatException) { return ""; }
    }
}

/// <summary>The body of a redeem with its two limits: no byte for <paramref name="idle"/>, or <paramref name="total"/> in all, ends it with a <see cref="TimeoutException"/>. Read with <c>ReadAsync</c> only.</summary>
internal sealed class TimedStream(Stream inner, TimeSpan idle, TimeSpan total) : Stream
{
    private readonly long _started = System.Diagnostics.Stopwatch.GetTimestamp();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var left = total - System.Diagnostics.Stopwatch.GetElapsedTime(_started);
        if (left <= TimeSpan.Zero) throw new TimeoutException("The body took too long.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(left < idle ? left : idle);
        try { return await inner.ReadAsync(buffer, limit.Token); }
        catch (Exception e) when (e is OperationCanceledException or IOException && limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The body stalled or took too long.", e);
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>What the Files app answered to a save: the name it gave the file (a name that existed gets " (2)") and the address that opens it there (null when it sent none).</summary>
internal sealed record FilesSaved(string? Name, string? Link);

/// <summary>The source "Files" of the dialog (<c>files:{ticket}</c>): the ticket is redeemed at the Files app as the person who posts the form, by the connection that holds <c>files.pick</c>.</summary>
internal sealed class FilesPickSource(FilePickLink link, Base.Accounts.HubPeople people, FilesClient client) : IPickSource
{
    public string Kind => "files";

    public async Task<Result<PickOpened>> OpenAsync(string ticket, Caller caller, long maxBytes, CancellationToken ct)
    {
        if (await link.ConnectionAsync(FilePickLink.PickScope, ct) is not { } files) return Error.Invalid("pick_unavailable", "This app is not connected to the Files app.");
        if (await people.SubOfAsync(caller.UserId, ct) is not { } sub) return Error.Invalid("pick_unavailable", "The person is not connected with the hub.");
        return await client.RedeemAsync(files, ticket, sub, maxBytes, ct);
    }
}
