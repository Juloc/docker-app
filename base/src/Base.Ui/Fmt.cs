namespace Base.Ui;

/// <summary>
/// The formats of <see cref="Format"/> as strings in the language of the request, for the places that take a text value (<c>h.T(textKey, "n", value)</c>, a cell, an attribute) where the writers of <see cref="FormatWriters"/>
/// (<c>h.Num</c>, <c>h.Bytes</c>, ...) write into the page. The same functions, so a string equals what the writer writes.
/// </summary>
public static class Fmt
{
    private static string Of(ref Html h, Func<Span<char>, FormatSpec, int> f)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..f(b, h.Texts.Format)]);
    }

    /// <summary>A number with the grouping and the decimal mark of the language and a fixed number of decimals.</summary>
    public static string Number(ref Html h, double value, int decimals) => Of(ref h, (b, s) => Format.Number(b, value, decimals, s));

    /// <summary>A fraction as a percentage: <c>0.125</c> with one decimal is <c>12.5%</c> (German <c>12,5 %</c>).</summary>
    public static string Percent(ref Html h, double fraction, int decimals = 0) => Of(ref h, (b, s) => Format.Percent(b, fraction, decimals, s));

    /// <summary>A size in bytes: <c>12 MB</c>.</summary>
    public static string Bytes(ref Html h, long value) => Of(ref h, (b, s) => Format.Bytes(b, value, s));

    /// <summary>A rate of bytes per second: <c>12 MB/s</c>.</summary>
    public static string Rate(ref Html h, double bytesPerSecond) => Of(ref h, (b, s) => Format.Rate(b, bytesPerSecond, s));

    /// <summary>A time span in its largest whole unit: <c>41 d</c>, <c>2 h</c>, <c>5 min</c>.</summary>
    public static string Duration(ref Html h, TimeSpan span) => Of(ref h, (b, s) => Format.Duration(b, span, s));

    /// <summary>A short number: <c>1.2K</c>, <c>12K</c>, <c>3.4M</c>.</summary>
    public static string Compact(ref Html h, double value) => Of(ref h, (b, s) => Format.Compact(b, value, s));
}
