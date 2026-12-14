using System.Globalization;
using System.Text.RegularExpressions;
using NetVips;

namespace Base.Web.Images;

/// <summary>
/// What a picture file says about itself, read from its header without decoding a pixel (the part the photo app uses for a new file): the size as stored, the EXIF orientation, the moment it was taken (the camera's clock time and, when
/// it wrote one, the offset of that clock), where (decimal degrees, south and west negative), the camera and the lens. Every field is null when the file does not say it or says it wrongly; <see cref="Read"/> never throws.
/// It reads through the same locked-down libvips as <see cref="ImageDerivatives"/> (only the four loaders of FILE-02 unless a call names more), so a file that is not a picture of those types gives an empty result.
/// </summary>
/// <param name="Width">Pixels as stored (before the orientation is applied).</param>
/// <param name="Height">Pixels as stored.</param>
/// <param name="Orientation">The EXIF orientation 1 to 8, null when the file has none (draw it as 1).</param>
/// <param name="TakenLocal">DateTimeOriginal as the camera's wall clock (<see cref="DateTimeKind.Unspecified"/>); null when missing, blank or not a real date.</param>
/// <param name="Offset">OffsetTimeOriginal (<c>+02:00</c>), null when the camera wrote none.</param>
/// <param name="Latitude">Degrees north (positive) or south (negative), -90 to 90.</param>
/// <param name="Longitude">Degrees east (positive) or west (negative), -180 to 180.</param>
/// <param name="Make">The camera maker, trimmed.</param>
/// <param name="Model">The camera model, trimmed.</param>
/// <param name="Lens">The lens model, trimmed.</param>
public sealed record ImageFacts(int? Width, int? Height, int? Orientation, DateTime? TakenLocal, TimeSpan? Offset, double? Latitude, double? Longitude, string? Make, string? Model, string? Lens)
{
    public static readonly ImageFacts Empty = new(null, null, null, null, null, null, null, null, null, null);

    private const int MaxText = 100;

    /// <summary>The calendar day it was taken (the camera's own day), or null.</summary>
    public DateOnly? Day => TakenLocal is { } t ? DateOnly.FromDateTime(t) : null;

    /// <summary>The moment it was taken as an instant, when both the clock time and its offset are known.</summary>
    public DateTimeOffset? TakenAt => TakenLocal is { } t && Offset is { } o ? new DateTimeOffset(t, o) : null;

    /// <summary>Width and height as the picture looks upright (swapped for the orientations 5 to 8).</summary>
    public (int Width, int Height)? Upright => Width is { } w && Height is { } h ? (Orientation is >= 5 ? (h, w) : (w, h)) : null;

    /// <summary>Reads the facts of the file at <paramref name="path"/>; empty (all null) when it cannot be opened or is not a picture this part may open. Never throws.</summary>
    public static ImageFacts Read(string path, ImageOptions? options = null)
    {
        try
        {
            if (!ImageSetup.Ready(options)) return Empty;
            using var head = Image.NewFromFile(path, access: Enums.Access.Sequential, failOn: Enums.FailOn.Error);
            if (!ImageSetup.Allows(head.Get("vips-loader") as string, options)) return Empty;
            return From(head);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return Empty; }
    }

    private static ImageFacts From(Image head)
    {
        string? Field(string name) => Raw(head, name);
        var (lat, lon) = Gps(Field("exif-ifd3-GPSLatitude"), Field("exif-ifd3-GPSLatitudeRef"), Field("exif-ifd3-GPSLongitude"), Field("exif-ifd3-GPSLongitudeRef"));
        return new ImageFacts(
            head.Width > 0 ? head.Width : null,
            head.Height > 0 ? head.Height : null,
            OrientationOf(Field("exif-ifd0-Orientation")),
            TakenOf(Field("exif-ifd2-DateTimeOriginal")),
            OffsetOf(Field("exif-ifd2-OffsetTimeOriginal")),
            lat, lon,
            Text(Field("exif-ifd0-Make")), Text(Field("exif-ifd0-Model")), Text(Field("exif-ifd2-LensModel")));
    }

