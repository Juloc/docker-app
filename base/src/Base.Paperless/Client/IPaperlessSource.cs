using Base.Core;

namespace Base.Paperless;

/// <summary>
/// A Paperless as a source of documents, read only: every call is a GET (never <c>post_document</c>, nothing is ever changed there). It speaks of documents, text and bytes, never of receipts or payslips, and works on its own,
/// without searches or worker (a one-time move of a whole archive). An expected failure is an <see cref="Error"/> whose code is one of <see cref="PaperlessCodes"/>; no message ever holds an address or a token.
/// </summary>
public interface IPaperlessSource
{
    /// <summary>
    /// One page of documents, oldest first (the order of the id; <see cref="PaperlessQuery.NewestChangedFirst"/> turns it). To walk an archive while documents are added, ask page 1 again each time with
    /// <see cref="PaperlessQuery.AfterId"/> set to the last id seen: nothing is lost and nothing comes twice.
    /// </summary>
    Task<Result<PaperlessPage>> ListAsync(PaperlessTarget target, PaperlessQuery query, int page = 1, CancellationToken ct = default);

    /// <summary>One document with the text Paperless itself read from it, its custom-field values and the name of the original file.</summary>
    Task<Result<PaperlessDocument>> GetAsync(PaperlessTarget target, long id, CancellationToken ct = default);

    /// <summary>What Paperless states about the original file (<c>/metadata/</c>): its checksum as it says it (information, not proven), its name and type.</summary>
    Task<Result<PaperlessFileInfo>> FileInfoAsync(PaperlessTarget target, long id, CancellationToken ct = default);

    /// <summary>
    /// Writes the file into <paramref name="to"/> (the original as it was added, or with <paramref name="original"/> false the archive version Paperless made), never holding it whole in memory, and says what was fetched:
    /// the type by its first bytes, the length and the SHA-256 of those bytes. By default only a pdf or a picture of at most 25 MiB (<see cref="PaperlessDownload"/>); on a failure <paramref name="to"/> may hold a part and is to be thrown away.
    /// </summary>
    Task<Result<PaperlessFetched>> DownloadAsync(PaperlessTarget target, long id, Stream to, bool original = true, PaperlessDownload? rules = null, CancellationToken ct = default);

    /// <summary>The same straight into a new file at <paramref name="path"/> (readable by this server only), which is removed again when the download fails.</summary>
    Task<Result<PaperlessFetched>> DownloadFileAsync(PaperlessTarget target, long id, string path, bool original = true, PaperlessDownload? rules = null, CancellationToken ct = default);

    /// <summary>All names of one kind (correspondents, document types, tags, custom fields).</summary>
    Task<Result<IReadOnlyList<PaperlessName>>> NamesAsync(PaperlessTarget target, PaperlessNameKind kind, CancellationToken ct = default);

    /// <summary>Whether the address and the token work: one small request.</summary>
    Task<Result<PaperlessInfo>> TestAsync(PaperlessTarget target, CancellationToken ct = default);
}

/// <summary>The codes of the failures of the reader; each has its text <c>err.&lt;code&gt;</c>.</summary>
public static class PaperlessCodes
{
    public const string Unreachable = "paperless.unreachable", Refused = "paperless.refused", RateLimited = "paperless.rate_limited", TooLarge = "paperless.too_large",
        Address = "paperless.address", Failed = "paperless.failed", NotADocument = "paperless.not_a_document", TokenRequired = "paperless.token_required",
        NotConnected = "paperless.not_connected", NoAddress = "paperless.no_address", PatternSlow = "paperless.pattern_slow", ConsumerFailed = "paperless.consumer_failed",
        TooSlow = "paperless.too_slow", SearchOff = "paperless.search_off";

    /// <summary>A failure that says the Paperless (not one document) is not usable now: a run stops and goes on later.</summary>
    internal static bool Stops(string code) => code is Unreachable or Refused or RateLimited or Address;
}

/// <summary>
/// What to list. Every part is optional; with none, every document. <paramref name="Text"/> is Paperless's filter on title and content, <paramref name="DocumentTypeIds"/> the kinds of document,
/// <paramref name="AfterId"/> only higher ids, <paramref name="ModifiedAfter"/> only changed after (whole seconds: the same second may come again); <paramref name="PageSize"/> is 1 to 100.
/// </summary>
public sealed record PaperlessQuery(string? Text = null, IReadOnlyList<long>? DocumentTypeIds = null, long? AfterId = null, DateTimeOffset? ModifiedAfter = null, int PageSize = 25)
{
    /// <summary>The newest changed document first instead of the oldest id first.</summary>
    public bool NewestChangedFirst { get; init; }
}

public sealed record PaperlessSummary(long Id, string Title, DateOnly? Created, DateTimeOffset? Modified, long? DocumentType, long? Correspondent, IReadOnlyList<long> Tags, long? OwnerId = null, long? ArchiveSerialNumber = null);

/// <summary>One page of finds: <paramref name="Count"/> is how many match in all, not only on this page; <paramref name="NextPage"/> is null at the last one.</summary>
public sealed record PaperlessPage(IReadOnlyList<PaperlessSummary> Items, int Count, int? NextPage);

/// <summary>A value of a custom field as text; <paramref name="DataType"/> is Paperless's own word for the field's type (<c>string</c>, <c>date</c>, <c>monetary</c>), null when this token may not read the fields.</summary>
public sealed record PaperlessFieldValue(long FieldId, string? Value, string? DataType = null);

/// <summary>Who owns a document; <paramref name="Name"/> is null when this token may not read the users.</summary>
public sealed record PaperlessOwner(long Id, string? Name);

public sealed record PaperlessDocument(PaperlessSummary Summary, string? Content, string? OriginalFileName, IReadOnlyList<PaperlessFieldValue> CustomFields, PaperlessOwner? Owner = null);

public sealed record PaperlessFileInfo(string? OriginalChecksum, string? OriginalFileName, string? MediaType, long? Size);

/// <summary>What a download may take. The default: a pdf, jpeg, png or webp (by its first bytes) of at most 25 MiB; <paramref name="MaxBytes"/> is at most 512 MiB.</summary>
public sealed record PaperlessDownload(long MaxBytes = PaperlessClient.MaxDownloadBytes, bool AnyType = false);

/// <summary>What was fetched: the type by the first bytes, the name the server gave, the length and the SHA-256 (hex, lower case) of the bytes.</summary>
public sealed record PaperlessFetched(string MediaType, string FileName, long Length, string Sha256);

public enum PaperlessNameKind { Correspondents, DocumentTypes, Tags, CustomFields }

public sealed record PaperlessName(long Id, string Name);

/// <summary>What a test learned: the version the server names, if it does.</summary>
public sealed record PaperlessInfo(string? ServerVersion);
