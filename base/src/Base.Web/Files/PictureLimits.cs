namespace Base.Web.Files;

/// <summary>
/// The one place for the pixel limits of a picture that is decoded (FILE-06, decision 558), used by <see cref="FileThumbnails"/> and by the pictures of an AI call (AI-01): the header is read first and a picture above its limit is refused before one pixel is decoded.
/// A JPEG may have 200 megapixels because libvips shrinks it while it loads (a phone photograph is never held whole); a png, gif or webp has no such shortcut and stays at 40 megapixels.
/// </summary>
internal static class PictureLimits
{
    /// <summary>40 megapixels: a 8000 x 5000 photograph is in, a forged header of 60000 x 60000 is out. Larger would need more memory than a thumbnail is worth.</summary>
    public const long MaxPixels = 40_000_000;

    /// <summary>200 megapixels for a JPEG, which is decoded with shrink-on-load (a thumbnail of a file of it needs a fraction of the pixels).</summary>
    public const long MaxJpegPixels = 200_000_000;

    /// <summary>The limit for the loader libvips used (its <c>vips-loader</c> field, <c>jpegload</c> for a JPEG); an unknown loader gets the small one.</summary>
    public static long MaxFor(string? loader) => loader is not null && loader.StartsWith("jpegload", StringComparison.Ordinal) ? MaxJpegPixels : MaxPixels;

    /// <summary>Whether a picture of this size, opened by this loader, may be decoded.</summary>
    public static bool Allows(int width, int height, string? loader) => width > 0 && height > 0 && (long)width * height <= MaxFor(loader);
}
