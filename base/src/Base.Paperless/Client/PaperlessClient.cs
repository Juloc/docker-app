using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Base.Core;
using Base.Web.Files;
using Base.Web.Net;

namespace Base.Paperless;

/// <summary>
/// Reads a Paperless over its REST API with a token, read only. Polite and bounded: at most <see cref="MaxAtOnce"/> requests at once to one address (the limit belongs to the Paperless, not to the caller), a wait and a new try on
/// 429 and 5xx (the time the server names in <c>Retry-After</c>, else 2, 4 and 8 seconds, at most a minute, waited on the <see cref="TimeProvider"/>), no redirects, an answer of JSON of at most 16 MiB.
/// Every address is the stored address plus a fixed path: of a <c>next</c> link of the server only the page number is read, so a link to another host is never called. The connection itself checks where the name resolves
/// (<see cref="Outbound"/>).
/// </summary>
public sealed class PaperlessClient : IPaperlessSource, IDisposable
{
    public const int MaxAtOnce = 2;
    public const int MaxJsonBytes = 16 * 1024 * 1024;
    public const int MaxDownloadBytes = 25 * 1024 * 1024;
    public const long LargestDownload = 512L * 1024 * 1024;
    private const int MaxNames = 5000;

    /// <summary>The waits before the second, third and fourth try, when the server names none.</summary>
    private static readonly int[] BackoffSeconds = [2, 4, 8];

    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1), ReadLimit = TimeSpan.FromMinutes(2), FileLimit = TimeSpan.FromMinutes(15), LookupAge = TimeSpan.FromMinutes(5);

    // the limit belongs to the address, so it is shared by every client and every caller of this process; the key is the origin
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();

    private readonly ConcurrentDictionary<string, HttpClient> _clients = new();
    // the names of users and the types of fields, asked once per target for a while (the key is never printed)
    private readonly ConcurrentDictionary<(PaperlessTarget, string), (DateTimeOffset At, IReadOnlyDictionary<long, string> Values)> _lookups = new();
    private readonly Func<OutboundRules, HttpMessageHandler> _handler;
    private readonly TimeProvider _time;

    /// <summary>The real client connects through <see cref="Outbound"/>; a test passes a handler of its own.</summary>
    public PaperlessClient(TimeProvider time, Func<OutboundRules, HttpMessageHandler>? handler = null)
    {
        _time = time;
        _handler = handler ?? CreateHandler;
    }

    /// <summary>The handler of a real call: no redirect, no proxy, no cookie, the address checked at the connection.</summary>
    internal static SocketsHttpHandler CreateHandler(OutboundRules rules)
    {
        var handler = Outbound.CreateHandler(rules);
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(2);     // a rule that changed is judged again with the next connection
        return handler;
    }

    public void Dispose()
    {
        foreach (var client in _clients.Values) client.Dispose();
    }

    public Task<Result<PaperlessPage>> ListAsync(PaperlessTarget target, PaperlessQuery query, int page = 1, CancellationToken ct = default)
    {
        var parts = new List<string>
        {
            "ordering=" + (query.NewestChangedFirst ? "-modified" : "id"),
            "page_size=" + Number(Math.Clamp(query.PageSize, 1, 100)),
            "page=" + Number(Math.Max(page, 1)),
            // the list without the text of every document: one page stays small, the text is asked for by GetAsync
            "fields=id,title,created,modified,document_type,correspondent,tags,owner,archive_serial_number",
        };
        if (!string.IsNullOrWhiteSpace(query.Text)) parts.Add("title_content=" + Uri.EscapeDataString(query.Text.Trim()));
        if (query.DocumentTypeIds is { Count: > 0 } types) parts.Add("document_type__id__in=" + string.Join(',', types.Distinct().Select(t => Number(t))));
        if (query.AfterId is { } after) parts.Add("id__gt=" + Number(after));
        if (query.ModifiedAfter is { } modified) parts.Add("modified__gt=" + Uri.EscapeDataString(modified.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        return JsonAsync<PaperlessPage>(target, "api/documents/?" + string.Join('&', parts), root =>
        {
            if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return Fail(PaperlessCodes.Failed);
            var items = new List<PaperlessSummary>();
            foreach (var e in results.EnumerateArray()) if (Summary(e) is { } s) items.Add(s);
            var count = root.TryGetProperty("count", out var c) && c.TryGetInt32(out var n) ? n : items.Count;
            return new PaperlessPage(items, count, NextPage(root, page));
        }, ct);
    }

    public async Task<Result<PaperlessDocument>> GetAsync(PaperlessTarget target, long id, CancellationToken ct = default)
    {
        var read = await JsonAsync<PaperlessDocument>(target, $"api/documents/{Number(id)}/", root =>
        {
            if (Summary(root) is not { } summary) return Fail(PaperlessCodes.Failed);
            var fields = new List<PaperlessFieldValue>();
            if (root.TryGetProperty("custom_fields", out var custom) && custom.ValueKind == JsonValueKind.Array)
                foreach (var f in custom.EnumerateArray())
                    if (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("field", out var field) && field.TryGetInt64(out var fieldId))
                        fields.Add(new(fieldId, f.TryGetProperty("value", out var v) ? ValueText(v) : null));
            return new PaperlessDocument(summary, Text(root, "content"), Text(root, "original_file_name"), fields);
        }, ct);
        if (!read.Ok) return read;
        var document = read.Value;
        if (document.CustomFields.Count > 0)
        {
            var types = await LookupAsync(target, "api/custom_fields/", "data_type", ct);
            document = document with { CustomFields = [.. document.CustomFields.Select(f => f with { DataType = types.GetValueOrDefault(f.FieldId) })] };
        }
        if (document.Summary.OwnerId is { } owner)
            document = document with { Owner = new PaperlessOwner(owner, (await LookupAsync(target, "api/users/", "username", ct)).GetValueOrDefault(owner)) };
        return document;
    }

    /// <summary>One property of every row of a list, by id. A list this token may not read (or that cannot be read now) is empty: what it would say is left out.</summary>
    private async Task<IReadOnlyDictionary<long, string>> LookupAsync(PaperlessTarget target, string path, string property, CancellationToken ct)
    {
        if (_lookups.TryGetValue((target, path), out var kept) && _time.GetUtcNow() - kept.At < LookupAge) return kept.Values;
        var values = new Dictionary<long, string>();
        for (int page = 1, guard = 0; guard < 20; guard++)
        {
            var one = await JsonAsync<int?>(target, $"{path}?page_size=1000&page={Number(page)}", root =>
            {
                if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                    foreach (var e in results.EnumerateArray())
                        if (e.ValueKind == JsonValueKind.Object && Integer(e, "id") is { } id && Text(e, property) is { } value) values[id] = value;
                return NextPage(root, page);
            }, ct);
            if (!one.Ok || one.Value is not { } next) break;
            page = next;
        }
        _lookups[(target, path)] = (_time.GetUtcNow(), values);
        return values;
    }

    public Task<Result<PaperlessFileInfo>> FileInfoAsync(PaperlessTarget target, long id, CancellationToken ct = default) =>
        JsonAsync<PaperlessFileInfo>(target, $"api/documents/{Number(id)}/metadata/", root =>
            new PaperlessFileInfo(Text(root, "original_checksum"), Text(root, "original_filename"), Text(root, "original_mime_type"), Integer(root, "original_size")), ct);

    public Task<Result<PaperlessFetched>> DownloadAsync(PaperlessTarget target, long id, Stream to, bool original = true, PaperlessDownload? rules = null, CancellationToken ct = default)
    {
        var limit = rules ?? new PaperlessDownload();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit.MaxBytes, LargestDownload, nameof(rules));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit.MaxBytes, nameof(rules));
        return SendAsync<PaperlessFetched>(target, $"api/documents/{Number(id)}/download/" + (original ? "?original=true" : ""), json: false, async (response, token) =>
        {
            if (response.Content.Headers.ContentLength > limit.MaxBytes) return Fail(PaperlessCodes.TooLarge);
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            // the first bytes decide before the rest is read: an answer that is no document (a login page, an error page) is dropped at once
            var buffer = new byte[Math.Max(FileKinds.HeadBytes, 64 * 1024)];
            var head = await FillAsync(stream, buffer.AsMemory(0, FileKinds.HeadBytes), token);
            var type = FileKinds.Sniff(buffer.AsSpan(0, head));
            if (!limit.AnyType && type is not ("application/pdf" or "image/jpeg" or "image/png" or "image/webp")) return Fail(PaperlessCodes.NotADocument);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long length = 0;
            for (var n = head; n > 0; n = await stream.ReadAsync(buffer, token))
            {
                length += n;
                if (length > limit.MaxBytes) return Fail(PaperlessCodes.TooLarge);
                hash.AppendData(buffer, 0, n);
                await to.WriteAsync(buffer.AsMemory(0, n), token);
            }
            return new PaperlessFetched(type, FileNameOf(response, id, type), length, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }, ct, FileLimit);
    }

    public async Task<Result<PaperlessFetched>> DownloadFileAsync(PaperlessTarget target, long id, string path, bool original = true, PaperlessDownload? rules = null, CancellationToken ct = default)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var ok = false;
        var file = new FileStream(path, options);
        try
        {
            var fetched = await DownloadAsync(target, id, file, original, rules, ct);
            ok = fetched.Ok;
            return fetched;
        }
        finally
        {
            await file.DisposeAsync();
            if (!ok) File.Delete(path);
        }
    }

    public async Task<Result<IReadOnlyList<PaperlessName>>> NamesAsync(PaperlessTarget target, PaperlessNameKind kind, CancellationToken ct = default)
    {
        var path = kind switch
        {
            PaperlessNameKind.Correspondents => "api/correspondents/",
            PaperlessNameKind.DocumentTypes => "api/document_types/",
            PaperlessNameKind.Tags => "api/tags/",
            PaperlessNameKind.CustomFields => "api/custom_fields/",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var all = new List<PaperlessName>();
        for (int page = 1, guard = 0; guard < 20 && all.Count < MaxNames; guard++)
        {
            var one = await JsonAsync<(List<PaperlessName> Names, int? Next)>(target, $"{path}?page_size=1000&page={Number(page)}", root =>
            {
                if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return Fail(PaperlessCodes.Failed);
                var names = new List<PaperlessName>();
                foreach (var e in results.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var id) && id.TryGetInt64(out var idValue) && Text(e, "name") is { } name && name.Trim().Length > 0)
                        names.Add(new(idValue, name.Trim()));
                return (Names: names, Next: NextPage(root, page));
            }, ct);
            if (!one.Ok) return one.Error!;
            all.AddRange(one.Value.Names);
            if (one.Value.Next is not { } next || next <= page) break;
            page = next;
        }
        return all.GroupBy(n => n.Id).Select(g => g.First()).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Take(MaxNames).ToList();
    }

    public Task<Result<PaperlessInfo>> TestAsync(PaperlessTarget target, CancellationToken ct = default) =>
        SendAsync<PaperlessInfo>(target, "api/documents/?page_size=1&fields=id", json: true, (response, _) =>
            Task.FromResult<Result<PaperlessInfo>>(new PaperlessInfo(response.Headers.TryGetValues("X-Version", out var v) ? v.FirstOrDefault() : null)), ct);

    // ---- one call: the gate, the retries, the bounds ----

    private Task<Result<T>> JsonAsync<T>(PaperlessTarget target, string relative, Func<JsonElement, Result<T>> map, CancellationToken ct) =>
        SendAsync<T>(target, relative, json: true, async (response, token) =>
        {
            var body = await ReadBoundedAsync(response.Content, MaxJsonBytes, token);
            if (body is null) return Fail(PaperlessCodes.TooLarge);
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? map(doc.RootElement) : Fail(PaperlessCodes.Failed);
        }, ct);

    private async Task<Result<T>> SendAsync<T>(PaperlessTarget target, string relative, bool json, Func<HttpResponseMessage, CancellationToken, Task<Result<T>>> read, CancellationToken ct, TimeSpan? within = null)
    {
        // the stored address plus a path of ours: nothing of an answer ever decides where the next call goes
        var uri = new Uri(target.Address, relative);
        var http = _clients.GetOrAdd(target.OwnExceptions ?? "", _ => new HttpClient(_handler(PaperlessAddress.Rules(target.OwnExceptions))) { Timeout = TimeSpan.FromSeconds(100) });
        var gate = Gates.GetOrAdd(target.Address.GetLeftPart(UriPartial.Authority).ToLowerInvariant(), _ => new SemaphoreSlim(MaxAtOnce));
        for (var attempt = 0; ; attempt++)
        {
            TimeSpan? wait = null;
            Result<T>? result = null;
            await gate.WaitAsync(ct);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(within ?? ReadLimit);
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.Authorization = new AuthenticationHeaderValue("Token", target.Token.Trim());
                request.Headers.Accept.ParseAdd(json ? "application/json; version=10" : "*/*");
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                if (Retryable(response.StatusCode) && attempt < BackoffSeconds.Length) wait = Wait(response, attempt);
                else if (!response.IsSuccessStatusCode) result = Fail(CodeOf(response.StatusCode));
                else result = await read(response, limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { result = Fail(PaperlessCodes.Unreachable); }     // the time limit
            catch (HttpRequestException e) { result = Fail(Refusal(e) ? PaperlessCodes.Address : PaperlessCodes.Unreachable); }
            catch (OutboundRefusedException) { result = Fail(PaperlessCodes.Address); }
            catch (Exception e) when (e is JsonException or InvalidDataException or IOException or FormatException) { result = Fail(PaperlessCodes.Failed); }
            finally { gate.Release(); }
            if (wait is null) return result!.Value;
            // the gate is free while we wait: another call may use it
            await Task.Delay(wait.Value, _time, ct);
        }
    }

    private static bool Refusal(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException) if (x is OutboundRefusedException) return true;
        return false;
    }

    private static bool Retryable(HttpStatusCode status) => status == HttpStatusCode.TooManyRequests || (int)status >= 500;

    private static string CodeOf(HttpStatusCode status) => status switch
    {
        HttpStatusCode.TooManyRequests => PaperlessCodes.RateLimited,
        >= HttpStatusCode.InternalServerError => PaperlessCodes.Unreachable,
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => PaperlessCodes.Refused,
        _ => PaperlessCodes.Failed,
    };

    private TimeSpan Wait(HttpResponseMessage response, int attempt)
    {
        var after = response.Headers.RetryAfter;
        if (after?.Delta is { } delta && delta > TimeSpan.Zero) return Cap(delta);
        if (after?.Date is { } date && date - _time.GetUtcNow() is var until && until > TimeSpan.Zero) return Cap(until);
        return TimeSpan.FromSeconds(BackoffSeconds[attempt]);

        static TimeSpan Cap(TimeSpan v) => v > LongestWait ? LongestWait : v;
    }

    internal static Error Fail(string code) => new(code switch
    {
        PaperlessCodes.RateLimited => ErrorKind.TooMany,
        PaperlessCodes.TooLarge => ErrorKind.TooLarge,
        PaperlessCodes.Address => ErrorKind.Invalid,
        _ => ErrorKind.BadGateway,
    }, code, code switch
    {
        PaperlessCodes.Unreachable => "The Paperless could not be reached.",
        PaperlessCodes.Refused => "The Paperless refused the token.",
        PaperlessCodes.RateLimited => "The Paperless asks to slow down.",
        PaperlessCodes.TooLarge => "The answer of the Paperless is too large.",
        PaperlessCodes.Address => "This address is not allowed.",
        PaperlessCodes.NotADocument => "The Paperless did not send a document.",
        _ => "The Paperless gave no usable answer.",
    });

    // ---- reading the answers ----

    private static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static async Task<int> FillAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var n = 0;
        while (n < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[n..], ct);
            if (read == 0) break;
            n += read;
        }
        return n;
    }

    /// <summary>Read through a bound: a server must not be able to send an answer as large as memory.</summary>
    private static async Task<byte[]?> ReadBoundedAsync(HttpContent content, int max, CancellationToken ct)
    {
        if (content.Headers.ContentLength > max) return null;
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var kept = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (kept.Length + n > max) return null;
            kept.Write(buffer, 0, n);
        }
        return kept.ToArray();
    }

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Integer(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static string? ValueText(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => v.GetString(),
        _ => v.GetRawText(),
    };

    private static PaperlessSummary? Summary(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || Integer(e, "id") is not { } id) return null;
        // "created" is a date in newer versions and a date with a time in older ones; "modified" always has a time; kept as UTC
        DateOnly? created = Text(e, "created") is { Length: >= 10 } c && DateOnly.TryParseExact(c[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        DateTimeOffset? modified = Text(e, "modified") is { } m && DateTimeOffset.TryParse(m, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.ToUniversalTime() : null;
        var tags = new List<long>();
        if (e.TryGetProperty("tags", out var tagList) && tagList.ValueKind == JsonValueKind.Array)
            foreach (var tag in tagList.EnumerateArray()) if (tag.ValueKind == JsonValueKind.Number && tag.TryGetInt64(out var tagId)) tags.Add(tagId);
        return new PaperlessSummary(id, Text(e, "title") is { Length: > 0 } title ? title : $"Document {id}", created, modified, Integer(e, "document_type"), Integer(e, "correspondent"), tags, Integer(e, "owner"), Integer(e, "archive_serial_number"));
    }

    /// <summary>The number of the next page from the <c>next</c> link, read as text and nothing else of it: its host, path and other parts are never used.</summary>
    private static int? NextPage(JsonElement root, int current)
    {
        var link = Text(root, "next");
        var q = link?.IndexOf('?') ?? -1;
        if (link is null || q < 0) return null;
        foreach (var pair in link[(q + 1)..].Split('&'))
            if (pair.StartsWith("page=", StringComparison.Ordinal) && int.TryParse(pair.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page > current && page <= 100_000) return page;
        return null;
    }

    private static string FileNameOf(HttpResponseMessage response, long id, string type)
    {
        var raw = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        var name = FileNames.Clean(raw);
        if (!string.IsNullOrEmpty(raw) && name != FileNames.Fallback) return name;
        return $"paperless-{Number(id)}" + type switch { "application/pdf" => ".pdf", "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => "" };
    }
}
