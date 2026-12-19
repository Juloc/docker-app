using System.Security.Cryptography;

namespace DockerApp.Install;

/// <summary>An image of an entry of a source, kept at a fetch (decision 197): the bytes, what they are by their first bytes, and their sha256 (lowercase hex). <see cref="Kind"/> is <c>icon</c> or <c>shot</c>, <see cref="Index"/> counts from 0 within the kind.</summary>
public sealed record NewAsset(string Kind, int Index, string ContentType, byte[] Bytes, string Sha256, string? Caption);

/// <summary>What the store reads of a stored image: the bytes to answer, never the address it came from.</summary>
public sealed record StoredAsset(string ContentType, byte[] Bytes, string Sha256);

/// <summary>Which image an entry has (no bytes): what the list of the store needs to name the doors. <see cref="Index"/> counts from 0 within the kind.</summary>
public sealed record AssetInfo(Guid SourceId, string Path, string Kind, int Index, string? Caption);

/// <summary>
/// The rules of the images of an entry of a source (decision 197); pure. An image is kept only when it is at most 256 KB and its first bytes say PNG, WebP or JPEG; nothing else is kept and nothing is decoded: no SVG (it can carry a script and a link),
/// no GIF, no text that is named like an image. The notes say which one was refused and why, in fixed words (never an address with a query, never a token).
/// </summary>
public static class SourceImages
{
    public const int MaxBytes = 256 * 1024, MaxShots = 6;
    public const string Icon = "icon", Shot = "shot";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The content type the first bytes name (<c>image/png</c>, <c>image/jpeg</c>, <c>image/webp</c>), or null for anything else.</summary>
    public static string? Sniff(ReadOnlySpan<byte> b)
    {
        if (b.Length > 8 && b[..8].SequenceEqual(Png)) return "image/png";
        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length > 12 && b[..4].SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    /// <summary>The image of these bytes, or the fixed word of why it is refused (<c>too_large</c>, <c>not_an_image</c>).</summary>
    public static (NewAsset? Asset, string? Refusal) Accept(string kind, int index, byte[] bytes, string? caption)
    {
        if (bytes.Length > MaxBytes) return (null, "too_large");
        if (Sniff(bytes) is not { } type) return (null, "not_an_image");
        return (new NewAsset(kind, index, type, bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)), caption), null);
    }

    /// <summary>A path inside the folder of the source: no leading slash, no <c>..</c> or empty part, no backslash or colon (what the parser lets through, asked again where the file is read).</summary>
    public static bool IsInnerPath(string? path) =>
        !string.IsNullOrEmpty(path) && path.Length <= 500 && !path.StartsWith('/') && !path.Contains('\\') && !path.Contains(':') && !path.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) && !path.Split('/').Any(p => p is "" or "." or "..");

    /// <summary>The path of a relative reference of the entry whose file is <paramref name="entryFile"/> (the folder of that file, or the source's folder for a file at the root); null when it is no inner path.</summary>
    public static string? Resolve(string entryFile, string src)
    {
        if (!IsInnerPath(src)) return null;
        var at = entryFile.LastIndexOf('/');
        var joined = at < 0 ? src : entryFile[..(at + 1)] + src;
        return IsInnerPath(joined) ? joined : null;
    }
}
