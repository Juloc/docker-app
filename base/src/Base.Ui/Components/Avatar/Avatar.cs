using System.Globalization;

namespace Base.Ui;

public enum AvatarSize { Small, Row, Head }

/// <summary>
/// A round mark for who or what a row is about (<c>avatar()</c> of 0.x): a merchant, a person, an account. In this order it shows the picture (an address the app serves), else a symbol on the soft colour
/// of its category (<see cref="Cat"/>, 0 to 9, the <c>--cat-N</c> colours), else the first letter of the name (on the category's colour when there is one, else on the soft accent). Without
/// <see cref="Label"/> it is decoration beside the name (a screen reader skips it); with it, it is an image with that name. One list never mixes shapes (<see cref="Square"/> for all or none).
/// The server cannot know that a picture failed to load: an app that is not sure of its picture gives the symbol or the name instead.
/// </summary>
public sealed class Avatar(string name = "") : IComponent
{
    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");

    public string? Image { get; init; }
    public string? IconName { get; init; }
    public int? Cat { get; init; }
    public AvatarSize Size { get; init; } = AvatarSize.Row;
    public bool Square { get; init; }
    public string? Label { get; init; }

    /// <summary>The name for a screen reader as a text key; wins over <see cref="Label"/>.</summary>
    public string? LabelKey { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("avatar"u8);
        if (Size == AvatarSize.Row) h.Class("av-row"u8); else if (Size == AvatarSize.Head) h.Class("av-head"u8);
        if (Square) h.Class("av-square"u8);
        if (Image is not null) h.Class("av-image"u8);
        else if (Cat is { } cat) { h.Class(PartWords.Category(cat)); h.Class("cat-soft"u8); }
        if (PartWords.Has(LabelKey, Label)) { h.Set(Attr.Role, "img"); PartWords.Attribute(ref h, Attr.AriaLabel, LabelKey, Label); } else h.Set(Attr.AriaHidden, "true");
        if (Image is not null)
        {
            h.Open(Tag.Img); h.Set(Attr.Src, Image); h.Set(Attr.Alt, ""); h.Set(Loading, "lazy"); h.Set(Decoding, "async");
        }
        else if (IconName is not null) Icon.WriteSmall(ref h, IconName);
        else
        {
            var text = name.AsSpan().Trim();
            if (!text.IsEmpty) h.Text(text[..StringInfo.GetNextTextElementLength(text)]);
        }
        h.Close(Tag.Span);
    }
}
