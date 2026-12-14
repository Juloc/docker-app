using SkiaSharp;

namespace Base.Ocr;

/// <summary>A picture ready for the engine: its refusal before any pixel is decoded, the decode (a jpeg decoded scaled), the EXIF turn, grey and scaled to the fixed width.</summary>
internal static class Picture
{
    /// <summary>Largest scaled picture in pixels (the same 40 megapixels as the pictures themselves): a strip of 1 pixel width would otherwise scale to billions of rows.</summary>
    private const long MaxScaledPixels = 40_000_000;

    /// <summary>Opens the header, refuses what is over the limits, decodes, turns, greys and scales. Returns the picture or an error code (<c>ocr_too_large</c>, <c>ocr_unreadable</c>).</summary>
    public static (SKBitmap? Bitmap, string? Error) Prepare(byte[] data, OcrOptions o, CancellationToken ct)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec is null) return (null, "ocr_unreadable");
        var info = codec.Info;
        var refusal = Layout.PictureRefusal(Name(codec.EncodedFormat), info.Width, info.Height);
        if (refusal is not null) return (null, refusal);
        var origin = codec.EncodedOrigin;
        var turned = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var orientedWidth = turned ? info.Height : info.Width;
        var orientedHeight = turned ? info.Width : info.Height;
        if ((long)o.Width * Math.Max(1, (long)Math.Round(orientedHeight * (double)o.Width / orientedWidth)) > MaxScaledPixels) return (null, "ocr_too_large");

        // a jpeg is decoded already scaled (down to an eighth), so a photo of 100 megapixels never exists in full
        var size = info.Size;
        if (codec.EncodedFormat == SKEncodedImageFormat.Jpeg && orientedWidth > o.Width)
        {
            var scaled = codec.GetScaledDimensions((float)o.Width / orientedWidth);
            if (scaled.Width > 0 && scaled.Height > 0 && scaled.Width <= info.Width) size = scaled;
        }
        ct.ThrowIfCancellationRequested();
        using var source = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, codec.EncodedFormat == SKEncodedImageFormat.Jpeg ? SKAlphaType.Opaque : SKAlphaType.Premul));
        var code = codec.GetPixels(source.Info, source.GetPixels());
        if (code is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return (null, "ocr_unreadable");
        ct.ThrowIfCancellationRequested();
        return (GreyScaled(source, origin, o.Width), null);
    }

    private static string Name(SKEncodedImageFormat f) => f switch
    {
        SKEncodedImageFormat.Jpeg => "jpeg",
        SKEncodedImageFormat.Png => "png",
        SKEncodedImageFormat.Gif => "gif",
        SKEncodedImageFormat.Webp => "webp",
        _ => "other",
    };

    /// <summary>Grey, turned by the EXIF origin, scaled to <paramref name="width"/> pixels, transparency on white. One pass over the pixels.</summary>
    internal static SKBitmap GreyScaled(SKBitmap src, SKEncodedOrigin origin, int width)
    {
        var turned = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        float w = turned ? src.Height : src.Width, h = turned ? src.Width : src.Height;     // the size after the turn
        var scale = width / w;
        var dst = new SKBitmap(width, Math.Max(1, (int)Math.Round(h * scale)), SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        float[] grey = [.299f, .587f, .114f, 0, 0, .299f, .587f, .114f, 0, 0, .299f, .587f, .114f, 0, 0, 0, 0, 0, 1, 0];
        using var paint = new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix(grey) };
        using var image = SKImage.FromBitmap(src);
        canvas.Scale(dst.Width / w, dst.Height / h);
        canvas.Concat(Turn(origin, src.Width, src.Height));
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        return dst;
    }

    /// <summary>The matrix that puts a picture of w x h pixels upright for its EXIF origin (the eight cases).</summary>
    internal static SKMatrix Turn(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
