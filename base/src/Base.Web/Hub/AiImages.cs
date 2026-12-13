using NetVips;
using Base.Web.Files;

namespace Base.Web;

/// <summary>One picture for the AI (AI-01): its media type (<c>image/png</c>, <c>image/jpeg</c>, <c>image/webp</c> or <c>image/gif</c>) and its bytes.</summary>
public sealed record AiImage(string MediaType, byte[] Data);

/// <summary>
/// Makes the pictures of an AI call fit (AI-01, decision 555): every picture is opened in a limited way (the loaders of FILE-02's four types only, the header is read before a pixel is decoded, a picture above
/// its limit (<see cref="PictureLimits"/>) is refused), its real type is taken from the bytes, not from what the caller said, and one that is larger than <see cref="MaxBytes"/> or has a side over <see cref="MaxSide"/> pixels is
/// shrunk while it loads (libvips shrink-on-load, so a phone photo is never held whole), turned upright by its EXIF and stripped of all metadata (no place of a photo goes to the AI). A picture that cannot be read is refused.
/// </summary>
internal static class AiImages
{
    public const int MaxCount = 4, MaxSide = 2048, FallbackSide = 1600, Quality = 85;
    public const int MaxBytes = 4 * 1024 * 1024;
    /// <summary>Raw bytes of all pictures together: base64 makes a third more, and the gateway takes 12 MiB for a whole request.</summary>
    public const int MaxTotalBytes = 8 * 1024 * 1024;

    public static readonly string[] Types = ["image/png", "image/jpeg", "image/webp", "image/gif"];

    /// <summary>The loaders of FILE-02's four types, the same as <see cref="FileThumbnails"/> allows (libvips' limits are global for the process; both set the same ones).</summary>
    private static readonly string[] Loaders = ["VipsForeignLoadPngFile", "VipsForeignLoadJpegFile", "VipsForeignLoadNsgifFile", "VipsForeignLoadWebpFile"];

    private static readonly object InitLock = new();
    private static bool _ready, _broken;

    /// <summary>The cheap check before anything is read: one to four pictures with bytes, each of a declared type of <see cref="Types"/>.</summary>
    public static bool Acceptable(IReadOnlyList<AiImage>? images) =>
        images is not null && images.Count is >= 1 and <= MaxCount && images.All(i => i is not null && i.Data is { Length: > 0 } && Array.IndexOf(Types, i.MediaType) >= 0);

    /// <summary>The pictures ready to send, or null when one cannot be read, is too large to decode or the whole is still too big. Never throws but for the caller's cancellation.</summary>
    public static async Task<IReadOnlyList<AiImage>?> PrepareAsync(IReadOnlyList<AiImage> images, CancellationToken ct)
    {
        if (!Ready()) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(FileThumbnails.Timeout);
        try
        {
            var first = await Task.Run(() => Prepare(images, forceShrink: false, timeout.Token), timeout.Token);
            if (first is not null && first.Sum(i => (long)i.Data.Length) > MaxTotalBytes)
                first = await Task.Run(() => Prepare(images, forceShrink: true, timeout.Token), timeout.Token);       // together too big: all as JPEG of a smaller side
            return first is not null && first.Sum(i => (long)i.Data.Length) <= MaxTotalBytes ? first : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is VipsException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    private static List<AiImage>? Prepare(IReadOnlyList<AiImage> images, bool forceShrink, CancellationToken ct)
    {
        var result = new List<AiImage>(images.Count);
        foreach (var image in images)
        {
            ct.ThrowIfCancellationRequested();
            var one = PrepareOne(image, forceShrink, ct);
            if (one is null) return null;
            result.Add(one);
        }
        return result;
    }

    private static AiImage? PrepareOne(AiImage image, bool forceShrink, CancellationToken ct)
    {
        // the loaders of a file only (the buffer loaders are blocked like for the thumbnails): a private temp file, removed at once
        var path = Path.Combine(Path.GetTempPath(), "ai-image-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)));
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;      // only the app may read it
            using (var f = new FileStream(path, options)) f.Write(image.Data);
            string? type;
            int width, height;
            using (var head = Image.NewFromFile(path, access: Enums.Access.Sequential, failOn: Enums.FailOn.Error))
            {
                var loader = head.Get("vips-loader") as string;
                if (!PictureLimits.Allows(head.Width, head.Height, loader)) return null;
                (width, height) = (head.Width, head.Height);
                type = TypeOf(loader);
            }
            if (type is null) return null;
            var side = forceShrink || image.Data.Length > MaxBytes ? FallbackSide : MaxSide;      // a heavy picture goes down to 1600 px, a wide one to 2048
            if (!forceShrink && image.Data.Length <= MaxBytes && width <= MaxSide && height <= MaxSide) return new AiImage(type, image.Data);   // fits: as it came, only its real type

            using var small = Image.Thumbnail(path, side, side, Enums.Size.Down, failOn: Enums.FailOn.Error);
            small.SetProgress(new Progress<int>(), ct);
            using var kept = small.CopyMemory();                      // the pipeline reads the file once, in order: held (at most 2048 px) so that a second way to save can still be tried
            using var flat = kept.HasAlpha() ? kept.Flatten(background: [255.0, 255.0, 255.0]) : kept.Copy();
            if (type == "image/png" && !forceShrink)
            {
                var png = flat.PngsaveBuffer(keep: Enums.ForeignKeep.None);
                if (png.Length <= MaxBytes) return new AiImage("image/png", png);                       // a screenshot stays sharp text
            }
            return new AiImage("image/jpeg", flat.JpegsaveBuffer(q: forceShrink ? 80 : Quality, keep: Enums.ForeignKeep.None));
        }
        finally { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static string? TypeOf(string? loader) => loader switch
    {
        { } l when l.StartsWith("pngload", StringComparison.Ordinal) => "image/png",
        { } l when l.StartsWith("jpegload", StringComparison.Ordinal) => "image/jpeg",
        { } l when l.StartsWith("webpload", StringComparison.Ordinal) => "image/webp",
        { } l when l.StartsWith("gifload", StringComparison.Ordinal) => "image/gif",
        _ => null,
    };

    /// <summary>Sets the limits of libvips once for the process (the same as <see cref="FileThumbnails"/>). False when the native library does not load.</summary>
    private static bool Ready()
    {
        lock (InitLock)
        {
            if (_ready) return true;
            if (_broken) return false;
            try
            {
                NetVips.NetVips.BlockUntrusted = true;
                Operation.Block("VipsForeignLoad", true);
                foreach (var loader in Loaders) Operation.Block(loader, false);
                NetVips.NetVips.Concurrency = 1;
                Cache.Max = 10;
                Cache.MaxMem = 64 * 1024 * 1024;
                Cache.MaxFiles = 4;
                _ready = true;
            }
            catch (Exception) { _broken = true; }
            return _ready;
        }
    }
}
