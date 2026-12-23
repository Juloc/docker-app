using Base.Core;
using RapidOcrNet;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Tokens;

namespace Base.Ocr;

/// <summary>
/// The reader behind <see cref="IOcr"/> (OCR-01). One read at a time in the process; the engine is made on the first read and kept until <see cref="OcrOptions.IdleRelease"/> passes without a read (then it is disposed and the next read makes it again); ONNX runs on one thread; every read is cancelled after
/// <see cref="OcrOptions.Timeout"/>; a file over a limit is refused before it is decoded.
/// </summary>
internal sealed class OcrReader(OcrOptions options, TimeProvider? time = null) : IOcr, IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly TimeProvider _clock = time ?? TimeProvider.System;
    private RapidOcr? _engine;
    private ITimer? _timer;
    private DateTimeOffset _lastUse;

    public Task<Result<OcrResult>> ReadAsync(string path, string mediaType, CancellationToken ct) =>
        RunAsync(path, mediaType, (pdf, token) => pdf ? ReadPdfAsync(path, token) : ReadPictureAsync(path, token), ct);

    public Task<Result<OcrPage>> ReadPageAsync(string path, string mediaType, int page, int maxPages, CancellationToken ct) =>
        RunAsync(path, mediaType, (pdf, token) => pdf ? ReadPdfPageAsync(path, page, Math.Clamp(maxPages, 1, 500), token) : ReadPicturePageAsync(path, page, token), ct);

    /// <summary>What every read shares: the refusals of the file, one read at a time, the timeout and the memory handed back. <paramref name="read"/> gets whether the file is a PDF.</summary>
    private async Task<Result<T>> RunAsync<T>(string path, string mediaType, Func<bool, CancellationToken, Task<Result<T>>> read, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var pdf = string.Equals(mediaType, "application/pdf", StringComparison.OrdinalIgnoreCase);
        if (!pdf && !(mediaType ?? "").StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return Fail("ocr_unreadable", "Only pictures and PDF files can be read.");
        FileInfo file;
        try { file = new FileInfo(path); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return Fail("ocr_unreadable", "The file is not there."); }
        if (!file.Exists) return Fail("ocr_unreadable", "The file is not there.");
        if (file.Length > options.MaxBytes) return Fail("ocr_too_large", "The file is too large.");

        await _one.WaitAsync(ct);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(options.Timeout);
            try
            {
                return await Task.Run(() => read(pdf, limit.Token), limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Fail("ocr_timeout", "Reading took too long.");
            }
        }
        finally
        {
            _lastUse = _clock.GetUtcNow();
            _one.Release();
            Memory.GiveBack();      // a picture of many megapixels leaves native memory behind; hand it back (decision of 0.4.7)
        }
    }

    // ---- a picture ----

    private async Task<Result<OcrResult>> ReadPictureAsync(string path, CancellationToken ct)
    {
        var read = await ReadPictureFileAsync(path, ct);
        return read.Ok ? new OcrResult(read.Value.Lines, "ocr", 1) : read.Error!;
    }

    private async Task<Result<OcrPage>> ReadPicturePageAsync(string path, int page, CancellationToken ct)
    {
        if (page != 1) return NoPage();
        var read = await ReadPictureFileAsync(path, ct);
        return read.Ok ? new OcrPage(read.Value.Lines, "ocr", 1, 1, read.Value.Width, read.Value.Height) : read.Error!;
    }

    private async Task<Result<PageRead>> ReadPictureFileAsync(string path, CancellationToken ct)
    {
        byte[] data;
        try { data = await File.ReadAllBytesAsync(path, ct); } catch (IOException) { return Fail("ocr_unreadable", "The file could not be read."); }
        return await RecogniseAsync(data, 1, ct);
    }

    /// <summary>What one page gave: its lines, whether a picture was recognised, and the size of the page in the units of the boxes.</summary>
    private sealed record PageRead(List<OcrLine> Lines, bool Recognised, float Width, float Height);

    private async Task<Result<PageRead>> RecogniseAsync(byte[] data, int page, CancellationToken ct)
    {
        var (lines, width, height, error) = await RecogniseLinesAsync(data, page, ct);
        return error is null ? new PageRead(lines!, true, width, height) : Fail(error, Message(error));
    }

    /// <summary>The lines of one picture and its size after scaling; <paramref name="page"/> is written into each line. An error code when the picture is refused or cannot be read.</summary>
    private async Task<(List<OcrLine>? Lines, int Width, int Height, string? Error)> RecogniseLinesAsync(byte[] data, int page, CancellationToken ct)
    {
        SKBitmap? grey;
        string? error;
        try { (grey, error) = Picture.Prepare(data, options, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return (null, 0, 0, "ocr_unreadable"); }
        if (grey is null) return (null, 0, 0, error);
        using (grey)
        {
            var engine = LoadedEngine();
            var lines = new List<OcrLine>();
            foreach (var strip in Layout.Strips(grey.Height, options.Strip, options.Overlap))
            {
                ct.ThrowIfCancellationRequested();
                using var bmp = new SKBitmap(grey.Width, strip.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
                using (var canvas = new SKCanvas(bmp))
                    canvas.DrawBitmap(grey, new SKRect(0, strip.Y0, grey.Width, strip.Y0 + strip.Height), new SKRect(0, 0, grey.Width, strip.Height));
                RapidOcrNet.OcrResult found;
                try { found = await engine.DetectAsync(bmp, RapidOcrOptions.Default, null, ct); }
                catch (Exception e) when (e is not OperationCanceledException) { return (null, 0, 0, "ocr_unreadable"); }
                foreach (var block in found.TextBlocks)
                {
                    var pts = block.BoxPoints;
                    if (pts is null || pts.Length == 0 || string.IsNullOrWhiteSpace(block.Text)) continue;
                    float x0 = pts.Min(p => (float)p.X), x1 = pts.Max(p => (float)p.X);
                    float y0 = pts.Min(p => (float)p.Y) + strip.Y0, y1 = pts.Max(p => (float)p.Y) + strip.Y0;
                    if (!strip.Keeps((y0 + y1) / 2)) continue;       // the neighbouring strip owns this line
                    var scores = block.CharScores;
                    lines.Add(new OcrLine(block.Text, x0, y0, x1, y1, scores is { Length: > 0 } ? scores.Average() : 0f, page));
                }
            }
            return (lines, grey.Width, grey.Height, null);
        }
    }

    // ---- a PDF ----

    private async Task<Result<OcrResult>> ReadPdfAsync(string path, CancellationToken ct)
    {
        var opened = OpenPdf(path, options.MaxPdfPages, ct);
        if (!opened.Ok) return opened.Error!;
        var (doc, pageCount) = opened.Value;
        using (doc)
        {
            var lines = new List<OcrLine>();
            var recognised = false;
            for (var number = 1; number <= pageCount; number++)
            {
                var page = await ReadOnePageAsync(doc, number, ct);
                if (!page.Ok) return page.Error!;
                lines.AddRange(page.Value.Lines);
                recognised |= page.Value.Recognised;
            }
            return new OcrResult(lines, Engine(recognised), pageCount);
        }
    }

    private async Task<Result<OcrPage>> ReadPdfPageAsync(string path, int number, int maxPages, CancellationToken ct)
    {
        var opened = OpenPdf(path, maxPages, ct);
        if (!opened.Ok) return opened.Error!;
        var (doc, pageCount) = opened.Value;
        using (doc)
        {
            if (number < 1 || number > pageCount) return NoPage();
            var page = await ReadOnePageAsync(doc, number, ct);
            return page.Ok ? new OcrPage(page.Value.Lines, Engine(page.Value.Recognised), number, pageCount, page.Value.Width, page.Value.Height) : page.Error!;
        }
    }

    private static string Engine(bool recognised) => recognised ? "ocr" : "pdf_text";

    /// <summary>The open document and its number of pages, or the refusal; the caller disposes the document.</summary>
    private static Result<(PdfDocument Doc, int Pages)> OpenPdf(string path, int maxPages, CancellationToken ct)
    {
        // the one count of the module (PdfPages): from the bytes before the library opens the file, then the library's own
        var counted = PdfPages.Count(path, ct, maxPages);
        if (!counted.Ok) return counted.Error!;

        PdfDocument doc;
        try { doc = PdfDocument.Open(path); }
        catch (Exception e) when (e is not OperationCanceledException) { return Fail("ocr_unreadable", "The PDF could not be opened."); }
        try { return (doc, doc.NumberOfPages); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            doc.Dispose();
            return Fail("ocr_unreadable", "The PDF could not be read.");
        }
    }

    /// <summary>One page: the text of a digital page, else what its largest picture shows, else the little text it has.</summary>
    private async Task<Result<PageRead>> ReadOnePageAsync(PdfDocument doc, int number, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        byte[]? image;
        float width, height;
        try
        {
            var page = doc.GetPage(number);
            (width, height) = ((float)page.Width, (float)page.Height);
            var letters = page.Letters.Count(l => l.Value.Length > 0 && char.IsLetterOrDigit(l.Value[0]));
            var share = 0d;
            foreach (var im in page.GetImages()) share = Math.Max(share, im.BoundingBox.Width * im.BoundingBox.Height / (page.Width * page.Height));
            image = Layout.IsDigital(letters, share, options) ? null : LargestImage(page);
            // a digital page, or a short one with no picture to recognise (a page of signatures): its own text; a page with neither gives no lines
            if (image is null)
                return new PageRead(Layout.Lines(page.GetWords().Select(w => (w.Text, (float)w.BoundingBox.Left, (float)(page.Height - w.BoundingBox.Top), (float)w.BoundingBox.Right, (float)(page.Height - w.BoundingBox.Bottom))), number).ToList(), false, width, height);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return Fail("ocr_unreadable", "The PDF could not be read."); }
        return await RecogniseAsync(image, number, ct);
    }

    /// <summary>The largest picture of a page as bytes the picture decoder reads (png, or the jpeg as it is stored), null when there is none or it cannot be had.</summary>
    private byte[]? LargestImage(Page page)
    {
        IPdfImage? best = null;
        foreach (var im in page.GetImages())
            if (best is null || (long)im.WidthInSamples * im.HeightInSamples > (long)best.WidthInSamples * best.HeightInSamples) best = im;
        if (best is null) return null;
        // the same limit as for a picture file, checked on the sample count BEFORE the library turns it into a png
        if ((long)best.WidthInSamples * best.HeightInSamples > 40_000_000) throw new InvalidDataException("image too large");
        if (best.ImageDictionary.TryGet(NameToken.Filter, out var filter) && (filter.ToString() ?? "").Contains("DCT") && best.TryGetBytesAsMemory(out var raw) && raw.Length > 0) return raw.ToArray();
        return best.TryGetPng(out var png) && png is { Length: > 0 } ? png : null;
    }

    // ---- the engine ----

    /// <summary>Whether the engine (the ONNX sessions and models) is in memory; false before the first read and after the idle release.</summary>
    internal bool EngineLoaded => _engine is not null;

    private RapidOcr LoadedEngine()
    {
        if (_engine is not null) return _engine;
        var engine = new RapidOcr();
        engine.InitModels(numThread: 1);        // the models of the package (PP-OCRv5, latin), ONNX on one thread
        _engine = engine;
        if (options.IdleRelease > TimeSpan.Zero)
        {
            var every = TimeSpan.FromTicks(Math.Max(options.IdleRelease.Ticks / 4, TimeSpan.FromMilliseconds(50).Ticks));
            _timer = _clock.CreateTimer(_ => ReleaseIfIdle(), null, every, every);
        }
        return engine;
    }

    /// <summary>
    /// Disposes the engine when no read has run for <see cref="OcrOptions.IdleRelease"/> (decision 613); the next read loads it again. It takes the same lock as a read and never waits for it: a read in flight holds the lock, so the engine is never
    /// disposed under a call, and the timer simply checks again later. True when the engine was released.
    /// </summary>
    internal bool ReleaseIfIdle()
    {
        try
        {
            if (!_one.Wait(0)) return false;
        }
        catch (ObjectDisposedException) { return false; }
        try
        {
            if (_engine is null || options.IdleRelease <= TimeSpan.Zero || _clock.GetUtcNow() - _lastUse < options.IdleRelease) return false;
            _timer?.Dispose();
            _timer = null;
            _engine.Dispose();
            _engine = null;
        }
        finally { _one.Release(); }
        Memory.GiveBack();
        return true;
    }

    private static Error Fail(string code, string message) => new(ErrorKind.Invalid, code, message);

    private static Error NoPage() => Fail("ocr_no_page", "The file has no such page.");

    private static string Message(string code) => code switch
    {
        "ocr_too_large" => "The picture is too large.",
        "ocr_too_many_pages" => "The PDF has too many pages.",
        "ocr_timeout" => "Reading took too long.",
        _ => "The file could not be read.",
    };

    public void Dispose()
    {
        _timer?.Dispose();
        _engine?.Dispose();
        _one.Dispose();
    }
}
