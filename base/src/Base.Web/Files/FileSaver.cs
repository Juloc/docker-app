using Base.Accounts;
using Base.Core;
using Base.Data;

namespace Base.Web.Files;

/// <summary>
/// A save of the server: bytes the APP made (a mail's attachment it fetched, a receipt it rendered) become a file of a person, by the same road as an upload (FILE-01, FILE-02): the stream is written to a temporary file while it is counted, hashed and judged by its first bytes
/// (<see cref="FileIntake"/>, the code of the upload door), the largest file, the space of the person and the number of files are checked, once early and once under the lock of the person (<see cref="SaveFile.StoreAsync"/>), and the observers (the thumbnail) are told after
/// the commit. Never a page and never a service: no session asks for it, the app's own code does, for a person it names (DATA-03: the owner is the person given, the name and the owner key are cleaned like an upload's). A failed save leaves no row and no bytes.
/// </summary>
public sealed class FileSaver(DataSources data, FileDisk disk, TimeProvider clock, FileUploads uploads, IEnumerable<IFileObserver> observers, ILogger<FileSaver> log)
{
    /// <summary>
    /// Stores <paramref name="stream"/> as a file of <paramref name="person"/>. <paramref name="name"/> is cleaned like the name of an upload (never a path); <paramref name="ownerKey"/> says what the file belongs to (<c>mail:42</c>, empty: the person's own).
    /// The stored type is what the first bytes say, whatever the name says. The answer is the stored file, or the same refusals an upload meets: <c>files.too_large</c>, <c>files.quota</c>, <c>files.too_many</c>, <c>files.empty</c> (no byte), <c>files.busy</c> (three saves of the person run already).
    /// </summary>
    public async Task<Result<StoredFile>> SaveAsync(Guid person, Stream stream, string name, string ownerKey = "", CancellationToken ct = default)
    {
        if (person == Guid.Empty || !FileRules.OwnerKeyOk(ownerKey)) return Error.Invalid("invalid", "The file could not be saved.");
        using var place = uploads.TryEnter(person);
        if (place is null) return Error.Conflict("files.busy", "Too many files are being saved.");

        FileUse limits;
        await using (var sql = new SqlScope(data.Read)) limits = await FileLimits.ReadAsync(sql, person, ct);
        var taken = await FileIntake.TakeAsync(stream, disk, FileNames.Clean(name), "", ownerKey, limits, ct);
        if (taken.Failed is { } failed) return Refusal(failed);
        var draft = taken.Draft!;

        var stored = false;
        try
        {
            if (SaveFile.Check(draft) is { } wrong) return wrong;
            Result<StoredFile> saved;
            await using (var tx = await SqlTx.BeginAsync(data.Write, ct))
            {
                try
                {
                    saved = await SaveFile.StoreAsync(tx, person, draft, clock, ct);
                    if (saved.Ok) await tx.CommitAsync(ct); else await tx.RollbackAsync();
                }
                catch { await tx.RollbackAsync(); throw; }
            }
            if (!saved.Ok) return saved.Error!;
            stored = true;       // from here on the sweep and the purge own the bytes
            await FileIntake.NotifyAsync(observers, saved.Value, disk.PathOf(draft.Id), log, ct);
            return saved;
        }
        finally
        {
            if (!stored) disk.Delete(draft.Id);
        }
    }

    private static Error Refusal(string code) => code switch
    {
        "files.too_large" => new Error(ErrorKind.TooLarge, code, "The file is larger than allowed."),
        "files.quota" => Error.Conflict(code, "The space is used up."),
        _ => Error.Invalid(code, "The file is empty."),
    };
}
