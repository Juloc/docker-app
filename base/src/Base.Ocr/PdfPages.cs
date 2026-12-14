using System.IO.Compression;
using Base.Core;
using UglyToad.PdfPig;

namespace Base.Ocr;

/// <summary>
/// How many pages a PDF has (decision 616), the one count of the module: <see cref="IOcr"/> asks it before it reads, and an app that only wants the number (to refuse a long file at the upload) asks it too. First the pages are counted from the bytes BEFORE a
/// PDF library opens the file (OCR-01): the objects <c>/Type /Page</c> (not <c>/Pages</c>) over the whole file; a file whose page objects sit inside
/// compressed object streams is inflated stream by stream, with a cap on what one stream and all together may grow to. A lying <c>/Count</c> or a broken cross-reference table changes nothing, because neither is read.
/// Ported from the receipts app, which kept a hostile file out of its store with it. Only then PdfPig opens the file and says its own count; the answer is the larger of the two, so neither a lying <c>/Count</c> nor a page tree the library cannot follow makes a file look shorter.
/// </summary>
public static class PdfPages
{
    private const int Chunk = 1024 * 1024, Carry = 64;
    private const long InflateEach = 16L * 1024 * 1024, InflateAll = 64L * 1024 * 1024;

    /// <summary>
    /// The number of pages of the PDF at <paramref name="path"/>. Errors, the codes of <see cref="IOcr"/>: <c>ocr_unreadable</c> (no such file, no page this reader finds, a file PdfPig cannot open, one that asks for a password) and
    /// <c>ocr_too_many_pages</c> (more than <paramref name="maxPages"/>, found from the bytes before the library opens it). A cancelled <paramref name="ct"/> throws.
    /// </summary>
    public static Result<int> Count(string path, CancellationToken ct, int maxPages = int.MaxValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Count(stream, ct, maxPages);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return Fail("ocr_unreadable", "The file could not be read."); }
    }

    /// <summary>The same for a PDF in a stream that can seek; it is read from its start.</summary>
    public static Result<int> Count(Stream pdf, CancellationToken ct, int maxPages = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (!pdf.CanSeek) throw new ArgumentException("The stream must be able to seek.", nameof(pdf));
        pdf.Position = 0;
        // the pages are counted from the bytes BEFORE a PDF library opens the file (a lying /Count or a broken table must not decide)
        if (CountObjects(pdf, ct) is not { } counted) return Fail("ocr_unreadable", "The PDF has no pages this reader finds.");
        if (counted > maxPages) return Fail("ocr_too_many_pages", "The PDF has too many pages.");
        int pages;
        try
        {
            pdf.Position = 0;
            using var doc = PdfDocument.Open(pdf);          // a file that asks for a password, or one the library cannot follow, is refused here
            pages = doc.NumberOfPages;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return Fail("ocr_unreadable", "The PDF could not be opened."); }
        pages = Math.Max(pages, counted);
        return pages > maxPages ? Fail("ocr_too_many_pages", "The PDF has too many pages.") : pages;
    }

    private static Result<int> Fail(string code, string message) => new Error(ErrorKind.Invalid, code, message);

    /// <summary>The number of page objects found in the bytes, or null when the stream holds no page this reader finds.</summary>
    internal static int? CountObjects(Stream pdf, CancellationToken ct)
    {
        var plain = CountPlain(pdf, ct);
        if (plain > 0) return plain;
        pdf.Position = 0;
        var inflated = CountInStreams(pdf, ct);
        return inflated > 0 ? inflated : null;
    }

    /// <summary>Counts <c>/Type</c>, white space, <c>/Page</c> and a byte that is not <c>s</c>, in one pass over the stream.</summary>
    internal static int CountPlain(Stream s, CancellationToken ct)
    {
        var count = 0;
        var buffer = new byte[Chunk + Carry];
        var kept = 0;
        int read;
        while ((read = s.Read(buffer, kept, Chunk)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            var span = buffer.AsSpan(0, kept + read);
            var atEnd = read < Chunk;
            count += CountIn(span, atEnd, out var consumed);
            kept = span.Length - consumed;
            if (kept > 0) span[consumed..].CopyTo(buffer);
        }
        return count;
    }

    private static int CountIn(ReadOnlySpan<byte> span, bool atEnd, out int consumed)
    {
        var count = 0;
        var from = 0;
        var limit = atEnd ? span.Length : span.Length - Carry;
        while (from < limit)
        {
            var at = span[from..].IndexOf("/Type"u8);
            if (at < 0 || from + at >= limit) { consumed = limit; return count; }
            var i = from + at + 5;
            while (i < span.Length && span[i] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t') i++;
            if (i + 5 <= span.Length && span.Slice(i, 5).SequenceEqual("/Page"u8) && (i + 5 == span.Length || span[i + 5] != (byte)'s')) count++;
            from += at + 5;
        }
        consumed = Math.Max(limit, 0);
        return count;
    }

    private static int CountInStreams(Stream pdf, CancellationToken ct)
    {
        using var all = new MemoryStream();
        pdf.CopyTo(all);
        var bytes = all.GetBuffer().AsSpan(0, (int)all.Length);
        var count = 0;
        long total = 0;
        var from = 0;
        while (from < bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            var at = bytes[from..].IndexOf("stream"u8);
            if (at < 0) break;
            var start = from + at + 6;
            if (start < bytes.Length && bytes[start] == (byte)'\r') start++;
            if (start < bytes.Length && bytes[start] == (byte)'\n') start++;
            var end = bytes[start..].IndexOf("endstream"u8);
            if (end < 0) break;
            from = start + end + 9;
            if (end < 8) continue;
            try
            {
                using var input = new MemoryStream(bytes.Slice(start, end).ToArray());
                using var z = new ZLibStream(input, CompressionMode.Decompress);
                using var inflated = new MemoryStream();
                var buf = new byte[81920];
                int n;
                while ((n = z.Read(buf)) > 0)
                {
                    inflated.Write(buf, 0, n);
                    total += n;
                    if (inflated.Length > InflateEach || total > InflateAll) return count;
                    ct.ThrowIfCancellationRequested();
                }
                inflated.Position = 0;
                count += CountPlain(inflated, ct);
            }
            catch (InvalidDataException) { /* a stream that is no zlib data: an image, a font; not ours */ }
        }
        return count;
    }
}
