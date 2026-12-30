using System.Globalization;

namespace Base.Ui;

/// <summary>
/// <c>Small</c>, <c>Row</c> and <c>Head</c> are 32, 40 and 64 px; <c>Inline</c> stands in a line of text and is as high as it (decision 1150). <c>Tray</c> is the sign of a row raised in a tray (38 px, corners 12 px)
/// and <c>PageHead</c> the sign at the head of the page of one thing (56 px, corners 17 px, symbol 28 px); both have these corners, square or not (decision 1154).
/// </summary>
public enum AvatarSize { Small, Row, Head, Inline, Tray, PageHead }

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

    /// <summary>One to three letters in place of the first one of the name: the short name of a bank or a carrier ("EXB"). Longer text is cut.</summary>
    public string? Letters { get; init; }

    /// <summary>A class of the app that sets <c>--av-own</c>, the colour of the thing itself (a brand); wins over <see cref="Cat"/>. The sign stays soft, its words in that colour.</summary>
    public string? Own { get; init; }

    /// <summary>What a mouse reads on it: the whole name where the sign is all there is.</summary>
    public string? Title { get; init; }

    private const int MostLetters = 3;

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("avatar"u8);
        if (Size is AvatarSize.Inline or AvatarSize.Tray or AvatarSize.PageHead || Own is not null || Letters is not null) h.Use("c/Avatar.css");
        if (Size is AvatarSize.Row or AvatarSize.Tray or AvatarSize.PageHead) h.Class("av-row"u8);
        if (Size == AvatarSize.Tray) h.Class("av-tray"u8); else if (Size == AvatarSize.PageHead) h.Class("av-pagehead"u8); else if (Size == AvatarSize.Head) h.Class("av-head"u8); else if (Size == AvatarSize.Inline) h.Class("av-inline"u8);
        if (Square) h.Class("av-square"u8);
        if (Image is not null) h.Class("av-image"u8);
        else if (Own is not null) { h.Class("av-own"u8); h.Class(Own); }
        else if (Cat is { } cat) { h.Class(PartWords.Category(cat)); h.Class("cat-soft"u8); }
        if (PartWords.Has(LabelKey, Label)) { h.Set(Attr.Role, "img"); PartWords.Attribute(ref h, Attr.AriaLabel, LabelKey, Label); } else h.Set(Attr.AriaHidden, "true");
        if (Title is { Length: > 0 }) h.Set(Attr.Title, Title);
        if (Image is not null)
        {
            h.Open(Tag.Img); h.Set(Attr.Src, Image); h.Set(Attr.Alt, ""); h.Set(Loading, "lazy"); h.Set(Decoding, "async");
        }
        else if (IconName is not null) Icon.WriteSmall(ref h, IconName);
        else if (Letters is { Length: > 0 } letters)
        {
            var info = new StringInfo(letters.Trim());
            var n = Math.Min(info.LengthInTextElements, MostLetters);
            h.Open(Tag.Span); h.Class("av-letters"u8); if (n > 1) h.Class(n == 2 ? "two"u8 : "three"u8); h.Text(n == 0 ? "" : info.SubstringByTextElements(0, n)); h.Close(Tag.Span);
        }
        else
        {
            var text = name.AsSpan().Trim();
            if (!text.IsEmpty) h.Text(text[..StringInfo.GetNextTextElementLength(text)]);
        }
        h.Close(Tag.Span);
    }
}
