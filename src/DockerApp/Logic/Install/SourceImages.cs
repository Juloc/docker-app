using System.Security.Cryptography;
using Base.Web.Images;

namespace DockerApp.Install;

/// <summary>An image of an entry of a source, kept at a fetch (decision 197): the bytes, what they are by their first bytes, and their sha256 (lowercase hex). <see cref="Kind"/> is <c>icon</c> or <c>shot</c>, <see cref="Index"/> counts from 0 within the kind.</summary>
public sealed record NewAsset(string Kind, int Index, string ContentType, byte[] Bytes, string Sha256, string? Caption);

/// <summary>What the store reads of a stored image: the bytes to answer, never the address it came from.</summary>
public sealed record StoredAsset(string ContentType, byte[] Bytes, string Sha256);

/// <summary>Which image an entry has (no bytes): what the list of the store needs to name the doors. <see cref="Index"/> counts from 0 within the kind.</summary>
public sealed record AssetInfo(Guid SourceId, string Path, string Kind, int Index, string? Caption);

/// <summary>
/// The rules of the images of an entry of a source (decision 197); pure. An image is kept only when it is at most 256 KB and its first bytes say PNG, WebP or JPEG; nothing else is kept and nothing is decoded: no GIF, no text that is named like an image.
/// An SVG icon is never kept: <see cref="SvgClean"/> writes a new one from it, that one is drawn to a WebP, and only the WebP is kept (decision 217). The notes say which one was refused and why, in fixed words (never an address with a query, never a token).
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

    private static readonly ImageOptions Drawing = new([new ImageLoader("svgload", "VipsForeignLoadSvgFile")]);

    /// <summary>
    /// <see cref="Accept"/>, and an SVG as the icon: written anew (<see cref="SvgClean"/>), drawn to a WebP by the base's libvips from a private temporary file of our own text, and kept as that WebP. A refusal is a fixed word
    /// (<c>not_an_image</c>, <c>too_large</c>, <c>too_complex</c>, <c>unavailable</c> when libvips did not load); it never throws for a bad picture.
    /// </summary>
    public static async Task<(NewAsset? Asset, string? Refusal)> AcceptAsync(string kind, int index, byte[] bytes, string? caption, CancellationToken ct)
    {
        if (kind != Icon || bytes.Length > MaxBytes || Sniff(bytes) is not null || !LooksLikeXml(bytes)) return Accept(kind, index, bytes, caption);
        var (clean, why) = SvgClean.Clean(bytes);
        if (clean is null) return (null, why);
        var file = Path.Combine(Path.GetTempPath(), "icon-" + Guid.NewGuid().ToString("N") + ".svg");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var made = new FileStream(file, options)) await made.WriteAsync(clean, ct);
            return Accept(kind, index, await ImageDerivatives.WebpAsync(file, SvgClean.Side, options: Drawing, ct: ct), caption);
        }
        catch (ImageRefusedException e) { return (null, e.Reason == ImageRefusal.Unavailable ? "unavailable" : "not_an_image"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, "unavailable"); }
        finally
        {
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool LooksLikeXml(ReadOnlySpan<byte> b)
    {
        if (b.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) b = b[3..];
        else if (b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || b.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return true;
        var i = 0;
        while (i < b.Length && b[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        return i < b.Length && b[i] == (byte)'<';
    }

    /// <summary>A path inside the folder of the source: no leading slash, no <c>..</c> or empty part, no backslash or colon (what the parser lets through, asked again where the file is read).</summary>
    public static bool IsInnerPath(string? path) =>
        !string.IsNullOrEmpty(path) && path.Length <= 500 && !path.StartsWith('/') && !path.Contains('\\') && !path.Contains(':') && !path.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) && !path.Split('/').Any(p => p is "" or "." or "..");

    /// <summary>
    /// The one file of a repository that a relative reference means when it is not beside the entry's file (decision 217): the one that ends with <c>/reference</c>; of several, the shortest path below a folder named <c>img</c>; none when that is not one.
    /// Only inner paths are looked at.
    /// </summary>
    public static string? FindBySuffix(IEnumerable<string> files, string reference)
    {
        if (!IsInnerPath(reference)) return null;
        var all = files.Where(p => IsInnerPath(p) && ("/" + p).EndsWith("/" + reference, StringComparison.Ordinal)).Take(1000).ToList();
        if (all.Count <= 1) return all.Count == 1 ? all[0] : null;
        var img = all.Where(p => p.Split('/')[..^1].Contains("img", StringComparer.Ordinal)).OrderBy(p => p.Length).ToList();
        return img.Count == 1 || img.Count > 1 && img[0].Length < img[1].Length ? img[0] : null;
    }

    /// <summary>The path of a relative reference of the entry whose file is <paramref name="entryFile"/> (the folder of that file, or the source's folder for a file at the root); null when it is no inner path.</summary>
    public static string? Resolve(string entryFile, string src)
    {
        if (!IsInnerPath(src)) return null;
        var at = entryFile.LastIndexOf('/');
        var joined = at < 0 ? src : entryFile[..(at + 1)] + src;
        return IsInnerPath(joined) ? joined : null;
    }
}
