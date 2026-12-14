namespace Base.Ocr;

/// <summary>One strip of the scaled picture: where it starts, how tall it is, and the band of line centres it answers for (so a line in the overlap is taken from one strip only).</summary>
internal readonly record struct StripSpec(int Y0, int Height, float KeepFrom, float KeepTo)
{
    /// <summary>A line whose centre is in [KeepFrom, KeepTo) belongs to this strip.</summary>
    public bool Keeps(float centreY) => centreY >= KeepFrom && centreY < KeepTo;
}

/// <summary>Pure geometry of the picture path (OCR-01): the strips and the removal of duplicates in their overlap.</summary>
internal static class Layout
{
    /// <summary>Cuts a picture of <paramref name="height"/> rows into strips of at most <paramref name="strip"/> rows that overlap by <paramref name="overlap"/>. Each strip keeps the lines whose centre
    /// lies up to the middle of the overlap with its neighbours, so every line is kept by exactly one strip.</summary>
    public static IReadOnlyList<StripSpec> Strips(int height, int strip, int overlap)
    {
        if (height <= 0) return [];
        if (strip < 1) strip = 1;
        overlap = Math.Clamp(overlap, 0, strip - 1);
        if (height <= strip) return [new StripSpec(0, height, float.MinValue, float.MaxValue)];
        var starts = new List<(int Y0, int H)>();
        for (var y = 0; ; y += strip - overlap)
        {
            var h = Math.Min(strip, height - y);
            starts.Add((y, h));
            if (y + h >= height) break;
        }
        var list = new List<StripSpec>(starts.Count);
        for (var k = 0; k < starts.Count; k++)
        {
            var from = k == 0 ? float.MinValue : starts[k].Y0 + overlap / 2f;
            var to = k == starts.Count - 1 ? float.MaxValue : starts[k + 1].Y0 + overlap / 2f;
            list.Add(new StripSpec(starts[k].Y0, starts[k].H, from, to));
        }
        return list;
    }

    /// <summary>Groups the words of a digital PDF page into lines: words whose vertical centres are within half a word height of the line's go together, left to right; lines run top to bottom.</summary>
    public static List<OcrLine> Lines(IEnumerable<(string Text, float X0, float Y0, float X1, float Y1)> words, int page)
    {
        var lines = new List<List<(string Text, float X0, float Y0, float X1, float Y1)>>();
        foreach (var w in words.Where(w => !string.IsNullOrWhiteSpace(w.Text)).OrderBy(w => (w.Y0 + w.Y1) / 2))
        {
            var cy = (w.Y0 + w.Y1) / 2;
            var home = lines.FirstOrDefault(l => Math.Abs(cy - l.Average(x => (x.Y0 + x.Y1) / 2)) <= Math.Max(1f, (w.Y1 - w.Y0) / 2));
            if (home is null) lines.Add([w]); else home.Add(w);
        }
        return lines.Select(l =>
        {
            var ordered = l.OrderBy(w => w.X0).ToList();
            return new OcrLine(string.Join(' ', ordered.Select(w => w.Text)), ordered.Min(w => w.X0), ordered.Min(w => w.Y0), ordered.Max(w => w.X1), ordered.Max(w => w.Y1), 1f, page);
        }).OrderBy(l => (l.Y0 + l.Y1) / 2).ToList();
    }

    /// <summary>The digital decision of a PDF page (OCR-01): enough letters and digits, and no picture over a share of the page.</summary>
    public static bool IsDigital(int letters, double maxImageShare, OcrOptions o) => letters >= o.DigitalMinChars && maxImageShare <= o.DigitalMaxImageShare;

    /// <summary>The refusals before a picture is decoded (FILE-06's limits): a jpeg up to 200 megapixels (it is decoded scaled), png, gif and webp up to 40; any other format is unreadable. Null means fine.</summary>
    public static string? PictureRefusal(string format, long width, long height)
    {
        if (width <= 0 || height <= 0) return "ocr_unreadable";
        var limit = format switch { "jpeg" => 200_000_000L, "png" or "gif" or "webp" => 40_000_000L, _ => 0L };
        if (limit == 0) return "ocr_unreadable";
        return width * height > limit ? "ocr_too_large" : null;
    }
}
