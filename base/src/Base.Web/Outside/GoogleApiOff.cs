using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Base.Web;

/// <summary>A Google API that refused a call because it is not turned on in the Google project (decision 1058). Nothing of Google's answer is kept but the project number (digits only).</summary>
public sealed record GoogleApiOff(GoogleApi Api, string? ProjectNumber, DateTimeOffset Since)
{
    /// <summary>The page at Google that turns it on (<see cref="GoogleApis.EnableUrl"/>).</summary>
    public string EnableUrl => GoogleApis.EnableUrl(Api, ProjectNumber);
}

/// <summary>Which Google APIs are turned off, as far as the last calls told (in memory, for the installation): written by <see cref="GoogleApiOffHandler"/>, gone with the next good answer of the same API. It holds no personal data.</summary>
public sealed class GoogleApiState(TimeProvider? clock = null)
{
    private readonly ConcurrentDictionary<GoogleApi, GoogleApiOff> _off = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>What is known of this API being off, or null.</summary>
    public GoogleApiOff? Off(GoogleApi api) => _off.GetValueOrDefault(api);

    internal void Refused(GoogleApi api, string? projectNumber) =>
        _off.AddOrUpdate(api, a => new GoogleApiOff(a, projectNumber, _clock.GetUtcNow()), (_, old) => old with { ProjectNumber = projectNumber ?? old.ProjectNumber });

    internal void Worked(GoogleApi api) => _off.TryRemove(api, out _);
}

/// <summary>Tells the code that made a call whether one of the calls inside it was refused for an API that is off (the handler and the caller share no other way: the app's hook makes its own requests).</summary>
internal sealed class GoogleApiWatch : IDisposable
{
    private static readonly AsyncLocal<GoogleApiWatch?> Current = new();
    private readonly GoogleApiWatch? _before;

    private GoogleApiWatch() { _before = Current.Value; Current.Value = this; }

    public bool Refused { get; private set; }

    public static GoogleApiWatch Start() => new();

    public static void Saw() { if (Current.Value is { } watch) watch.Refused = true; }

    public void Dispose() => Current.Value = _before;
}

/// <summary>
/// Notices, for calls to Google only, the refusal "this API is not turned on in your project" (403 with <c>accessNotConfigured</c> or <c>SERVICE_DISABLED</c>) and remembers it in <see cref="GoogleApiState"/>; a good answer of the same API forgets it (decision 1058).
/// The base's <see cref="OutsideHttp"/> has it; an app with a client of its own adds it the same way. At most 16 KiB of a JSON answer are read and the caller can still read the whole body; nothing of the answer is logged or kept but the project number.
/// </summary>
public sealed partial class GoogleApiOffHandler : DelegatingHandler
{
    internal const int MaxRead = 16 * 1024;

    private readonly GoogleApiState _state;

    public GoogleApiOffHandler(GoogleApiState state) => _state = state;

    public GoogleApiOffHandler(GoogleApiState state, HttpMessageHandler inner) : base(inner) => _state = state;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var api = GoogleApis.At(request.RequestUri);          // from the REQUEST, never from the answer
        var response = await base.SendAsync(request, cancellationToken);
        if (api is null) return response;
        if (response.IsSuccessStatusCode) _state.Worked(api);
        else if (response.StatusCode == HttpStatusCode.Forbidden && IsJson(response) && await PeekAsync(response, cancellationToken) is { } body && Read(body) is (true, var project))
        {
            _state.Refused(api, project);
            GoogleApiWatch.Saw();
        }
        return response;
    }

    private static bool IsJson(HttpResponseMessage response) =>
        response.Content.Headers.ContentEncoding.Count == 0 && response.Content.Headers.ContentType?.MediaType is { } type
        && (type.Equals("application/json", StringComparison.OrdinalIgnoreCase) || type.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    /// <summary>The body when it is at most <see cref="MaxRead"/> bytes, else null; either way the response's content afterwards gives the caller every byte.</summary>
    private static async Task<byte[]?> PeekAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var content = response.Content;
        if (content.Headers.ContentLength > MaxRead) return null;
        var buffer = new byte[MaxRead + 1];
        var read = 0;
        Stream stream;
        try
        {
            stream = await content.ReadAsStreamAsync(ct);
            int n;
            while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
        }
        catch (IOException e) { throw new HttpRequestException("The answer could not be read.", e); }
        var whole = read <= MaxRead;
        HttpContent again = whole ? new ByteArrayContent(buffer, 0, read) : new StreamContent(new ResumedStream(buffer.AsMemory(0, read), stream));
        foreach (var header in content.Headers) again.Headers.TryAddWithoutValidation(header.Key, header.Value);
        response.Content = again;
        return whole ? buffer[..read] : null;
    }

    [GeneratedRegex(@"^projects/([0-9]{1,20})\z", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex Consumer();

    [GeneratedRegex(@"\bproject ([0-9]{1,20})(?![0-9A-Za-z_-])", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex InMessage();

    /// <summary>Whether this is the refusal for an API that is off, and the project number if it names one in one of the two known places (digits only).</summary>
    private static (bool Off, string? Project) Read(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!Object(doc.RootElement, "error", out var error)) return default;
            var off = Items(error, "errors").Any(x => Text(x, "reason") == "accessNotConfigured");
            string? project = null;
            foreach (var detail in Items(error, "details"))
            {
                if (Text(detail, "reason") == "SERVICE_DISABLED") off = true;
                if (project is null && Object(detail, "metadata", out var meta) && Text(meta, "consumer") is { } consumer && Consumer().Match(consumer) is { Success: true } c) project = c.Groups[1].Value;
            }
            if (!off) return default;
            if (project is null && Text(error, "message") is { } message && InMessage().Match(message) is { Success: true } m) project = m.Groups[1].Value;
            return (true, project);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or RegexMatchTimeoutException) { return default; }          // InvalidOperationException: a string that is not valid UTF-16

        static bool Object(JsonElement of, string name, out JsonElement value)
        {
            value = default;
            return of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
        }

        static IEnumerable<JsonElement> Items(JsonElement of, string name) =>
            of.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

        static string? Text(JsonElement of, string name) =>
            of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>The bytes already read, then the rest of the stream they came from.</summary>
    private sealed class ResumedStream(ReadOnlyMemory<byte> head, Stream rest) : Stream
    {
        private ReadOnlyMemory<byte> _head = head;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => _head.Length > 0 ? FromHead(buffer.AsSpan(offset, count)) : rest.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _head.Length > 0 ? ValueTask.FromResult(FromHead(buffer.Span)) : rest.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        private int FromHead(Span<byte> into)
        {
            var n = Math.Min(into.Length, _head.Length);
            _head.Span[..n].CopyTo(into);
            _head = _head[n..];
            return n;
        }

        protected override void Dispose(bool disposing) { if (disposing) rest.Dispose(); base.Dispose(disposing); }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
