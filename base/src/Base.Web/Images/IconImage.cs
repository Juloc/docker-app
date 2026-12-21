using Base.Web.Files;
using NetVips;

namespace Base.Web.Images;

/// <summary>The picture a host stores and serves for an app icon: <see cref="Bytes"/> (a WebP of <see cref="IconImage.Side"/> by the same) and its <see cref="ContentType"/>.</summary>
public sealed record IconPicture(byte[] Bytes, string ContentType);

/// <summary>
/// The one way a picture becomes an app's icon (KIT-04, decision 824): the host passes the bytes it received (at most <see cref="MaxBytes"/>), libvips decodes them with the loaders of FILE-02 only (PNG, JPEG, GIF's first frame, WebP;
/// SVG, PDF and everything else are refused, never passed through) and the result is a NEW square WebP of at most <see cref="Side"/> pixels (never enlarged: a 20 px favicon stays 20 px), cropped to the centre (cover), with no metadata. The host stores these bytes and serves them from its own
/// origin with <c>X-Content-Type-Options: nosniff</c>, and gives the path to <c>AppEntry.ImageHref</c> or <c>AppLead.Image</c>. Nothing of the original (its format, its text, its profile) reaches a browser. A fault is an
/// <see cref="ImageRefusedException"/>. The buffer loaders of libvips stay blocked (ImageSetup): the bytes pass through a private temporary file, deleted at once.
/// </summary>
public static class IconImage
{
    /// <summary>The most pixels of a side of the square picture.</summary>
    public const int Side = 128;

    /// <summary>The most bytes taken in (1 MB).</summary>
    public const int MaxBytes = 1_000_000;

    public const string WebpType = "image/webp";

    /// <exception cref="ImageRefusedException">Too large (<see cref="ImageRefusal.TooLarge"/>), not a picture of the four types (<see cref="ImageRefusal.Unreadable"/>, an SVG too) or too slow.</exception>
    public static async Task<IconPicture> MakeAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        if (bytes.Length > MaxBytes) throw new ImageRefusedException(ImageRefusal.TooLarge, "The picture is larger than 1 MB.");
        if (bytes.Length < 8 || LooksLikeMarkup(bytes.Span)) throw new ImageRefusedException(ImageRefusal.Unreadable, "This is not a picture of an allowed type.");
        if (!ImageSetup.Ready()) throw new ImageRefusedException(ImageRefusal.Unavailable, "libvips did not load.", ImageSetup.Failure);
        var path = Path.Combine(Path.GetTempPath(), "icon-" + Guid.NewGuid().ToString("N"));
        var data = bytes.ToArray();
        try
        {
            // the file is written inside the gate, so a failed or cancelled write is cleaned up below too
            return new IconPicture(await ImageDerivatives.GatedAsync(token => { File.WriteAllBytes(path, data); return Render(path, token); }, ct), WebpType);
        }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }

    /// <summary>Text that starts like SVG, XML or HTML: never passed to a decoder, whatever the loaders would make of it.</summary>
    private static bool LooksLikeMarkup(ReadOnlySpan<byte> b)
    {
        var i = 0;
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) i = 3;
        while (i < b.Length && b[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        return i < b.Length && b[i] == (byte)'<';
    }

    private static byte[] Render(string path, CancellationToken ct)
    {
        try
        {
            int width, height;
            string? loader;
            using (var head = Image.NewFromFile(path, access: Enums.Access.Sequential, failOn: Enums.FailOn.Error))
                (width, height, loader) = (head.Width, head.Height, head.Get("vips-loader") as string);
            if (!ImageSetup.Allows(loader, null)) throw new ImageRefusedException(ImageRefusal.NotAllowed, "This kind of picture is not allowed.");
            if (!PictureLimits.Allows(width, height, loader)) throw new ImageRefusedException(ImageRefusal.TooLarge, "The picture is larger than the limit.");
            ct.ThrowIfCancellationRequested();
            var side = Math.Min(Side, Math.Min(width, height));      // a small picture is cropped square but never enlarged
            using var square = Image.Thumbnail(path, side, side, Enums.Size.Down, crop: Enums.Interesting.Centre, failOn: Enums.FailOn.Error);
            square.SetProgress(new Progress<int>(), ct);
            return square.WebpsaveBuffer(q: 85, keep: Enums.ForeignKeep.None);
        }
        catch (VipsException e) when (!ct.IsCancellationRequested) { throw new ImageRefusedException(ImageRefusal.Unreadable, "The picture could not be read.", e); }
    }
}
