using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DockerApp.Install;

/// <summary>
/// Writes a NEW SVG from a foreign one (decision 217); pure. The foreign file is read as XML (no DTD, no resolver, bounded size, depth and element count) and never stored or served: only elements and attributes of a short allowlist are taken, every value by its
/// pattern, a <c>url(#id)</c> only to an id of the same file, ids with a prefix, and no text at all. What is not on the list is left out; an element that is not on it goes with everything in it. The new file is only ever drawn (<see cref="SourceImages.AcceptAsync"/>), never
/// served; it is <see cref="Side"/> pixels on its longer side.
/// </summary>
public static partial class SvgClean
{
    public const int MaxBytes = SourceImages.MaxBytes, MaxDepth = 32, MaxElements = 2000, Side = 256;
    private const int MaxValue = 500, MaxPath = 65536;
    private const string Prefix = "i-";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    private const string Number = @"[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]{1,3})?";

    [GeneratedRegex("^" + Number + @"(?:%|px|pt|em|ex|in|cm|mm|pc)?\z", RegexOptions.NonBacktracking)] private static partial Regex LengthPattern();
    [GeneratedRegex("^" + Number + @"%?(?:[\s,]+" + Number + @"%?)*\z", RegexOptions.NonBacktracking)] private static partial Regex NumbersPattern();
    [GeneratedRegex(@"^(?:#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})|[a-zA-Z]{3,24}|(?:rgb|rgba|hsl|hsla)\([0-9.,%\s/+deg-]{1,80}\))\z", RegexOptions.NonBacktracking)] private static partial Regex ColorPattern();
    [GeneratedRegex(@"^[MmZzLlHhVvCcSsQqTtAa0-9eE.,+\-\s]+\z", RegexOptions.NonBacktracking)] private static partial Regex PathPattern();
    [GeneratedRegex(@"^(?:[\s,]*(?:matrix|translate|scale|rotate|skewX|skewY)\s*\([\s,]*(?:" + Number + @"[\s,]*){1,6}\))+[\s,]*\z", RegexOptions.NonBacktracking)] private static partial Regex TransformPattern();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]{0,63}\z")] private static partial Regex IdPattern();
    [GeneratedRegex(@"^url\(\s*(?:#([A-Za-z_][A-Za-z0-9_.-]{0,63})|""#([A-Za-z_][A-Za-z0-9_.-]{0,63})""|'#([A-Za-z_][A-Za-z0-9_.-]{0,63})')\s*\)\z")] private static partial Regex UrlPattern();

    private static readonly HashSet<string> Elements = new(StringComparer.Ordinal)
        { "svg", "g", "defs", "title", "rect", "circle", "ellipse", "line", "polyline", "polygon", "path", "linearGradient", "radialGradient", "stop", "filter", "feDropShadow", "feGaussianBlur" };

    /// <summary>The attributes that are also presentation properties: a <c>style</c> attribute is split into these and nothing else.</summary>
    private static readonly HashSet<string> Presentation = new(StringComparer.Ordinal)
        { "fill", "stroke", "color", "stop-color", "stop-opacity", "flood-color", "flood-opacity", "opacity", "fill-opacity", "stroke-opacity", "stroke-width", "stroke-miterlimit", "stroke-dashoffset", "stroke-dasharray", "stroke-linecap", "stroke-linejoin", "fill-rule", "color-interpolation-filters", "filter" };

    private static readonly Dictionary<string, Func<string, bool>> Values = Rules();

    private static Dictionary<string, Func<string, bool>> Rules()
    {
        var r = new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal);
        void Add(Func<string, bool> rule, params string[] names) { foreach (var n in names) r[n] = rule; }
        Func<string, bool> Words(params string[] w) => v => w.Contains(v, StringComparer.Ordinal);
        bool Color(string v) => ColorPattern().IsMatch(v);
        Add(v => LengthPattern().IsMatch(v), "x", "y", "x1", "y1", "x2", "y2", "cx", "cy", "r", "rx", "ry", "fx", "fy", "fr", "width", "height", "offset", "stroke-width", "stroke-miterlimit", "stroke-dashoffset", "dx", "dy",
            "opacity", "fill-opacity", "stroke-opacity", "stop-opacity", "flood-opacity", "pathLength");
        Add(v => NumbersPattern().IsMatch(v), "viewBox", "points", "stdDeviation");
        Add(v => v == "none" || NumbersPattern().IsMatch(v), "stroke-dasharray");
        Add(v => v is "none" or "currentColor" or "transparent" || Color(v) || UrlPattern().IsMatch(v), "fill", "stroke");
        Add(v => v is "currentColor" or "transparent" || Color(v), "stop-color", "flood-color", "color");
        Add(v => v == "none" || UrlPattern().IsMatch(v), "filter");
        Add(v => TransformPattern().IsMatch(v), "transform", "gradientTransform");
        Add(Words("nonzero", "evenodd", "inherit"), "fill-rule");
        Add(Words("butt", "round", "square", "inherit"), "stroke-linecap");
        Add(Words("miter", "round", "bevel", "inherit"), "stroke-linejoin");
        Add(Words("userSpaceOnUse", "objectBoundingBox"), "gradientUnits", "filterUnits", "primitiveUnits");
        Add(Words("pad", "reflect", "repeat"), "spreadMethod");
        Add(Words("auto", "sRGB", "linearRGB"), "color-interpolation-filters");
        Add(v => Regex.IsMatch(v, @"^(?:none|x(?:Min|Mid|Max)Y(?:Min|Mid|Max))(?: (?:meet|slice))?\z", RegexOptions.NonBacktracking), "preserveAspectRatio");
        r["d"] = v => PathPattern().IsMatch(v);
        r["id"] = r["result"] = r["in"] = v => IdPattern().IsMatch(v);
        return r;
    }

    /// <summary>The new SVG (UTF-8), or the fixed word of why there is none: <c>not_an_image</c>, <c>too_large</c>, <c>too_complex</c>.</summary>
    public static (byte[]? Bytes, string? Refusal) Clean(byte[] file)
    {
        if (file.Length > MaxBytes) return (null, "too_large");
        XElement? root = null;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes, IgnoreComments = true, IgnoreProcessingInstructions = true, IgnoreWhitespace = true };
            using var reader = XmlReader.Create(new MemoryStream(file), settings);
            var open = new Stack<XElement?>();          // null: inside a dropped element
            var count = 0;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement) { open.Pop(); continue; }
                if (reader.NodeType != XmlNodeType.Element) continue;          // text, CDATA, entities: nothing of it is taken
                if (++count > MaxElements || open.Count >= MaxDepth) return (null, "too_complex");
                var mine = reader.NamespaceURI.Length == 0 || reader.NamespaceURI == Svg.NamespaceName;
                XElement? made = null;
                if (open.Count == 0)
                {
                    if (!mine || reader.LocalName != "svg") return (null, "not_an_image");
                    made = root = Element(reader);
                }
                else if (open.Peek() is { } parent && mine && Elements.Contains(reader.LocalName)) parent.Add(made = Element(reader));
                if (!reader.IsEmptyElement) open.Push(made);
            }
        }
        catch (Exception e) when (e is XmlException or ArgumentException or NotSupportedException) { return (null, "not_an_image"); }
        if (root is null) return (null, "not_an_image");

        if (!Size(root)) return (null, "not_an_image");
        References(root);
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { OmitXmlDeclaration = true, Encoding = new System.Text.UTF8Encoding(false) })) root.Save(writer);
        return output.Length > MaxBytes ? (null, "too_large") : (output.ToArray(), null);
    }

    /// <summary>
    /// Width and height of <see cref="Side"/> on the longer side (the picture is drawn at that size and never enlarged afterwards). The viewBox stays, or is made from width and height; false when the file says no usable size.
    /// </summary>
    private static bool Size(XElement root)
    {
        static double? Of(string? text) => text is not null && double.TryParse(text.EndsWith("px", StringComparison.Ordinal) ? text[..^2] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && n > 0 ? n : null;
        double width, height;
        if ((string?)root.Attribute("viewBox") is { } box)
        {
            var parts = box.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4 || Of(parts[2]) is not { } w || Of(parts[3]) is not { } h) return false;
            (width, height) = (w, h);
        }
        else
        {
            if (Of((string?)root.Attribute("width")) is not { } w || Of((string?)root.Attribute("height")) is not { } h) return false;
            (width, height) = (w, h);
            root.SetAttributeValue("viewBox", string.Create(CultureInfo.InvariantCulture, $"0 0 {w} {h}"));
        }
        int Short(double ratio) => Math.Clamp((int)Math.Round(Side * ratio), 1, Side);
        root.SetAttributeValue("width", width >= height ? Side : Short(width / height));
        root.SetAttributeValue("height", height >= width ? Side : Short(height / width));
        return true;
    }

    /// <summary>The element with its allowed attributes; a <c>style</c> wins over an attribute of the same name, as in a browser.</summary>
    private static XElement Element(XmlReader reader)
    {
        var made = new XElement(Svg + reader.LocalName);
        var style = "";
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.MoveToNextAttribute())
        {
            if (reader.NamespaceURI.Length != 0) continue;              // xmlns, xlink:href, xml:base and the like
            if (reader.LocalName == "style") style = reader.Value;
            else Take(found, reader.LocalName, reader.Value);
        }
        reader.MoveToElement();
        foreach (var part in style.Split(';'))
        {
            var at = part.IndexOf(':');
            if (at > 0 && Presentation.Contains(part[..at].Trim())) Take(found, part[..at].Trim(), part[(at + 1)..]);
        }
        foreach (var (name, value) in found) made.SetAttributeValue(name, value);
        return made;
    }

    private static void Take(Dictionary<string, string> found, string name, string value)
    {
        var v = value.Trim();
        if (v.Length == 0 || v.Length > (name is "d" or "points" ? MaxPath : MaxValue) || !Values.TryGetValue(name, out var rule) || !rule(v)) return;
        found[name] = v;
    }

    /// <summary>Gives the ids their prefix and keeps a <c>url(#id)</c> only when the file has that id.</summary>
    private static void References(XElement root)
    {
        var all = root.DescendantsAndSelf().ToList();
        var ids = all.Select(e => (string?)e.Attribute("id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var a in all.SelectMany(e => e.Attributes()).Where(a => !a.IsNamespaceDeclaration).ToList())
        {
            if (a.Name.LocalName is "id" or "result") a.Value = Prefix + a.Value;
            else if (a.Name.LocalName == "in" && a.Value is not ("SourceGraphic" or "SourceAlpha")) a.Value = Prefix + a.Value;
            else if (a.Value.StartsWith("url(", StringComparison.Ordinal))
            {
                var m = UrlPattern().Match(a.Value);
                var target = m.Groups.Values.Skip(1).FirstOrDefault(g => g.Success)?.Value;
                if (target is not null && ids.Contains(target)) a.Value = "url(#" + Prefix + target + ")"; else a.Remove();
            }
        }
    }
}
