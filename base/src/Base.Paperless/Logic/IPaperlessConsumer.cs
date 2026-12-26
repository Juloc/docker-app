using Base.Accounts;
using Base.Core;
using Base.Web.Files;

namespace Base.Paperless;

/// <summary>
/// What an app does with a find, one per kind (<c>services.AddSingleton&lt;IPaperlessConsumer, ReceiptConsumer&gt;()</c>). The reader calls it for one document at a time, for the person the find names.
/// It must be safe to run twice for one (person, document id): when the server stops between the take and the record, the same find comes again.
/// </summary>
public interface IPaperlessConsumer
{
    /// <summary>The <see cref="PaperlessKind.Id"/> it takes.</summary>
    string Kind { get; }

    Task<PaperlessVerdict> TakeAsync(PaperlessFind find, CancellationToken ct);
}

public enum PaperlessOutcome { Taken, Rejected, Again }

/// <summary>What became of a find: <see cref="Taken"/> and <see cref="Rejected"/> are final (it never comes again unless the person asks), <see cref="Again"/> is tried twice more and then failed with its code.</summary>
public sealed record PaperlessVerdict
{
    private PaperlessVerdict(PaperlessOutcome outcome, string? code) => (Outcome, Code) = (outcome, code);

    public PaperlessOutcome Outcome { get; }

    /// <summary>A key such as <c>receipt.no_total</c> (a-z, 0-9, dot, underscore; its text is <c>err.&lt;code&gt;</c>), only for <see cref="Again"/>.</summary>
    public string? Code { get; }

    public static PaperlessVerdict Taken { get; } = new(PaperlessOutcome.Taken, null);
    public static PaperlessVerdict Rejected { get; } = new(PaperlessOutcome.Rejected, null);
    public static PaperlessVerdict Again(string code) => new(PaperlessOutcome.Again, code);
}

/// <summary>One document handed to a consumer. It is the find of one person and lives only while <see cref="IPaperlessConsumer.TakeAsync"/> runs.</summary>
public sealed class PaperlessFind
{
    private readonly IPaperlessSource _source;
    private readonly PaperlessTarget _target;
    private readonly FileSaver? _files;
    private readonly CancellationToken _limit;
    private bool _over;

    internal PaperlessFind(IPaperlessSource source, PaperlessTarget target, FileSaver? files, Guid person, string kind, PaperlessDocument document, CancellationToken limit)
    {
        (_source, _target, _files, Person, Kind, Document, _limit) = (source, target, files, person, kind, document, limit);
    }

    public Guid Person { get; }
    public string Kind { get; }
    public PaperlessDocument Document { get; }
    public PaperlessSummary Summary => Document.Summary;

    /// <summary>The text Paperless itself recognised.</summary>
    public string? Content => Document.Content;

    public IReadOnlyList<PaperlessFieldValue> CustomFields => Document.CustomFields;

    /// <summary>
    /// Saves the original file as a file of this find's person (<see cref="FileSaver"/>: quota, type by its first bytes), at most 25 MiB, through a temp file so it is never whole in memory. The failures are those of the reader
    /// and of an upload (<c>files.quota</c>, <c>files.too_large</c>).
    /// </summary>
    public async Task<Result<StoredFile>> SaveOriginalAsync(string? name = null, string ownerKey = "", CancellationToken ct = default)
    {
        if (_over) throw new InvalidOperationException("A find is used only while it is taken.");
        if (_files is null) throw new InvalidOperationException("This find has no file part.");
        // the document's own time limit counts too, whatever token the consumer gives
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _limit);
        var path = Path.Combine(Path.GetTempPath(), "paperless-" + Guid.NewGuid().ToString("N"));
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None, Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using var temp = new FileStream(path, options);
        var fetched = await _source.DownloadAsync(_target, Summary.Id, temp, original: true, rules: null, linked.Token);
        if (!fetched.Ok) return fetched.Error!;
        temp.Position = 0;
        return await _files.SaveAsync(Person, temp, name ?? Document.OriginalFileName ?? fetched.Value.FileName, ownerKey, linked.Token);
    }

    internal void Close() => _over = true;
}
