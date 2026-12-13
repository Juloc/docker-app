using System.Globalization;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web.Settings;
using Npgsql;

namespace Base.Web.Files;

// The services of the file part (decision 407, FILE-01 to FILE-05). Every one of a person names the person: the id of the caller, never an input (DATA-03). The bytes are the doors' business (FileDoors) and the disk's (FileDisk);
// a service only keeps the rows, the quota and the links. None of them is a tool: a file is a person's own and an AI never reads or shares it by itself (TOOL-04).

/// <summary>What an app may add to who reads a file (DATA-03: another person reaches a row only through an explicit share, and the share is the app's). The owner always may; this is asked only when the file is NOT the caller's.</summary>
public interface IFileAccess
{
    /// <summary>Whether <paramref name="caller"/> may read (download) <paramref name="file"/> that belongs to somebody else: the app looks at its own row the owner key names (<c>item:42</c>) and its own share of it. It never changes anything.</summary>
    ValueTask<bool> MayReadAsync(Caller caller, StoredFile file, CancellationToken ct);
}

/// <summary>Told after a file is stored and after its bytes are removed: the seam for what is made of a file (a thumbnail, F3). It runs after the commit and must not throw; a fault is logged and never undoes the file.</summary>
public interface IFileObserver
{
    ValueTask SavedAsync(StoredFile file, string path, CancellationToken ct);

    ValueTask RemovedAsync(Guid id, CancellationToken ct);
}

/// <summary>The limits the settings give (FILE-01), with their defaults and the range a value may be in. The largest file is never larger than the space of a person.</summary>
public static class FileLimits
{
    public static (long MaxFile, long Quota) Of(IEnumerable<(string Key, string Value)> settings)
    {
        int Get(string key, int fallback, int max) =>
            settings.FirstOrDefault(s => s.Key == key) is { Value: { } v } && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= max ? n : fallback;
        var quota = FileRules.Bytes(Get(FileRules.QuotaMbKey, FileRules.DefaultQuotaMb, FileRules.QuotaMbLimit));
        var max = FileRules.Bytes(Get(FileRules.MaxMbKey, FileRules.DefaultMaxMb, FileRules.MaxMbLimit));
        return (Math.Min(max, quota), quota);
    }

    /// <summary>The space of a person (used, allowed, the largest file) in one read: for the service that tells it, the upload door and the save of the server.</summary>
    public static async ValueTask<FileUse> ReadAsync(SqlScope sql, Guid person, CancellationToken ct)
    {
        var batch = sql.Batch();
        var used = batch.Add(FileStore.UsedSql, static r => r.GetInt64(0), person);
        var settings = batch.Add(SettingsStore.InstanceSql, static r => (r.GetString(0), r.GetString(1)));
        await batch.RunAsync(ct);
        var (max, quota) = Of(settings.Items);
        return new FileUse(used.Items[0], quota, max);
    }
}

/// <summary>The space of the caller: used, allowed, and the largest file. One read.</summary>
[NoTool("the files are the person's own")]
public sealed class ReadFileUse : Service<None, FileUse>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<FileUse>> Run(Call<None> c) => await FileLimits.ReadAsync(c.Sql, c.UserId, c.Ct);
}

/// <summary>Which files to list: of one owner key (<c>item:42</c>; empty: those of the person alone) or all (null), the newest <see cref="Limit"/> (at most 500).</summary>
public sealed record FileQuery(string? OwnerKey = null, int Limit = 200);

/// <summary>The files of the caller, newest first, with how many live links each has, and the space, in one batch.</summary>
[NoTool("the files are the person's own")]
public sealed class ListFiles(TimeProvider clock) : Service<FileQuery, FileList>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override Error? Validate(FileQuery i)
    {
        var v = new Validator();
        if (!FileRules.OwnerKeyOk(i.OwnerKey)) v.Fail("ownerKey", Validator.NotValid);
        if (i.Limit is < 1 or > 500) v.Fail("limit", Validator.OutOfRange);
        return v.Error;
    }

    protected override async ValueTask<Result<FileList>> Run(Call<FileQuery> c)
    {
        var batch = c.Sql.Batch();
        var files = batch.Add(FileStore.ListSql, FileStore.ReadListed, c.UserId, c.In.OwnerKey, clock.GetUtcNow(), c.In.Limit);
        var used = batch.Add(FileStore.UsedSql, static r => r.GetInt64(0), c.UserId);
        var settings = batch.Add(SettingsStore.InstanceSql, static r => (r.GetString(0), r.GetString(1)));
        await batch.RunAsync(c.Ct);
        var (max, quota) = FileLimits.Of(settings.Items);
        return new FileList(files.Items, new FileUse(used.Items[0], quota, max));
    }
}

