namespace Base.Ui;

/// <summary>The heart of a <see cref="MediaCard"/>: a small post form with one button that is <c>aria-pressed</c> while liked; it posts the state it asks for (<c>liked=true</c> or <c>liked=false</c>) with the given hidden fields.</summary>
public sealed record MediaHeart(string Action, bool On, params (string Name, string Value)[] Fields)
{
    /// <summary>The name of the posted field.</summary>
    public const string Field = "liked";

    /// <summary>What the person asked for: true to like, false to take the like away.</summary>
    public static bool Wanted(FormData form) => form.Get(Field) == "true";
}

/// <summary>A small post form an app gives a main key instead of a link, so that no GET changes data: the address and the hidden fields. Used by <see cref="MediaCard.CoverPost"/> and <see cref="MediaItem.PrimaryPost"/>; the form carries what a same-origin post needs.</summary>
public sealed record MediaPost(string Action, params (string Name, string Value)[] Fields);

/// <summary>The shape of a <see cref="MediaCard"/>'s picture: <c>Poster</c> (2:3, the default), <c>Notebook</c> (3:4, a notebook's cover) or <c>Square</c> (1:1, an album's or audiobook's cover).</summary>
public enum MediaShape { Poster, Notebook, Square }

/// <summary>Whether a title is in the library: shows as a small mark on the cover (<see cref="MediaCard.Availability"/>).</summary>
public enum MediaAvailability { None, Have, Downloading, Requested, Requestable, Missing, Partial, Searching }

/// <summary>
/// A poster card for a medium (a film, a book, a game) as TWO blobs: the cover, a plate of its own with all four corners round (a little taller than 2:3), and under it, a little apart, the lower part, another plate (the kit's raised surface) with the title (one line with "...", the full title as a tooltip) and the info line (the kind as a word or, with <see cref="KindAsIcon"/>, as a small icon, then <see cref="Year"/>, <see cref="Genre"/> and the <see cref="Languages"/> as small flags; on a narrow card the genre drops out first, then the languages, then the year). The heart stands on the cover at the top right: a liked heart always, the others on hover and focus from 600 px wide and always on a phone. A card has no width of its own: <see cref="MediaRow"/> gives it one by the columns of its width (or by <see cref="MediaRow.Size"/>). The title is the one link of the card (it is stretched over the whole card, so a tap anywhere opens the detail); the heart and the check box are separate controls above it.
/// <see cref="Overlay"/> is a line at the foot of the picture (a play icon and "S3 · F1 · 11 min left") and <see cref="Progress"/> (whole percent) a flat 3 px bar at the cover's bottom edge; <see cref="Heart"/> adds the heart toggle (a glass circle; liked: tinted in the favourite colour);
/// <see cref="SelectName"/> adds a check box at the top left that shows on hover or focus (and always while <see cref="Selecting"/>; it stands in a label that, while selecting, covers the whole plate, so a tap anywhere on the card ticks it and the links do not lead away); <see cref="Rank"/> puts the large number beside the card (a top ten: in a <see cref="MediaRow"/> the pair of the big digit and the full card is the row's item, the digit behind the lower part; 10 and more have a smaller digit).
/// <see cref="Availability"/> puts a round tag at the top left of the cover, tinted like the kit's badges, with a ring round it: in the library (green, a check, a full ring), partly there (amber, a check, the ring at <see cref="AvailabilityPercent"/>), downloading (accent, an arrow that bobs, the ring at the percent), searching (blue, a magnifier, a quarter of the ring that turns) and requested (grey, a clock, no ring); each named for a screen reader. A requestable title shows a large accent plus in the middle of the cover on hover (always on a phone) and a missing one nothing.
/// On a card with <see cref="CoverHref"/> a title that is in the library or partly there also has a round play key in the middle of the cover (always on a phone, on hover with a mouse), also when it is started: the cover is its own link (a tap plays or requests) and the lower part has the title, whose link leads to the details; heart and check box stay separate controls. With <see cref="CoverPost"/> instead of <see cref="CoverHref"/> the cover is a submit button of a form (the same look), for a tap that changes data. A card with a tag cannot also have a check box.
/// Without <see cref="Image"/> the picture is a quiet tile with the kind's icon. Texts of the data (title, kind, year, genre) are written escaped.
/// </summary>
public sealed class MediaCard(string title, string href) : IComponent
{
    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");

