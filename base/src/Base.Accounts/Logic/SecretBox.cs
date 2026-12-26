using System.Security.Cryptography;
using System.Text;

namespace Base.Accounts;

/// <summary>
/// Encrypts small secrets for the database (the authenticator secret, later tokens of outside accounts) with AES-256-GCM from .NET.
/// The key (32 bytes) is not in the database: it lives in a file in the data folder of the app, made at the first start. A dump of the database alone
/// reveals no secret (AUTH-06). Format: nonce (12) + tag (16) + cipher text. The id of the owning row is bound in as associated data, so a value
/// cannot be moved to another row.
/// </summary>
public sealed class SecretBox
{
    private const int NonceSize = 12, TagSize = 16;
    public const string KeyFileName = "secret.key";
    private readonly byte[] _key;

    public SecretBox(string base64Key)
    {
        try { _key = Convert.FromBase64String(base64Key.Trim()); }
        catch (FormatException) { throw new InvalidOperationException("The secret key is not valid Base64 (32 random bytes)."); }
        if (_key.Length != 32) throw new InvalidOperationException("The secret key must be 32 bytes long.");
    }

    /// <summary>
    /// Which key applies: the given value when set (tests), else the key file in <paramref name="dataDir"/>. A missing file is created once
    /// (32 random bytes, readable for the server only) and used unchanged from then on. Throws when the folder cannot be written:
    /// without a key that survives a restart, nobody could sign in after the next update.
    /// </summary>
    public static string ResolveKey(string? fixedValue, string dataDir)
    {
        if (!string.IsNullOrWhiteSpace(fixedValue)) return fixedValue;
        var path = Path.Combine(dataDir, KeyFileName);
        try
        {
            if (File.Exists(path)) return File.ReadAllText(path).Trim();
            Directory.CreateDirectory(dataDir);
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using var fs = new FileStream(path, options);
                fs.Write(Encoding.ASCII.GetBytes(key + "\n"));
            }
            catch (IOException) when (File.Exists(path)) { return File.ReadAllText(path).Trim(); }   // another start was faster
            return key;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            throw new InvalidOperationException($"The data folder '{dataDir}' cannot be written. The server keeps its key there ({KeyFileName}); mount a volume the server owns.", e);
        }
    }

    public byte[] Encrypt(string plain, Guid ownerId)
    {
        var data = Encoding.UTF8.GetBytes(plain);
        var result = EncryptBytes(data, ownerId);
        CryptographicOperations.ZeroMemory(data);
        return result;
    }

    /// <summary>The same for bytes, such as a file an app keeps sealed on disk (decision 1007): the same format and the same binding to the owner's id.</summary>
    public byte[] EncryptBytes(ReadOnlySpan<byte> data, Guid ownerId)
    {
        var result = new byte[NonceSize + TagSize + data.Length];
        var nonce = result.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, data, result.AsSpan(NonceSize + TagSize), result.AsSpan(NonceSize, TagSize), ownerId.ToByteArray());
        return result;
    }

    /// <summary>The sealed value as text for a column: Base64 of <see cref="Encrypt"/>. The one place that does this round trip, so no store writes it again (decision 582).</summary>
    public string SealText(string plain, Guid ownerId) => Convert.ToBase64String(Encrypt(plain, ownerId));

    /// <summary>The secret of a text made by <see cref="SealText"/>, or null when there is none or it cannot be opened: no value, not Base64, another key, another owner, damaged.</summary>
    public string? OpenText(string? stored, Guid ownerId)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try { return Decrypt(Convert.FromBase64String(stored), ownerId); }
        catch (FormatException) { return null; }
    }

    /// <returns>The secret, or null when it cannot be decrypted (another key, another owner, damaged).</returns>
    public string? Decrypt(byte[] sealedValue, Guid ownerId)
    {
        if (DecryptBytes(sealedValue, ownerId) is not { } plain) return null;
        var text = Encoding.UTF8.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        return text;
    }

    /// <summary>Opens what <see cref="EncryptBytes"/> sealed (decision 1007).</summary>
    /// <returns>The bytes, or null when they cannot be decrypted (another key, another owner, damaged).</returns>
    public byte[]? DecryptBytes(ReadOnlySpan<byte> sealedValue, Guid ownerId)
    {
        if (sealedValue.Length < NonceSize + TagSize) return null;
        var plain = new byte[sealedValue.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(sealedValue[..NonceSize], sealedValue[(NonceSize + TagSize)..], sealedValue.Slice(NonceSize, TagSize), plain, ownerId.ToByteArray());
            return plain;
        }
        catch (CryptographicException) { return null; }
    }
}
