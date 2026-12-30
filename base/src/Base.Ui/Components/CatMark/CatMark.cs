using System.Globalization;

namespace Base.Ui;

/// <summary>The size of a <see cref="CatMark"/>: 18, 22 (the default), 28 or 34 px.</summary>
public enum CatMarkSize { Default, Small, Medium, Large }

/// <summary>The mark of a category or a place (an area, a folder of a person): its symbol on a small tile, tinted by its colour (0 to 9, the category colours; null: grey). The same everywhere the category is named; decoration, the name stands beside it.</summary>
public sealed class CatMark(string? icon, int? color = null) : IComponent
{
    public CatMarkSize Size { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/CatMark.css");
        h.Open(Tag.Span); h.Class("cat-mark"u8); h.Class("tint"u8);
        if (Size == CatMarkSize.Small) h.Class("small-mark"u8); else if (Size == CatMarkSize.Medium) h.Class("medium"u8); else if (Size == CatMarkSize.Large) h.Class("large"u8);
        if (color is { } c and >= 0 and <= 9) h.Class("cat-" + c.ToString(CultureInfo.InvariantCulture));
        h.Set(Attr.AriaHidden, "true");
        Icon.WriteSmall(ref h, string.IsNullOrEmpty(icon) ? "home" : icon);
        h.Close(Tag.Span);
    }
}