    /// <summary>The address of the poster; null for the quiet tile with the kind's icon.</summary>
    public string? Image { get; init; }

    /// <summary>The shape of the picture: <see cref="MediaShape.Poster"/> (2:3, as always) or <see cref="MediaShape.Notebook"/> (3:4, a notebook's cover); it adds the class <c>notebook</c> to the picture and changes nothing else; <see cref="MediaShape.Square"/> (1:1) adds <c>square</c> the same way.</summary>
    public MediaShape Shape { get; init; }

    /// <summary>The picture alone at 55 percent (a title the library lacks): the class <c>dim</c> on the picture's box; keys and tags on it stay full. It is a look only, so say the lack in words too (<see cref="Kind"/> or <see cref="Availability"/>).</summary>
    public bool Dimmed { get; init; }

    /// <summary>The kind in words from the data ("Film", "Series", "Book"). <see cref="KindIcon"/> is the icon of the quiet tile a card without a picture shows (the meta line has no kind icon).</summary>
    public string? Kind { get; init; }
    public string KindIcon { get; init; } = Ic.Video;
    public string? Year { get; init; }

    /// <summary>The line at the foot of the picture ("S1 E7 - 12 min left") with a play icon; null for none.</summary>
    public string? Overlay { get; init; }
    public string OverlayIcon { get; init; } = "play";

    /// <summary>Whole percent 0 to 100 of a bar under the overlay line; null for none.</summary>
    public int? Progress { get; init; }

    public MediaHeart? Heart { get; init; }

    /// <summary>The lines of the "..." menu on the cover under the heart; null for no menu.</summary>
    public MenuItem[]? MenuItems { get; init; }

    /// <summary>The name of a check box to choose this card (the page wraps the cards in its form); null for none. <see cref="Value"/> is what it posts.</summary>
    public string? SelectName { get; init; }
    public string? Value { get; init; }
    public bool Selecting { get; init; }
    public bool Selected { get; init; }

    /// <summary>The place in a top ten (1 to 99); the number stands beside the picture.</summary>
    public int? Rank { get; init; }

    /// <summary>The mark on the cover; <see cref="MediaAvailability.None"/> for none.</summary>
    public MediaAvailability Availability { get; init; }

    /// <summary>Whole percent 0 to 100 for <see cref="MediaAvailability.Partial"/> (how much of the title is there: the arc of the ring) and <see cref="MediaAvailability.Downloading"/> (how far the download is); null for none (a partial one then shows half, a download an empty ring).</summary>
    public int? AvailabilityPercent { get; init; }

    /// <summary>For <see cref="MediaAvailability.Partial"/>: how many of how many are there (8 of 12 episodes). On hover the tag at the top left widens into a pill with the words "Partly there - 8 of 12"; the arc of the ring is that share. <c>Of</c> is more than 0 and <c>Have</c> from 0 to <c>Of</c>.</summary>
    public (int Have, int Of)? AvailabilityCount { get; init; }

    /// <summary>Where a tap on the cover leads (the player, a request); setting it gives the two-part form. The title keeps leading to the details (<c>href</c>).</summary>
    public string? CoverHref { get; init; }

    /// <summary>Instead of <see cref="CoverHref"/> (both throw): the cover is a submit button of a small post form (a request of the title), looking like the link cover and giving the same two-part form. Works without script.</summary>
    public MediaPost? CoverPost { get; init; }

    /// <summary>The text key of the cover link's or button's name ({title} is filled in): <c>media.cover.play</c> or <c>media.cover.request</c>.</summary>
    public string CoverKey { get; init; } = "media.cover.play";

    /// <summary>The language of the title ("DE"), at the end of the kind line behind a globe icon. Replaced by <see cref="Languages"/> when that is given.</summary>
    public string? Language { get; init; }

    /// <summary>The kind as the small icon <see cref="KindIcon"/> instead of its word in the info line ("icon · 2023 ..."); the word stays for a screen reader.</summary>
    public bool KindAsIcon { get; init; }

    /// <summary>The genre ("Action"), after the year in the info line. When the card is too narrow the genre drops out first, whole, then the languages, then the year.</summary>
    public string? Genre { get; init; }

    /// <summary>The languages of the title as small flags at the end of the info line (<see cref="LanguageFlags"/>: a flag alone is sound, a flag with the CC mark is subtitles only); at most two are shown.</summary>
    public LanguageFlag[]? Languages { get; init; }

