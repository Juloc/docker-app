using Base.Core;
using PDFtoImage;
using SkiaSharp;

namespace Base.Ocr;

/// <summary>
/// Draws one page of a PDF as a small picture (OCR-01), for a preview in an app. It stands behind the same limits as the reading: the pages are counted from the bytes BEFORE PDFium opens the file (<see cref="PdfPages"/>, at most <see cref="MaxPages"/>), one render at a
/// time in the process, a page taller than four times its width is drawn narrower (the box width x 4 width is the cap before a pixel is allocated), the width is clamped to 64..1600 pixels, every render is cancelled after <see cref="Timeout"/>. A password PDF or a broken file is <c>ocr_unreadable</c>, never an exception.
/// </summary>
public sealed class PdfRender
{
    public const int MinWidth = 64, MaxWidth = 1600, MaxPages = 100;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private const int MaxFileBytes = 25 * 1024 * 1024;
    private static readonly SemaphoreSlim One = new(1, 1);

    /// <summary>
    /// A WebP (quality 80) of page <paramref name="pageIndex"/> (from 0), <paramref name="width"/> pixels wide (clamped), on white. Errors: <c>ocr_no_such_page</c>, <c>ocr_unreadable</c>, <c>ocr_too_many_pages</c>, <c>ocr_timeout</c>.
    /// A cancelled <paramref name="ct"/> throws.
    /// </summary>
    public async Task<Result<byte[]>> RenderPageAsync(string path, int pageIndex, int width, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        width = Math.Clamp(width, MinWidth, MaxWidth);
        await One.WaitAsync(ct).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        // the gate is given back only when PDFium has really stopped: a render that runs past the timeout keeps the gate, so never two run at once
        var render = Task.Run(() => Render(path, pageIndex, width, limit.Token), CancellationToken.None);
        _ = render.ContinueWith(_ => One.Release(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        try { return await render.WaitAsync(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Fail("ocr_timeout", "The page took too long to draw."); }
    }

    private static Result<byte[]> Render(string path, int pageIndex, int width, CancellationToken ct)
    {
        try
        {
            if (pageIndex < 0) return Fail("ocr_no_such_page", "The PDF has no such page.");
            byte[] bytes;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxFileBytes) return Fail("ocr_unreadable", "The file could not be read.");
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return Fail("ocr_unreadable", "The file could not be read."); }
            var pages = PdfPages.Count(new MemoryStream(bytes), ct, MaxPages);      // before PDFium sees the file
            if (!pages.Ok) return pages.Error!;
            if (pageIndex >= pages.Value) return Fail("ocr_no_such_page", "The PDF has no such page.");
            ct.ThrowIfCancellationRequested();

            // PDFium draws the page into a box of width x (4 x width), keeping its aspect: a very tall page is drawn narrower, never as a strip of millions of rows (the box is the cap, before a pixel is allocated)
#pragma warning disable CA1416 // PDFtoImage lists Linux, Windows, macOS, Android, iOS; the module runs on a server, never in a browser
            var size = Conversion.GetPageSizes(bytes, null)[pageIndex];
            var tall = size.Width <= 0 || size.Height > size.Width * 4;
            var options = tall
                ? new RenderOptions(Height: width * 4, WithAspectRatio: true, BackgroundColor: SKColors.White)
                : new RenderOptions(Width: width, WithAspectRatio: true, BackgroundColor: SKColors.White);
            using var whole = Conversion.ToImage(bytes, pageIndex, options: options);
#pragma warning restore CA1416
            ct.ThrowIfCancellationRequested();
            if (whole.Width > width || whole.Height > width * 4) return Fail("ocr_unreadable", "The page could not be drawn.");     // the library did not keep the box
            using var data = whole.Encode(SKEncodedImageFormat.Webp, 80) ?? whole.Encode(SKEncodedImageFormat.Jpeg, 80);
            return data is null ? Fail("ocr_unreadable", "The page could not be drawn.") : data.ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return Fail("ocr_unreadable", "The PDF could not be drawn."); }     // a password, a broken file, a library that cannot follow it
    }

    private static Result<byte[]> Fail(string code, string message) => new Error(ErrorKind.Invalid, code, message);
}
