using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web.Files;

namespace Base.Web;

/// <summary>
/// A file the person chose in a <c>FilePick.Field</c>, whatever its source: its cleaned name, its type as its FIRST BYTES say (FILE-02, never the type the sender claimed), its size and its bytes. The bytes lie in a file of the data folder
/// until this is disposed (the app copies or stores them first, then disposes: <c>await using</c>); a file that is not disposed is swept after a day like any stray.
/// </summary>
public sealed class PickedFile : IAsyncDisposable
{
    private readonly FileDisk _disk;
    private readonly Guid _id;
    private int _disposed;

    internal PickedFile(FileDisk disk, FileDraft draft, FileStream stream)
    {
        (_disk, _id, Stream) = (disk, draft.Id, stream);
        Name = draft.Name;
        Type = draft.MediaType;
        Size = draft.Size;
    }

    public string Name { get; }
    public string Type { get; }
    public long Size { get; }

    /// <summary>The bytes, from the start, readable once or seeked; closed and removed by <see cref="DisposeAsync"/>.</summary>
    public Stream Stream { get; }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        await Stream.DisposeAsync();
        _disk.Delete(_id);
    }
}

/// <summary>What a source of another place gives for one pick value: the bytes as a stream, the name it says and the type it claims. Disposed when the bytes are in.</summary>
internal sealed class PickOpened(Stream stream, string name, string declared, IDisposable? owner = null) : IDisposable
{
    public Stream Stream { get; } = stream;
    public string Name { get; } = name;
    public string Declared { get; } = declared;
    public void Dispose() { Stream.Dispose(); owner?.Dispose(); }
}

/// <summary>One source behind the dialog besides the device (<c>files</c>): turns the id of a pick value into bytes, as the person named by <paramref name="caller"/>, refusing a body over <paramref name="maxBytes"/>.</summary>
internal interface IPickSource
{
    /// <summary>The word before the colon of the hidden value (<c>files</c>).</summary>
    string Kind { get; }

    /// <summary>The bytes, or an error whose code says why not (<c>pick_gone</c>, <c>pick_too_large</c>, <c>pick_unavailable</c>, <c>pick_failed</c>).</summary>
    Task<Result<PickOpened>> OpenAsync(string id, Caller caller, long maxBytes, CancellationToken ct);
}

/// <summary>
/// Reads what a person chose in a <see cref="FilePick.Field"/> (decision 886): the files of the device (the multipart file input of the field) and the picks of the other sources (the hidden values <c>{name}.pick</c>: <c>files:{ticket}</c> redeemed at the Files
/// app), ALL through <see cref="FileIntake"/>: the largest file, the type by the first bytes, the same refusals as an upload. The page that takes the post needs a body limit large enough
/// (<c>[Page(..., MaxBody = ...)]</c>), as for a <see cref="FileDrop"/>. A source that fails is an error with the field's name in <see cref="Error.Fields"/> and a code with a text (<c>form.error.pick_gone</c> and so on): return it with
/// <c>PageResult.Again</c> and the field says it in words. A failure disposes what was read already; the caller disposes every file it got.
/// </summary>
public sealed class PickedFiles
{
    private readonly DataSources _data;
    private readonly FileDisk _disk;
    private readonly FileUploads _uploads;
    private readonly IReadOnlyList<IPickSource> _sources;
    private readonly ILogger<PickedFiles> _log;

    internal PickedFiles(DataSources data, FileDisk disk, FileUploads uploads, IEnumerable<IPickSource> sources, ILogger<PickedFiles> log) =>
        (_data, _disk, _uploads, _sources, _log) = (data, disk, uploads, [.. sources], log);

    /// <summary>At most this many files in one read, over all sources.</summary>
    public const int MaxFiles = 50;

    /// <summary>The kind and the id of a hidden value, or null when it is none (<c>files:</c>, then a ticket: 43 characters of base64url).</summary>
    public static (string Kind, string Id)? ParsePick(string? value)
    {
        if (value is null || value.Length > 200) return null;
        var at = value.IndexOf(':');
        if (at <= 0) return null;
        var kind = value[..at];
        var id = value[(at + 1)..];
        if (kind != "files" || !FilePick.TicketOk(id)) return null;
        return (kind, id);
    }

    public async Task<Result<IReadOnlyList<PickedFile>>> ReadAsync(HttpRequest request, FormData form, string name, Caller caller, CancellationToken ct)
    {
        if (!FilePick.NameOk(name)) throw new ArgumentException("A pick field name is a letter, then letters, digits, dash and underscore (at most 40).", nameof(name));
        var made = new List<PickedFile>();
        try
        {
            var files = request.HasFormContentType ? request.Form.Files.GetFiles(name) : [];
            var picks = form.GetAll(name + FilePick.PickSuffix);
            if (files.Count + picks.Count > MaxFiles) return Fail(name, "pick_failed");
            if (files.Count + picks.Count == 0) return made;
            using var place = _uploads.TryEnter(caller.UserId);
            if (place is null) return Fail(name, "pick_failed");
            FileUse use;
            await using (var sql = new SqlScope(_data.Read)) use = await FileLimits.ReadAsync(sql, caller.UserId, ct);
            var limits = new FileUse(0, long.MaxValue, use.MaxFile);        // nothing is stored for good here, so the space of the person does not count

            foreach (var file in files)
            {
                if (file.Length == 0) continue;       // an empty file input posts one empty part
                await using var s = file.OpenReadStream();
                if (await TakeAsync(s, FileNames.Clean(file.FileName), file.ContentType ?? "", limits, name, made, ct) is { } error) return error;
            }
            foreach (var value in picks)
            {
                if (ParsePick(value) is not var (kind, id)) return Fail(name, "pick_failed");
                var source = _sources.FirstOrDefault(x => x.Kind == kind);
                if (source is null) return Fail(name, "pick_unavailable");
                var opened = await source.OpenAsync(id, caller, limits.MaxFile, ct);
                if (!opened.Ok) return Fail(name, opened.Error!.Code);
                using var open = opened.Value;
                try
                {
                    if (await TakeAsync(open.Stream, FileNames.Clean(open.Name), open.Declared, limits, name, made, ct) is { } error) return error;
                }
                catch (Exception e) when (e is TimeoutException or HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
                {
                    // the source stalled, took too long or broke off in the middle: the intake removed what it had of this file
                    _log.LogInformation("A picked file of another source did not arrive ({Type}).", e.GetType().Name);
                    return Fail(name, "pick_unavailable");
                }
            }
            var ready = made;
            made = [];
            return ready;
        }
        finally
        {
            foreach (var m in made) await m.DisposeAsync();      // a failure (or an early return) leaves nothing behind
        }
    }

    private async Task<Error?> TakeAsync(Stream source, string shownName, string declared, FileUse limits, string field, List<PickedFile> made, CancellationToken ct)
    {
        var taken = await FileIntake.TakeAsync(source, _disk, shownName, declared, "", limits, ct);
        if (taken.Failed is { } failed) return Fail(field, failed switch { "files.too_large" => "pick_too_large", "files.empty" => "pick_empty", _ => "pick_failed" });
        var draft = taken.Draft!;
        var stream = _disk.Open(draft.Id);
        if (stream is null) { _log.LogWarning("A picked file was placed and could not be opened."); _disk.Delete(draft.Id); return Fail(field, "pick_failed"); }
        made.Add(new PickedFile(_disk, draft, stream));
        return null;
    }

    private static Error Fail(string field, string code) => new(ErrorKind.Invalid, code, "The file could not be taken.", new Dictionary<string, string> { [field] = code });
}