/// <summary>
/// One file the caller may read: their own, or, when the app registered an <see cref="IFileAccess"/>, one the app's own share lets them read (DATA-03). Another person's file and one that does not exist are the same "not found". The statement for the owner names the
/// owner; the second statement (by id alone) is only made when the app has such a rule, and only its answer opens the file.
/// </summary>
[NoTool("the files are the person's own")]
public sealed class OpenFile(IEnumerable<IFileAccess> access) : Service<Guid, StoredFile>
{
    private readonly IFileAccess[] _access = [.. access];

    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<StoredFile>> Run(Call<Guid> c)
    {
        var own = await c.Sql.QueryAsync(FileStore.ReadSql, FileStore.ReadRow, c.Ct, c.In, c.UserId);
        if (own.Count == 1) return own[0];
        if (_access.Length == 0) return Error.NotFound();
        var any = await c.Sql.QueryAsync(FileStore.ReadAnySql, FileStore.ReadRow, c.Ct, c.In);
        if (any.Count == 1) foreach (var rule in _access) if (await rule.MayReadAsync(c.Caller, any[0], c.Ct)) return any[0];
        return Error.NotFound();
    }
}

/// <summary>A file of the caller with its links (without their tokens), for the page that shares it.</summary>
[NoTool("the files are the person's own")]
public sealed class ReadFileWithLinks : Service<Guid, FileWithLinks>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<FileWithLinks>> Run(Call<Guid> c)
    {
        var batch = c.Sql.Batch();
        var file = batch.Add(FileStore.ReadSql, FileStore.ReadRow, c.In, c.UserId);
        var links = batch.Add(FileStore.LinksSql, FileStore.ReadLink, c.In, c.UserId);
        await batch.RunAsync(c.Ct);
        return file.Items.Count == 1 ? new FileWithLinks(file.Items[0], links.Items) : Error.NotFound();
    }
}

/// <summary>
/// Writes the row of a file whose bytes the upload door has put in place (FILE-01): after the lock of the person, the quota and the number of files are checked once more with the real size, so two uploads that run together cannot both fit. The door removes the bytes
/// when this refuses. The owner is the caller; the input checks itself.
/// </summary>
[NoTool("the files are the person's own")]
public sealed class SaveFile(TimeProvider clock) : Service<FileDraft, StoredFile>
{
    public const string Quota = "files.quota", TooMany = "files.too_many";

    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override Error? Validate(FileDraft d) => Check(d);

    protected override async ValueTask<Result<StoredFile>> Run(Call<FileDraft> c) => await StoreAsync(c.Tx, c.UserId, c.In, clock, c.Ct);

    /// <summary>The check of a draft (what <see cref="Validate"/> says), for the save of the server too.</summary>
    internal static Error? Check(FileDraft d)
    {
        var v = new Validator();
        if (d.Id == Guid.Empty) v.Fail("id", Validator.NotValid);
        if (!FileRules.OwnerKeyOk(d.OwnerKey)) v.Fail("ownerKey", Validator.NotValid);
        if (d.Name.Length is < 1 or > FileNames.Max * 2 || d.Name.Any(char.IsControl)) v.Fail("name", Validator.NotValid);
        if (d.MediaType.Length is < 3 or > 100) v.Fail("mediaType", Validator.NotValid);
        if (d.DeclaredType.Length > 100) v.Fail("declaredType", Validator.NotValid);
        if (d.Size < 1) v.Fail("size", Validator.OutOfRange);
        if (d.Sha256.Length != 32) v.Fail("sha256", Validator.NotValid);
        return v.Error;
    }

    /// <summary>The row of a file in the transaction <paramref name="tx"/>: the largest file, the space and the count under the lock of the person. The one place the rule lives; the service and the save of the server (<see cref="FileSaver"/>) both end here.</summary>
    internal static async ValueTask<Result<StoredFile>> StoreAsync(SqlTx tx, Guid person, FileDraft d, TimeProvider clock, CancellationToken ct)
    {
        var settings = await tx.QueryAsync(SettingsStore.InstanceSql, static r => (r.GetString(0), r.GetString(1)), ct);
        var (max, quota) = FileLimits.Of(settings);
        if (d.Size > max) return new Error(ErrorKind.TooLarge, "files.too_large", "The file is larger than allowed.");
        var now = clock.GetUtcNow();
        var refused = await FileStore.InsertAsync(tx, person, d, quota, now, ct);
        if (refused is not null) return new Error(ErrorKind.Conflict, refused, refused == Quota ? "The space is used up." : "Too many files.");
        return new StoredFile(d.Id, person, d.OwnerKey, d.Name, d.MediaType, d.DeclaredType, d.Size, d.Sha256, now);
    }
}

