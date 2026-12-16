using System.Security.Cryptography;
using System.Text;
using Base.Accounts;

namespace Base.Web.Backup;

/// <summary>How a wrapped key is written: the first line of the file and the HKDF info (also the AES-GCM associated data). An app picks its own and never changes it, so old files stay readable.</summary>
public sealed record KeyWrapFormat(string Header, string Info)
{
    internal byte[] InfoBytes => Encoding.ASCII.GetBytes(Info);
}

/// <summary>
/// The recovery key: 256 random bits that only the owner knows (a password manager); the server never keeps them. A secret key is WRAPPED with it (AES-256-GCM, the key from HKDF-SHA256 of the recovery key and the format's info):
/// the wrapped file may lie beside a backup, without the recovery key it is worthless. Shown as 52 characters of Base32 in groups of four. Moved from JulOS; its file format is <c>new KeyWrapFormat("JULOS-KEY-WRAP 1", "julos-key-wrap-v1")</c>.
/// </summary>
public static class RecoveryKey
{
    public static byte[] New() => RandomNumberGenerator.GetBytes(32);

    /// <summary>Readable: capital letters and digits in groups of four, separated by dashes.</summary>
    public static string Format(byte[] key)
    {
        var text = Base32.Encode(key);
        return string.Join('-', Enumerable.Range(0, (text.Length + 3) / 4).Select(i => text.Substring(i * 4, Math.Min(4, text.Length - i * 4))));
    }

    /// <summary>Reads what a person typed (dashes, spaces and case do not matter). Null when it cannot be a recovery key.</summary>
    public static byte[]? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 100) return null;
        try { var key = Base32.Decode(text.Replace("-", "").Replace(" ", "").Trim().ToUpperInvariant()); return key.Length == 32 ? key : null; }
        catch (FormatException) { return null; }
    }

    private static byte[] Derive(byte[] recoveryKey, byte[] info) => HKDF.DeriveKey(HashAlgorithmName.SHA256, recoveryKey, 32, info: info);

    /// <summary>The wrapped form of the key: nonce (12), tag (16), cipher text.</summary>
    public static byte[] Wrap(byte[] secretKey, byte[] recoveryKey, KeyWrapFormat format)
    {
        var info = format.InfoBytes;
        var key = Derive(recoveryKey, info);
        try
        {
            var result = new byte[12 + 16 + secretKey.Length];
            RandomNumberGenerator.Fill(result.AsSpan(0, 12));
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(result.AsSpan(0, 12), secretKey, result.AsSpan(28), result.AsSpan(12, 16), info);
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>The key, or null for a wrong recovery key (or a damaged file).</summary>
    public static byte[]? Unwrap(byte[] wrapped, byte[] recoveryKey, KeyWrapFormat format)
    {
        if (wrapped.Length < 29) return null;
        var info = format.InfoBytes;
        var key = Derive(recoveryKey, info);
        var plain = new byte[wrapped.Length - 28];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(wrapped.AsSpan(0, 12), wrapped.AsSpan(28), wrapped.AsSpan(12, 16), plain, info);
            return plain;
        }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>The content of the file beside a backup: a header line and the wrapped bytes as Base64.</summary>
    public static byte[] ToFile(byte[] wrapped, KeyWrapFormat format) => Encoding.ASCII.GetBytes(format.Header + "\n" + Convert.ToBase64String(wrapped) + "\n");

    public static byte[]? FromFile(byte[] file, KeyWrapFormat format)
    {
        var lines = Encoding.ASCII.GetString(file).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != 2 || lines[0] != format.Header) return null;
        try { return Convert.FromBase64String(lines[1]); }
        catch (FormatException) { return null; }
    }
}
