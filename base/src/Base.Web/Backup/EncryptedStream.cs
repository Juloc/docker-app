using System.Security.Cryptography;
using Base.Accounts;

namespace Base.Web.Backup;

/// <summary>
/// An encrypted file of any size, written and read record by record: exactly the content coding aes128gcm of RFC 8188 (<see cref="Rfc8188"/>, the one implementation in the base, shared with Web Push). The master key (32 bytes) is the input keying material;
/// every file has its own random 16-byte salt, so its own key and nonce; the record size is 65536 bytes; the key id of the header is empty (idlen 0): the app knows which master key belongs to which file by its name or its own key file.
/// Faults are <see cref="BackupException"/> with <c>backup_corrupt</c> (a bad tag, a record changed, swapped, repeated, data after the last record, a wrong key), <c>backup_truncated</c> (the last record is missing) or <c>backup_format</c> (a record size this reader refuses).
/// </summary>
public static class EncryptedStream
{
    public const int RecordSize = 64 * 1024;

    public static Task EncryptAsync(Stream plain, Stream output, ReadOnlyMemory<byte> masterKey, CancellationToken ct) =>
        EncryptAsync(plain, output, masterKey, RandomNumberGenerator.GetBytes(Rfc8188.SaltSize), 0, ct);

    /// <summary>The seam for tests: a given salt, and the number of the first record.</summary>
    internal static Task EncryptAsync(Stream plain, Stream output, ReadOnlyMemory<byte> masterKey, byte[] salt, uint firstRecord, CancellationToken ct)
    {
        CheckKey(masterKey);
        return Rfc8188.EncryptAsync(plain, output, masterKey, salt, RecordSize, ReadOnlyMemory<byte>.Empty, ct, 0, firstRecord);
    }

    /// <summary>
    /// Writes the plain text to <paramref name="plain"/> record by record, each only after its tag checked, so an earlier part may already be written when a later record fails. THE RULE: on any <see cref="BackupException"/> (or any failure)
    /// the output is discarded, never used; for a file use <see cref="DecryptToFileAsync"/>, which does that.
    /// </summary>
    public static async Task DecryptAsync(Stream encrypted, Stream plain, ReadOnlyMemory<byte> masterKey, CancellationToken ct)
    {
        CheckKey(masterKey);
        try { await Rfc8188.DecryptAsync(encrypted, plain, masterKey, RecordSize, ct); }
        catch (Rfc8188Exception e)
        {
            throw new BackupException(e.Kind switch { Rfc8188Exception.Truncated => BackupException.Truncated, Rfc8188Exception.Format => BackupException.Format, _ => BackupException.Corrupt }, e.Message);
        }
    }

    private static void CheckKey(ReadOnlyMemory<byte> masterKey)
    {
        if (masterKey.Length != 32) throw new ArgumentException("The master key is 32 bytes.", nameof(masterKey));
    }

    /// <summary>
    /// Decrypts into <c>destPath.tmp-&lt;random&gt;</c> (created new, 0600), flushes it to disk and renames it to <paramref name="destPath"/> only after success; on any failure the temporary file is deleted and the exception goes on. A half-restored file never has the final name.
    /// </summary>
    public static async Task DecryptToFileAsync(Stream encrypted, string destPath, ReadOnlyMemory<byte> masterKey, CancellationToken ct)
    {
        var tmp = destPath + ".tmp-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, BufferSize = 81920, Options = FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var file = new FileStream(tmp, options))
            {
                await DecryptAsync(encrypted, file, masterKey, ct);
                await file.FlushAsync(ct);
                file.Flush(true);
            }
            File.Move(tmp, destPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