/// <summary>Deletes a file of the caller (into the bin: its links stop opening at once, the bytes go at the next purge after 30 days; <see cref="RestoreFile"/> brings it back). Another person's id is "not found".</summary>
[NoTool("deleting files is the person's own step, never an AI's")]
public sealed class DeleteFile(TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c) =>
        await FileStore.DeleteAsync(c.Tx, c.UserId, c.In, clock.GetUtcNow(), c.Ct) ? new None() : Error.NotFound();
}

/// <summary>Takes a file of the caller out of the bin (the Undo of the toast, decision 484): only their own, only within 30 days. Anything else is "not found".</summary>
[NoTool("restoring files is the person's own step, never an AI's")]
public sealed class RestoreFile(TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c) =>
        await FileStore.RestoreAsync(c.Tx, c.UserId, c.In, clock.GetUtcNow(), c.Ct) ? new None() : Error.NotFound();
}

/// <summary>How a new link is made: which file, for how many days (1 to 90) and, optionally, how many downloads at most (1 to 10 000).</summary>
public sealed record FileLinkInput(Guid FileId, int Days = FileRules.DefaultLinkDays, int? MaxDownloads = null);

/// <summary>
/// Makes a link that shares one file outward (FILE-04). It hands the file to anybody who has the address, so it is a step that reaches beyond the app and asks the person to confirm it is them within the last five minutes (AUTH-15, purpose <see cref="Purpose"/>); the proof is
/// not used up (a person who shares three files in a row confirms once). The token is made here, 256 random bits; only its hash is stored and the token comes back ONCE, in this answer. The history line names the file and the days, never the token.
/// </summary>
[NoTool("a public link hands a file out: a step the person takes and confirms themselves")]
public sealed class CreateFileLink(TimeProvider clock, AuditStore audit) : Service<FileLinkInput, NewFileLink>
{
    public const string Purpose = "files.share";

    public override ServiceInfo Info => new(Op.Write, Permissions.Session) { StepUp = Purpose };

    protected override Error? Validate(FileLinkInput i)
    {
        var v = new Validator();
        if (i.FileId == Guid.Empty) v.Fail("fileId", Validator.NotValid);
        if (i.Days is < 1 or > FileRules.MaxLinkDays) v.Fail("days", Validator.OutOfRange);
        if (i.MaxDownloads is { } n && (n < 1 || n > FileRules.MaxLinkDownloads)) v.Fail("maxDownloads", Validator.OutOfRange);
        return v.Error;
    }

    protected override async ValueTask<Result<NewFileLink>> Run(Call<FileLinkInput> c)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddDays(c.In.Days);
        var (token, hash) = FileRules.NewToken();
        var id = await FileStore.AddLinkAsync(c.Tx, c.UserId, c.In.FileId, hash, now, expires, c.In.MaxDownloads, c.Ct);
        if (id is null)
        {
            // no such live file of the caller's (not found), or it has too many live links: the page tells them apart by asking for the file first; here both end the call
            return Error.NotFound("files.link_refused", "No such file, or it has too many links.");
        }
        await audit.AddAsync(c.Tx, c.Caller.Name, "file.link.created", c.Client.Ip, $"file={c.In.FileId:N} days={c.In.Days}" + (c.In.MaxDownloads is { } n ? $" max={n}" : ""), c.Ct);
        return new NewFileLink(id.Value, token, expires);
    }
}

/// <summary>Takes a link of the caller back (FILE-04): it stops opening at once. The answer is the id of its file. Another person's link is "not found". The history line names the file, never the token.</summary>
[NoTool("taking a link back is the person's own step")]
public sealed class RevokeFileLink(TimeProvider clock, AuditStore audit) : Service<Guid, Guid>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<Guid>> Run(Call<Guid> c)
    {
        var file = await FileStore.RevokeLinkAsync(c.Tx, c.UserId, c.In, clock.GetUtcNow(), c.Ct);
        if (file is null) return Error.NotFound();
        await audit.AddAsync(c.Tx, c.Caller.Name, "file.link.revoked", c.Client.Ip, $"file={file:N}", c.Ct);
        return file.Value;
    }
}

/// <summary>
/// The public door's one question (FILE-04): is there a live link with this token, and which file does it open? The token is checked for its shape and hashed here; the link is found and the request counted in ONE statement (<see cref="FileStore.TakeLinkAsync"/>). Public: there
/// is no session and no caller; Execute: the statement takes its own connection (the door is no page, the connection is counted all the same, PERF-02). Anything that does not open is the same "not found", so the door cannot be asked why.
/// </summary>
public sealed class OpenSharedFile(NpgsqlDataSource db, TimeProvider clock) : Service<string, StoredFile>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<StoredFile>> Run(Call<string> c)
    {
        if (!FileRules.TokenShape(c.In)) return Error.NotFound();
        var file = await FileStore.TakeLinkAsync(db, FileRules.HashOf(c.In), clock.GetUtcNow(), c.Ct);
        return file is null ? Error.NotFound() : file;
    }
}