    /// <summary>The person's region ("us", "br") for the country of English, Portuguese, Spanish and Chinese in <see cref="Languages"/>; null for the language's own country.</summary>
    public string? LanguageRegion { get; init; }

    /// <summary>The id of the plate (a-z, 0-9, dash), so a page can return to this card by <c>#id</c> after an action (a request, a like) and the person stays where he was. Null for none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        CheckId(Id, nameof(Id));
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        if (AvailabilityPercent is { } ap && (ap < 0 || ap > 100)) throw new ArgumentOutOfRangeException(nameof(AvailabilityPercent), "An availability is a whole percent from 0 to 100.");
        MediaState.CheckCount(AvailabilityCount, nameof(AvailabilityCount));
        if (Rank is { } r && (r < 1 || r > 99)) throw new ArgumentOutOfRangeException(nameof(Rank), "A rank is 1 to 99.");
        if (Availability != MediaAvailability.None && SelectName is not null) throw new InvalidOperationException("A card with an availability mark has no check box (both stand at the top left of the cover).");
        if (CoverHref is not null && CoverPost is not null) throw new InvalidOperationException("A card's cover is a link (CoverHref) or a post (CoverPost), not both.");
        var split = CoverHref is not null || CoverPost is not null;
        h.Open(Tag.Div); h.Class("media-card"u8); if (split) h.Class("media-split"u8); if (Rank is not null) h.Class("ranked"u8); if (Selecting) h.Class("selecting"u8);
        if (Rank is { } rank) { h.Open(Tag.Span); h.Class("media-rank"u8); if (rank > 9) h.Class("two"u8); h.Set(Attr.AriaHidden, "true"); h.Text(rank.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
        // ONE plate (the kit's card): the cover on top to its edges, under it the lower part with the title and the kind line
        h.Open(Tag.Div); h.Class("media-body"u8); h.Class("media-plate"u8); h.Class("card"u8); if (Id is not null) h.Set(Attr.Id, Id);
        WritePicture(ref h);
        h.Open(Tag.Div); h.Class("media-pill"u8);
        h.Open(Tag.H3); h.Class("media-title"u8);
        h.Open(Tag.A); h.Class("media-link"u8); h.Set(Attr.Href, href); h.Set(Attr.Title, title); h.Text(title); h.Close(Tag.A);
        h.Close(Tag.H3);
        WriteMeta(ref h);
        h.Close(Tag.Div);
        // the check box inside a label that is the last child of the plate: as big as the box, at the top left of the cover, while the card is not in select mode (the links work); while it is (Selecting) the label covers the whole plate,
        // so a tap anywhere on the card ticks or unticks it without script, and the box keeps its place
        if (SelectName is not null) WritePick(ref h, SelectName, Value, Selected, title);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    /// <summary>The check of an id of a card or of a media list: 1 to 80 characters of a-z, 0-9 and dash, or none.</summary>
    internal static void CheckId(string? id, string name)
    {
        if (id is not null && !(id.Length is > 0 and <= 80 && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))) throw new ArgumentException("A card or list id is 1 to 80 characters of a-z, 0-9 and dash.", name);
    }

    /// <summary>The check box of a card or item in its label: shared with <see cref="MediaItem"/>.</summary>
    internal static void WritePick(ref Html h, string name, string? value, bool selected, string title)
    {
        h.Open(Tag.Label); h.Class("media-pick"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value ?? ""); if (selected) h.Flag(Attr.Checked);
        h.AttrT(Attr.AriaLabel, "media.select", ("title", title));
        h.Close(Tag.Input);
        h.Close(Tag.Label);
    }

    private void WritePicture(ref Html h)
    {
        h.Open(Tag.Div); h.Class("media-pic"u8); if (Shape == MediaShape.Notebook) h.Class("notebook"u8); else if (Shape == MediaShape.Square) h.Class("square"u8);
        if (Dimmed) h.Class("dim"u8);
        if (Image is not null) { h.Open(Tag.Img); h.Set(Attr.Src, Image); h.Set(Attr.Alt, ""); h.Set(Loading, "lazy"); h.Set(Decoding, "async"); h.Close(Tag.Img); }
        else Icon.Write(ref h, KindIcon, "l");
        if (Overlay is not null || Progress is not null)
        {
            h.Open(Tag.Div); h.Class("media-foot"u8);
            if (Overlay is not null) { h.Open(Tag.Span); h.Class("media-said"u8); Icon.Write(ref h, OverlayIcon); h.Open(Tag.Span); h.Text(Overlay); h.Close(Tag.Span); h.Close(Tag.Span); }
            if (Progress is { } p) new Meter(p, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
            h.Close(Tag.Div);
        }
        if (CoverHref is not null) { h.Open(Tag.A); h.Class("media-cover"u8); h.Set(Attr.Href, CoverHref); h.AttrT(Attr.AriaLabel, CoverKey, ("title", title)); h.Close(Tag.A); }
        else if (CoverPost is { } post) WriteCoverPost(ref h, post);
        if (Availability == MediaAvailability.Requestable) WritePlus(ref h);
        else if (Availability is MediaAvailability.Have or MediaAvailability.Partial && (CoverHref is not null || CoverPost is not null)) WritePlay(ref h);
        if (Availability is MediaAvailability.Have or MediaAvailability.Partial or MediaAvailability.Downloading or MediaAvailability.Searching or MediaAvailability.Requested)
        {
            // the glass pill with its icon at the top left of the cover (requestable and missing show nothing there)
            h.Open(Tag.Div); h.Class("media-corner"u8);
            WriteMark(ref h);
            h.Close(Tag.Div);
        }
        if (Heart is not null || MenuItems is { Length: > 0 })
        {
            // the heart and, under it, the "..." menu: one column at the top right of the cover, with one show rule (a liked heart always; the rest on hover and focus on a wide screen with a mouse, always on a phone)
            h.Open(Tag.Div); h.Class("media-tools"u8);
            if (Heart is { } heart) WriteHeart(ref h, heart);
            if (MenuItems is { Length: > 0 } items) new Menu("media.menu", items) { AlignStart = false, Kind = ButtonKind.Neutral }.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    /// <summary>The cover as a post: the form lies where the link would (class <c>media-cover</c>), its one button fills it.</summary>
    private void WriteCoverPost(ref Html h, MediaPost post)
    {
        Form.Begin(ref h, post.Action, "media-cover");
        foreach (var f in post.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        h.Open(Tag.Button); h.Class("media-cover-key"u8); h.Set(Attr.Type, "submit"); h.AttrT(Attr.AriaLabel, CoverKey, ("title", title)); h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    /// <summary>The mark of an availability on the strip of the cover: a small green dot for "in the library" (no word), a round icon mark for downloading, requested and not there; each with its name for a screen reader. "Requestable" has no mark here: its large plus stands in the middle of the cover.</summary>
    private void WriteMark(ref Html h)
    {
        var (cls, icon, _) = MediaState.Look(Availability);
        var key = Availability switch
        {
            MediaAvailability.Have => "media.avail.have",
            MediaAvailability.Partial => "media.avail.partial",
            MediaAvailability.Downloading => "media.avail.downloading",
            MediaAvailability.Searching => "media.avail.searching",
            _ => "media.avail.requested",
        };
        // the arc of the ring: full for "in the library", the share for a partial one and a download, a quarter that turns while it searches; a requested title has no ring
        var arc = MediaState.Arc(Availability, AvailabilityPercent, AvailabilityCount);
        h.Open(Tag.Span); h.Class("media-mark"u8); h.Class(cls); h.Set(Attr.Role, "img");
        if (Availability == MediaAvailability.Partial) { var words = MediaState.PartialPercent(AvailabilityPercent, AvailabilityCount).ToString(System.Globalization.CultureInfo.InvariantCulture); h.AttrT(Attr.AriaLabel, key, ("percent", words)); h.AttrT(Attr.Title, key, ("percent", words)); }
        else { h.AttrT(Attr.AriaLabel, key); h.AttrT(Attr.Title, key); }
        h.Open(Tag.Span); h.Class("media-mark-ic"u8);
        if (arc >= 0) WriteRing(ref h, arc);
        Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Span);
        // the words ("Partly there - 8 of 12") come out on hover and focus of the card, as the tag widens into a pill; a phone keeps the icon only
        h.Open(Tag.Span); h.Class("media-mark-words"u8); MediaState.Words(ref h, Availability, AvailabilityPercent, AvailabilityCount); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>The ring round an availability tag: a track and an arc of <paramref name="arc"/> percent (0: the track only), written as markup of our own (numbers only), as the activity ring is. Shared with <see cref="MediaItem"/>.</summary>
    internal static void WriteRing(ref Html h, int arc)
    {
        var text = "<svg class=\"media-ring\" viewBox=\"0 0 36 36\" aria-hidden=\"true\"><circle class=\"media-ring-track\" cx=\"18\" cy=\"18\" r=\"15\"/>"
            + (arc > 0 ? "<circle class=\"media-ring-arc\" cx=\"18\" cy=\"18\" r=\"15\" pathLength=\"100\" stroke-dasharray=\"" + arc.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 100\" transform=\"rotate(-90 18 18)\"/>" : "") + "</svg>";
        h.Raw(System.Text.Encoding.ASCII.GetBytes(text));
    }

    /// <summary>The large plus in the middle of the cover of a requestable title: decoration over the cover (the cover link, when there is one, is what is tapped), named for a screen reader.</summary>
    private static void WritePlus(ref Html h)
    {
        h.Open(Tag.Span); h.Class("media-plus"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, "media.avail.requestable");
        h.Open(Tag.Span); Icon.Write(ref h, Ic.Plus); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>The round play key in the middle of the cover of a title that is there (decoration: the cover link is what is tapped and has the name). On a phone, where nothing hovers, it always shows; on a wide screen with a mouse it shows while the card is hovered or has focus.</summary>
    private void WritePlay(ref Html h)
    {
        h.Open(Tag.Span); h.Class("media-play"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Span); Icon.Write(ref h, OverlayIcon); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    private void WriteHeart(ref Html h, MediaHeart heart) => WriteHeartForm(ref h, heart, title);

    /// <summary>The heart toggle (a post form with one button): shared with <see cref="MediaItem"/>.</summary>
    internal static void WriteHeartForm(ref Html h, MediaHeart heart, string title)
    {
        Form.Begin(ref h, heart.Action, "media-heart");
        foreach (var f in heart.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, MediaHeart.Field); h.Set(Attr.Value, heart.On ? "false" : "true");
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: true, wide: false); h.Class("sm"u8); h.Set(Attr.Type, "submit");
        var key = heart.On ? "media.unlike" : "media.like";
        h.AttrT(Attr.AriaLabel, key, ("title", title)); h.AttrT(Attr.Title, key, ("title", title)); h.Set(Attr.AriaPressed, heart.On ? "true" : "false");
        Icon.WriteSmall(ref h, heart.On ? Ic.Heart : Ic.HeartLine);     // on and off differ by the drawing, not only by the colour (decision 925)
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    private void WriteMeta(ref Html h)
    {
        var langs = Languages is { Length: > 0 } ? Languages.Length > 2 ? Languages[..2] : Languages : null;
        if (Kind is null && Year is null && Genre is null && Language is null && langs is null) return;
        h.Open(Tag.Div); h.Class("media-meta"u8);
        h.Open(Tag.Span); h.Class("media-kind"u8);
        // the info line: the kind (a word, or a small icon with the word for a screen reader), the year, the genre, the languages; each later part has its dot in front. On a narrow card the genre drops out first, whole,
        // then the languages, then the year (container queries on the pill); the kind stays
        var before = false;
        if (Kind is not null)
        {
            h.Open(Tag.Span);
            if (KindAsIcon) { h.Class("media-kindic"u8); Icon.WriteSmall(ref h, KindIcon); h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(Kind); h.Close(Tag.Span); }
            else h.Text(Kind);
            h.Close(Tag.Span);
            before = true;
        }
        if (Year is not null) { h.Open(Tag.Span); h.Class("media-yr"u8); h.Text((before ? "\u00b7 " : "") + Year); h.Close(Tag.Span); before = true; }
        if (Genre is not null) { h.Open(Tag.Span); h.Class("media-genre"u8); h.Text((before ? "\u00b7 " : "") + Genre); h.Close(Tag.Span); before = true; }
        if (langs is not null)
        {
            h.Open(Tag.Span); h.Class("media-langs"u8);
            if (before) h.Text("\u00b7 ");
            new LanguageFlags(langs) { Region = LanguageRegion }.Write(ref h);
            h.Close(Tag.Span);
        }
        else if (Language is not null)
        {
            h.Open(Tag.Span); h.Class("media-lang"u8);
            if (before) h.Text("\u00b7 ");
            Icon.WriteSmall(ref h, Ic.Globe); h.Text(Language);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
        h.Close(Tag.Div);
    }
}
