using System.Security.Cryptography;
using System.Text;
using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>
/// The key file next to the sets of a target whose key lies beside them (decision 210): the folder <c>key</c> of the target holds one file per install that wrote there, <c>backup-&lt;first 16 of the key's SHA-256&gt;.key</c> (mode 0600), with the machine's backup key in it.
/// Whoever can read the target can open every set: that is the choice. Without it a set opens away from this machine only with the recovery key.
/// </summary>
public static class KeyBeside
{
    public const string Header = "DOCKER-BACKUP-KEY 1";

    public static string FileName(ReadOnlySpan<byte> key) => "backup-" + Convert.ToHexStringLower(SHA256.HashData(key))[..16] + ".key";

    public static byte[] Write(ReadOnlySpan<byte> key) => Encoding.ASCII.GetBytes(Header + "\n" + Convert.ToBase64String(key) + "\n");

    /// <summary>The key of a key file; null when it is none.</summary>
    public static byte[]? Read(byte[] content)
    {
        var lines = Encoding.ASCII.GetString(content).Split('\n');
        if (lines.Length < 2 || lines[0].Trim() != Header) return null;
        var key = new byte[64];
        return Convert.TryFromBase64String(lines[1].Trim(), key, out var n) && n == 32 ? key[..32] : null;
    }

    /// <summary>
    /// Makes the target fit the choice: the key file of this install is written when it lies beside (and is not there), or every key file is removed (the person switched back). Answers whether a key file of ours lies there now.
    /// A target of a kind without folders of its own answers false.
    /// </summary>
    public static async Task<bool> ApplyAsync(IMachineTarget target, bool beside, ReadOnlyMemory<byte> key, CancellationToken ct)
    {
        var folder = await target.KeyFolderAsync(beside, ct);
        if (folder is null) return false;
        if (beside)
        {
            var name = FileName(key.Span);
            if (await folder.ReadAsync(name, ct) is null) await folder.PutAsync(name, new MemoryStream(Write(key.Span), false), ct);
            return true;
        }
        foreach (var file in await folder.ListAsync(ct))
            if (file.Name.EndsWith(".key", StringComparison.Ordinal)) await folder.DeleteAsync(file.Name, ct);
        await target.RemoveKeyFolderAsync(ct);
        return false;
    }

    /// <summary>The keys that lie beside the sets of a target; none when it has no key folder.</summary>
    public static async Task<IReadOnlyList<byte[]>> ReadAllAsync(IMachineTarget target, CancellationToken ct)
    {
        var keys = new List<byte[]>();
        if (await target.KeyFolderAsync(false, ct) is not { } folder) return keys;
        foreach (var file in await folder.ListAsync(ct))
            if (file.Name.EndsWith(".key", StringComparison.Ordinal) && await folder.ReadAsync(file.Name, ct) is { } content && Read(content) is { } key) keys.Add(key);
        return keys;
    }

    /// <summary>
    /// Decrypts a set's manifest: with this machine's key, else (a set another install made) with a key that lies beside the sets. Answers the plain manifest and the key that opened it (the one passed in when it is this machine's).
    /// The fault of the first try goes on when no key opens it.
    /// </summary>
    public static async Task<(byte[] Plain, byte[] Key)> OpenManifestAsync(IMachineTarget target, byte[] encrypted, byte[] own, CancellationToken ct)
    {
        async Task<byte[]> WithAsync(byte[] key)
        {
            using var plain = new MemoryStream();
            await EncryptedStream.DecryptAsync(new MemoryStream(encrypted), plain, key, ct);
            return plain.ToArray();
        }
        try { return (await WithAsync(own), own); }
        catch (BackupException) when (!ct.IsCancellationRequested)
        {
            foreach (var key in await ReadAllAsync(target, ct))
            {
                try { return (await WithAsync(key), key); }
                catch (BackupException) { }
            }
            throw;
        }
    }
}
