using System.Buffers;
using System.Security.Cryptography;
using Base.Accounts;

namespace Base.Web.Files;

/// <summary>What <see cref="FileIntake.TakeAsync"/> made of a stream: the code of the limit it ran into (<c>files.too_large</c>, <c>files.quota</c>, <c>files.empty</c>), or the draft of a file whose bytes are in place.</summary>
internal readonly record struct FileTaken(string? Failed, FileDraft? Draft);

/// <summary>
/// The one way bytes become a file of the store (FILE-01, FILE-02): a stream is written to a temporary file while it is counted, hashed and judged by its first bytes, it stops the moment it is larger than the setting or the person's space would be used up,
/// and a finished one is moved into place under a new id. The upload door (<see cref="FileDoors"/>) and the save of the server (<see cref="FileSaver"/>) both take their bytes through here, so they can never differ in a limit or in what a file is taken to be.
/// </summary>
internal static class FileIntake
{
    /// <summary>
    /// Reads <paramref name="source"/> to its end. A file that fits is in place on the disk (the caller writes its row, and removes the bytes with <see cref="FileDisk.Delete"/> when that fails); one that does not leaves nothing (no temporary file, no bytes).
    /// <paramref name="declared"/> is the type the sender claimed (kept apart, never served); the stored type is what the first bytes say (<see cref="FileKinds.Sniff"/>, never SVG or HTML).
    /// </summary>
    public static async Task<FileTaken> TakeAsync(Stream source, FileDisk disk, string shownName, string declared, string ownerKey, FileUse limits, CancellationToken ct)
    {
        string? tempPath = null;
        try
        {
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
                while ((read = await source.ReadAsync(buffer.AsMemory(), ct)) > 0)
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
            if (failed is not null) return new FileTaken(failed, null);       // the temporary file goes in the finally below

            var id = Guid.NewGuid();
            disk.Place(tempPath!, id);
            tempPath = null;
            return new FileTaken(null, new FileDraft(id, ownerKey, shownName, FileKinds.Served(FileKinds.Sniff(head.AsSpan(0, headLength))), declared, total, sha.GetHashAndReset()));
        }
        finally
        {
            if (tempPath is not null) FileDisk.DeleteTemp(tempPath);
        }
    }

    /// <summary>Tells the observers that a file is stored (after the commit). A fault of one is logged and never undoes the file.</summary>
    public static async Task NotifyAsync(IEnumerable<IFileObserver> observers, StoredFile file, string path, ILogger log, CancellationToken ct)
    {
        foreach (var observer in observers)
        {
            try { await observer.SavedAsync(file, path, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "A file observer failed for a stored file; the file stays."); }
        }
    }
}
