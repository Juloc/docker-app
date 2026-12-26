using Base.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Ocr;

/// <summary>One line of text with its box (page coordinates: pixels of the scaled picture, points of a digital PDF page, y downwards) and the mean confidence of its characters (1 for a digital PDF). Page counts from 1.</summary>
public sealed record OcrLine(string Text, float X0, float Y0, float X1, float Y1, float Confidence, int Page);

/// <summary>The lines of a read. <see cref="Engine"/> is <c>pdf_text</c> when every page was digital text, <c>ocr</c> when any picture was recognised.</summary>
public sealed record OcrResult(IReadOnlyList<OcrLine> Lines, string Engine, int Pages);

/// <summary>
/// The lines of ONE page of a read (<see cref="IOcr.ReadPageAsync"/>). <see cref="Page"/> counts from 1, <see cref="Pages"/> is the number of pages of the file. <see cref="Width"/> and <see cref="Height"/> are the size of the page in the units of the line boxes, so <c>X0 / Width</c>
/// is the share of the page: points of the PDF page, or, when a picture was recognised (<see cref="Engine"/> <c>ocr</c>), the pixels of that picture after scaling to <see cref="OcrOptions.Width"/>. A scanned PDF page is read from its largest picture; when that picture does not fill
/// the page, the size is that of the picture that was read, not of the page.
/// </summary>
public sealed record OcrPage(IReadOnlyList<OcrLine> Lines, string Engine, int Page, int Pages, float Width, float Height);

/// <summary>Reads the text of a picture (png, jpeg, gif, webp) or a PDF (OCR-01). One read runs at a time in the process; an app calls this from its own worker, never inside a request.</summary>
public interface IOcr
{
    /// <summary>Errors: <c>ocr_too_large</c>, <c>ocr_too_many_pages</c>, <c>ocr_unreadable</c>, <c>ocr_timeout</c>. A cancelled <paramref name="ct"/> throws.</summary>
    Task<Result<OcrResult>> ReadAsync(string path, string mediaType, CancellationToken ct);

    /// <summary>
    /// Reads ONE page (counted from 1; a picture is page 1 of 1), with the timeout for this call alone, so a long file is read page by page and goes on after a restart. <paramref name="maxPages"/> is the caller's cap for the whole PDF, 1 to 500
    /// (<see cref="OcrOptions.MaxPdfPages"/> does not apply). A page without anything to read is Ok with no lines. Errors: those of <see cref="ReadAsync"/> and <c>ocr_no_page</c> (no such page). A cancelled <paramref name="ct"/> throws.
    /// </summary>
    Task<Result<OcrPage>> ReadPageAsync(string path, string mediaType, int page, int maxPages, CancellationToken ct);
}

/// <summary>The fixed limits and sizes of a read (OCR-01).</summary>
public sealed class OcrOptions
{
    /// <summary>Largest file read at all.</summary>
    public long MaxBytes { get; set; } = 25L * 1024 * 1024;
    /// <summary>Most pages of a PDF.</summary>
    public int MaxPdfPages { get; set; } = 10;
    /// <summary>Every read is cancelled after this.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>The engine (ONNX sessions and models, some 300 MB) is disposed when no read has run for this long, and made again by the next read. <see cref="TimeSpan.Zero"/> keeps it.</summary>
    public TimeSpan IdleRelease { get; set; } = TimeSpan.FromMinutes(2);
    /// <summary>Pictures are scaled to this width (pixels) before they are recognised.</summary>
    public int Width { get; set; } = 1200;
    /// <summary>Height of one strip handed to the engine.</summary>
    public int Strip { get; set; } = 1500;
    /// <summary>Rows two neighbouring strips share, so a line on the cut is whole in one of them.</summary>
    public int Overlap { get; set; } = 100;
    /// <summary>A PDF page is digital when it has at least this many letters or digits ...</summary>
    public int DigitalMinChars { get; set; } = 40;
    /// <summary>... and no image covers more than this share of it.</summary>
    public double DigitalMaxImageShare { get; set; } = 0.2;
}

public static class OcrServices
{
    /// <summary>Registers <see cref="IOcr"/> and <see cref="PdfRender"/> as singletons (OCR-01). An app opts in with a project reference to Base.Ocr and this call.</summary>
    public static IServiceCollection AddBaseOcr(this IServiceCollection services, Action<OcrOptions>? configure = null)
    {
        var options = new OcrOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.AddSingleton<IOcr, OcrReader>();
        services.AddSingleton<PdfRender>();
        return services;
    }
}
