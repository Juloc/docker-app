using System.Security.Cryptography;
using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>
/// Opens a set of the machine backup on a machine that has nothing else (docs/BACKUP.md): <c>backup-open &lt;set folder&gt; &lt;output folder&gt;</c> reads the recovery key from the first line of standard input (never from an argument, so it stands in no process list and no shell history), unwraps
/// <c>key.wrapped</c> (<see cref="RecoveryKey.Unwrap"/>), or takes the key that lies beside the sets when a third argument names that folder or file (decision 210, <see cref="KeyBeside"/>; nothing is read from standard input then), decrypts the manifest and every file with <see cref="EncryptedStream"/>, checks each SHA-256 against the manifest and writes the plain files (mode 0600) under the names of the set's files with the ending that says what opens them. It writes nothing
/// else and prints no key. Exit codes: 0 done, 2 a folder is wrong, 3 the recovery key does not open the set, 4 a file is damaged or does not fit the manifest.
/// </summary>
public static class BackupOpen
{
    /// <summary>The name of a plain file in the output folder: the file's own name in the set (a number, what it is, the stack and the part) and the ending that tells what opens it.</summary>
    public static string OutputName(ManifestFile f)
    {
        var ending = f.Kind switch { BackupRules.Volume or BackupRules.Folders => ".tar.gz", BackupRules.Stacks => ".json", BackupRules.DbGlobals => ".sql", _ => f.Engine == "postgres" ? ".dump" : ".sql" };
        return f.File[..^4] + ending;
    }

    /// <summary>The key among the key files at <paramref name="path"/> (a folder of them, or one) that opens the set's manifest.</summary>
    private static async Task<byte[]?> BesideKeyAsync(string path, FolderTarget set, CancellationToken ct)
    {
        var files = Directory.Exists(path) ? Directory.GetFiles(path, "*.key") : File.Exists(path) ? [path] : [];
        if (await set.ReadAsync(BackupRules.ManifestFileName, ct) is not { } manifest) return null;
        foreach (var file in files)
        {
            if (KeyBeside.Read(await File.ReadAllBytesAsync(file, ct)) is not { } key) continue;
            try
            {
                using var plain = new MemoryStream();
                await EncryptedStream.DecryptAsync(new MemoryStream(manifest), plain, key, ct);
                return key;
            }
            catch (BackupException) { }
        }
        return null;
    }

    public static async Task<int> RunAsync(string setFolder, string outFolder, TextReader input, TextWriter output, TextWriter error, CancellationToken ct, string? beside = null)
    {
        if (!Directory.Exists(setFolder) || !Directory.Exists(outFolder)) { await error.WriteLineAsync("The set folder and the output folder must exist."); return 2; }
        var files = new FolderTarget(setFolder);
        byte[]? key;
        if (beside is not null)
        {
            key = await BesideKeyAsync(beside, files, ct);
            if (key is null) { await error.WriteLineAsync("No key file there opens this set."); return 3; }
        }
        else
        {
            var recovery = RecoveryKey.Parse(await input.ReadLineAsync(ct));
            if (recovery is null) { await error.WriteLineAsync("The first line of the input must be the recovery key."); return 3; }
            var wrapped = await files.ReadAsync(BackupRules.KeyFileName, ct);
            key = wrapped is null || RecoveryKey.FromFile(wrapped, BackupRules.WrapFormat) is not { } blob ? null : RecoveryKey.Unwrap(blob, recovery, BackupRules.WrapFormat);
            CryptographicOperations.ZeroMemory(recovery);
            if (key is null) { await error.WriteLineAsync("This recovery key does not open this set (or the set has no key.wrapped)."); return 3; }
        }
        try
        {
            var encrypted = await files.ReadAsync(BackupRules.ManifestFileName, ct);
            if (encrypted is null) { await error.WriteLineAsync("The set has no manifest: it is incomplete."); return 4; }
            using var plain = new MemoryStream();
            await EncryptedStream.DecryptAsync(new MemoryStream(encrypted), plain, key, ct);
            var manifest = BackupRules.ReadManifest(plain.ToArray());
            if (manifest is null) { await error.WriteLineAsync("The manifest cannot be read."); return 4; }
            foreach (var f in manifest.Files)
            {
                if (!FolderTarget.IsSafeName(f.File)) { await error.WriteLineAsync("A file name of the manifest is not plain."); return 4; }
                await using var stream = await files.OpenReadAsync(f.File, ct);
                if (stream is null) { await error.WriteLineAsync("Missing file: " + f.File); return 4; }
                var target = Path.Combine(outFolder, OutputName(f));
                // decrypted beside the final name and moved there only after the fingerprint fits: a damaged or stopped run leaves no file under a real name
                var part = target + ".part";
                try
                {
                    await EncryptedStream.DecryptToFileAsync(stream, part, key, ct);
                    await using (var check = File.OpenRead(part))
                        if (check.Length != f.Size || Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct)) != f.Sha256) { await error.WriteLineAsync("The fingerprint does not fit: " + f.File); return 4; }
                    File.Move(part, target, true);
                }
                finally { if (File.Exists(part)) File.Delete(part); }
                await output.WriteLineAsync(Path.GetFileName(target));
            }
            return 0;
        }
        catch (BackupException e) { await error.WriteLineAsync("A file is damaged (" + e.Code + ")."); return 4; }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