    // libvips gives every EXIF field as "<value> (<readable>, <type>, <n> components, <m> bytes)": the value as stored is what is left of the tail
    private static readonly Regex Tail = new(@", (?:Byte|ASCII|Short|Long|Rational|SByte|Undefined|SShort|SLong|SRational|Float|Double|IFD|UTF-8), \d+ components?, \d+ bytes?\)$", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    internal static string? Raw(Image head, string name)
    {
        try { return head.GetTypeOf(name) == 0 || head.Get(name) is not string s ? null : RawOf(s); }
        catch (VipsException) { return null; }
    }

    /// <summary>The value as stored out of a field text of libvips (<c>value (readable, type, n components, m bytes)</c>); null for a text that is not shaped so and is empty.</summary>
    internal static string? RawOf(string s)
    {
        try
        {
            var tail = Tail.Match(s);
            if (!tail.Success) return s.Trim();
            var rest = s[..tail.Index];                                       // "<value> (<readable>"
            var open = rest.IndexOf(" (", StringComparison.Ordinal);
            if (open < 0) return rest.Trim();
            // a text value comes twice ("X (X"), and may hold " (" itself: the two halves are equal
            var half = (rest.Length - 2) / 2;
            if ((rest.Length - 2) % 2 == 0 && string.CompareOrdinal(rest, 0, rest, half + 2, half) == 0) return rest[..half].Trim();
            return rest[..open].Trim();
        }
        catch (RegexMatchTimeoutException) { return null; }
    }

    internal static int? OrientationOf(string? raw) => int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var o) && o is >= 1 and <= 8 ? o : null;

    internal static DateTime? TakenOf(string? raw) =>
        raw is { Length: 19 } && DateTime.TryParseExact(raw, "yyyy':'MM':'dd HH':'mm':'ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) && t.Year >= 1900 ? t : null;

    /// <summary>"+02:00", "-05:30" or "Z" to a time span; null for anything else and for a span beyond 14 hours.</summary>
    internal static TimeSpan? OffsetOf(string? raw)
    {
        if (raw is null) return null;
        if (raw == "Z") return TimeSpan.Zero;
        var m = Regex.Match(raw, @"^([+-])(\d{2}):(\d{2})$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (!m.Success) return null;
        int h = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), min = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        if (h > 14 || min > 59) return null;
        var span = new TimeSpan(h, min, 0);
        return m.Groups[1].Value == "-" ? -span : span;
    }

    /// <summary>Latitude and longitude from the four GPS fields; both null when one is missing or wrong, and for 0 and 0, which a camera without a fix writes.</summary>
    internal static (double? Lat, double? Lon) Gps(string? lat, string? latRef, string? lon, string? lonRef)
    {
        var la = Degrees(lat, latRef, "N", "S", 90);
        var lo = Degrees(lon, lonRef, "E", "W", 180);
        return la is { } a && lo is { } b && !(a == 0 && b == 0) ? (a, b) : (null, null);
    }

    // "33/1 51/1 3600/100": degrees, minutes, seconds as fractions
    private static double? Degrees(string? value, string? reference, string positive, string negative, double limit)
    {
        if (value is null || reference is null || (reference != positive && reference != negative)) return null;
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return null;
        var total = 0.0;
        for (var i = 0; i < 3; i++)
        {
            var f = parts[i].Split('/');
            if (f.Length != 2 || !double.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || !double.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var d) || d == 0) return null;
            total += n / d / Math.Pow(60, i);
        }
        if (double.IsNaN(total) || total > limit) return null;
        return reference == negative ? -total : total;
    }

    private static string? Text(string? raw)
    {
        if (raw is null) return null;
        var clean = new string([.. raw.Where(c => !char.IsControl(c))]).Trim();
        return clean.Length == 0 ? null : clean.Length > MaxText ? clean[..MaxText] : clean;
    }
}
