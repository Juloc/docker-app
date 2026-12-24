namespace Base.Ui;

/// <summary>
/// One title as a row of the list view (the owner's draft): its own plate (the kit's raised surface) with the cover at the left (72 px, 2:3; 56 px on a phone), the main column and the actions at the right. The title is the one link (stretched over the plate; the cover is decoration, the controls stand above it).
/// The main column has the title, the info line (<see cref="Kind"/> as a word or, with <see cref="KindAsIcon"/>, as a small icon, <see cref="Year"/>, <see cref="Genre"/> and at its end the star with <see cref="Rating"/>), the description <see cref="Text"/> (two lines with an ellipsis, up to three from 900 px, over the whole width between the cover and the keys; none on a phone),
/// the tags (the availability as a tinted tag with its ring and its WORD: "In the library", "Partly there - 40 %", "Downloading - 40 %", "Searching", "Requested", "Requestable"; the <see cref="Languages"/> as flags in a quiet tag; each of <see cref="Facts"/> as a quiet grey tag) and,
/// in a line of its own under them, the progress (<see cref="ProgressText"/> and a flat 4 px bar of at most 280 px, so the tags never move it). <see cref="Rank"/> puts a big digit in front (a top ten). At the right (on a phone under the main column in one row, the primary key as an icon only):
/// <see cref="Primary"/> (a <see cref="LinkButton"/>) or <see cref="PrimaryPost"/> (the same key as a post), <see cref="Heart"/> (the kit's quiet round key) and the "..." <see cref="MenuItems"/>. <see cref="Id"/> is the plate's id (a-z, 0-9, dash) so a page can return by <c>#id</c>. Words of the data are written escaped; equal heights do not matter here.
/// </summary>
public sealed class MediaItem(string title, string href) : IComponent
{
    /// <summary>The address of the poster; null for the quiet tile with the kind's icon.</summary>
    public string? Image { get; init; }

    public string? Kind { get; init; }
    public string KindIcon { get; init; } = Ic.Video;

    /// <summary>The kind as the small icon instead of its word (the word stays for a screen reader).</summary>
    public bool KindAsIcon { get; init; }

    public string? Year { get; init; }
    public string? Genre { get; init; }

    /// <summary>Several genres, written joined with ", " where <see cref="Genre"/> stands; when given they replace it.</summary>
    public string[] Genres { get; init; } = [];

    /// <summary>The rating as the page writes it ("7.9"), behind a star at the end of the info line.</summary>
    public string? Rating { get; init; }

    /// <summary>The description: two lines with an ellipsis, none on a phone.</summary>
    public string? Text { get; init; }

    /// <summary>The availability as a tag with its word; <see cref="MediaAvailability.None"/> for none.</summary>
    public MediaAvailability Availability { get; init; }

    /// <summary>Whole percent 0 to 100 for <see cref="MediaAvailability.Partial"/> and <see cref="MediaAvailability.Downloading"/> (the arc of the ring and the number in the word).</summary>
    public int? AvailabilityPercent { get; init; }

    /// <summary>For <see cref="MediaAvailability.Partial"/>: how many of how many are there ("8 of 12 episodes"): the word says "Partly here - 8 of 12" and the arc of the ring is that share. <c>Of</c> is more than 0 and <c>Have</c> from 0 to <c>Of</c>.</summary>
    public (int Have, int Of)? AvailabilityCount { get; init; }

    /// <summary>The languages as small flags (at most two) in a quiet tag; see <see cref="LanguageFlags"/>.</summary>
    public LanguageFlag[]? Languages { get; init; }
    public string? LanguageRegion { get; init; }

    /// <summary>Quiet grey tags after the others ("24 episodes", "1080p").</summary>
    public string[] Facts { get; init; } = [];

    /// <summary>Whole percent 0 to 100 of the progress bar; null for none.</summary>
    public int? Progress { get; init; }

    /// <summary>The words before the bar ("S1 - E5 - 11 min left").</summary>
    public string? ProgressText { get; init; }

    /// <summary>The place in a top ten (1 to 99): a big digit in front.</summary>
    public int? Rank { get; init; }

    /// <summary>The name of a check box to choose this item (the page wraps the items in its form); null for none. <see cref="Value"/> is what it posts. It works as <see cref="MediaCard.SelectName"/> does; here it may stand with an <see cref="Availability"/>.</summary>
    public string? SelectName { get; init; }
    public string? Value { get; init; }

    /// <summary>Select mode: a tap anywhere on the row ticks or unticks it.</summary>
    public bool Selecting { get; init; }
    public bool Selected { get; init; }

    public LinkButton? Primary { get; init; }

    /// <summary>Instead of <see cref="Primary"/> (both throw): the main key as a submit button of a small post form, for a tap that changes data (a request). It looks like the primary <see cref="LinkButton"/> with <see cref="PrimaryPostKey"/> as its words and <see cref="PrimaryPostIcon"/>.</summary>
    public MediaPost? PrimaryPost { get; init; }

    /// <summary>The text key of the words of <see cref="PrimaryPost"/>; needed with it.</summary>
    public string? PrimaryPostKey { get; init; }

    /// <summary>The icon of <see cref="PrimaryPost"/>; null for none. A phone shows the key as a round icon, so give one.</summary>
    public string? PrimaryPostIcon { get; init; }
    public MediaHeart? Heart { get; init; }
    public MenuItem[]? MenuItems { get; init; }

    /// <summary>The id of the plate (a-z, 0-9, dash); null for none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        if (AvailabilityPercent is { } ap && (ap < 0 || ap > 100)) throw new ArgumentOutOfRangeException(nameof(AvailabilityPercent), "An availability is a whole percent from 0 to 100.");
        MediaState.CheckCount(AvailabilityCount, nameof(AvailabilityCount));
        if (Rank is { } r && (r < 1 || r > 99)) throw new ArgumentOutOfRangeException(nameof(Rank), "A rank is 1 to 99.");
        if (Id is not null && !(Id.Length is > 0 and <= 80 && Id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))) throw new ArgumentException("An item id is 1 to 80 characters of a-z, 0-9 and dash.", nameof(Id));
        if (Primary is not null && PrimaryPost is not null) throw new InvalidOperationException("An item's main key is a link (Primary) or a post (PrimaryPost), not both.");
        if (PrimaryPost is not null && PrimaryPostKey is null) throw new InvalidOperationException("A PrimaryPost needs the text key of its words (PrimaryPostKey).");
        h.Open(Tag.Div); h.Class("media-item"u8); if (Rank is not null) h.Class("ranked"u8); if (Selecting) h.Class("selecting"u8); if (Id is not null) h.Set(Attr.Id, Id);
        if (Rank is { } rank) { h.Open(Tag.Span); h.Class("media-item-rank"u8); h.Set(Attr.AriaHidden, "true"); h.Text(rank.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
        h.Open(Tag.Div); h.Class("media-item-cover"u8); new MediaStill(Image, false, KindIcon).Write(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("media-item-main"u8);
        h.Open(Tag.H3); h.Class("media-item-title"u8); h.Open(Tag.A); h.Class("media-link"u8); h.Set(Attr.Href, href); h.Set(Attr.Title, title); h.Text(title); h.Close(Tag.A); h.Close(Tag.H3);
        WriteMeta(ref h);
        if (Text is not null) { h.Open(Tag.P); h.Class("media-item-text"u8); h.Text(Text); h.Close(Tag.P); }
        WriteTags(ref h);
        if (Progress is { } pr)
        {
            h.Open(Tag.Div); h.Class("media-item-prog"u8);
            if (ProgressText is not null) { h.Open(Tag.Span); h.Text(ProgressText); h.Close(Tag.Span); }
            new Meter(pr, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        if (Primary is not null || PrimaryPost is not null || Heart is not null || MenuItems is { Length: > 0 })
        {
            h.Open(Tag.Div); h.Class("media-item-acts"u8);
            Primary?.Write(ref h);
            if (PrimaryPost is { } post) new PostButton(post.Action, PrimaryPostKey!) { Kind = ButtonKind.Primary, Mini = false, IconName = PrimaryPostIcon, Fields = post.Fields }.Write(ref h);
            if (Heart is { } heart) MediaCard.WriteHeartForm(ref h, heart, title);
            if (MenuItems is { Length: > 0 } items) new Menu("media.menu", items) { AlignStart = false }.Write(ref h);
            h.Close(Tag.Div);
        }
        // as on a card: the label is the last child, so while selecting it covers the whole row
        if (SelectName is not null) MediaCard.WritePick(ref h, SelectName, Value, Selected, title);
        h.Close(Tag.Div);
    }

    private void WriteMeta(ref Html h)
    {
        var genre = Genres.Length > 0 ? string.Join(", ", Genres) : Genre;
        if (Kind is null && Year is null && genre is null && Rating is null) return;
        h.Open(Tag.P); h.Class("media-item-meta"u8);
        h.Open(Tag.Span); h.Class("media-item-info"u8);
        var before = false;
        if (Kind is not null)
        {
            if (KindAsIcon) { h.Open(Tag.Span); h.Class("media-kindic"u8); Icon.Write(ref h, KindIcon); h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(Kind); h.Close(Tag.Span); h.Close(Tag.Span); }
            else h.Text(Kind);
            before = true;
        }
        if (Year is not null) { h.Text((before ? " \u00b7 " : "") + Year); before = true; }
        if (genre is not null) h.Text((before ? " \u00b7 " : "") + genre);
        h.Close(Tag.Span);
        if (Rating is not null) { h.Open(Tag.Span); h.Class("media-item-rating"u8); Icon.WriteSmall(ref h, Ic.Star); h.Text(Rating); h.Close(Tag.Span); }
        h.Close(Tag.P);
    }

    private void WriteTags(ref Html h)
    {
        var langs = Languages is { Length: > 0 } ? Languages.Length > 2 ? Languages[..2] : Languages : null;
        if (Availability == MediaAvailability.None && langs is null && Facts.Length == 0) return;
        h.Open(Tag.Div); h.Class("media-item-tags"u8);
        if (Availability != MediaAvailability.None) WriteState(ref h);
        if (langs is not null) { h.Open(Tag.Span); h.Class("media-item-tag"u8); new LanguageFlags(langs) { Region = LanguageRegion }.Write(ref h); h.Close(Tag.Span); }
        foreach (var fact in Facts) { h.Open(Tag.Span); h.Class("media-item-tag"u8); h.Text(fact); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }

    /// <summary>The availability as a tinted tag: the small ring with its icon and the word.</summary>
    private void WriteState(ref Html h)
    {
        var (cls, icon, _) = MediaState.Look(Availability);
        var arc = MediaState.Arc(Availability, AvailabilityPercent, AvailabilityCount);
        h.Open(Tag.Span); h.Class("media-state"u8); h.Class(cls);
        h.Open(Tag.Span); h.Class("media-state-ic"u8); h.Set(Attr.AriaHidden, "true");
        if (arc >= 0) MediaCard.WriteRing(ref h, arc);
        Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Span);
        h.Open(Tag.Span); MediaState.Words(ref h, Availability, AvailabilityPercent, AvailabilityCount); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}

/// <summary>What the availability tags of <see cref="MediaCard"/> and <see cref="MediaItem"/> share: the class and icon of a state, the arc of its ring and its words.</summary>
internal static class MediaState
{
    /// <summary>A count is valid when its total is more than 0 and the have is from 0 to the total.</summary>
    public static void CheckCount((int Have, int Of)? count, string name)
    {
        if (count is { } c && (c.Of <= 0 || c.Have < 0 || c.Have > c.Of)) throw new ArgumentOutOfRangeException(name, "A count is Have of Of with Of above 0 and Have from 0 to Of.");
    }

    public static (string Class, string Icon, string Key) Look(MediaAvailability a) => a switch
    {
        MediaAvailability.Have => ("have", Ic.Check, "media.state.have"),
        MediaAvailability.Partial => ("partial", Ic.Check, "media.state.partial"),
        MediaAvailability.Downloading => ("busy", Ic.ArrowDown, "media.state.downloading"),
        MediaAvailability.Searching => ("searching", Ic.Search, "media.state.searching"),
        MediaAvailability.Requested => ("asked", Ic.Clock, "media.state.requested"),
        MediaAvailability.Requestable => ("askable", Ic.Plus, "media.state.requestable"),
        _ => ("gone", Ic.X, "media.state.missing"),
    };

    /// <summary>The percent of a partial title: the given one, else the share of a count, else half.</summary>
    public static int PartialPercent(int? percent, (int Have, int Of)? count) => percent ?? (count is { } c ? c.Have * 100 / c.Of : 50);

    /// <summary>The arc of the ring in percent; -1 for a state with no ring.</summary>
    public static int Arc(MediaAvailability a, int? percent, (int Have, int Of)? count) => a switch
    {
        MediaAvailability.Have => 100,
        MediaAvailability.Partial => PartialPercent(percent, count),
        MediaAvailability.Downloading => percent ?? 0,
        MediaAvailability.Searching => 25,
        MediaAvailability.Requested or MediaAvailability.Requestable or MediaAvailability.Missing => -1,
        _ => -1,
    };

    /// <summary>The words of a state: "In the library", "Partly there - 8 of 12" (or the percent), "Downloading - 40 %", "Searching" ...</summary>
    public static void Words(ref Html h, MediaAvailability a, int? percent, (int Have, int Of)? count)
    {
        var number = System.Globalization.CultureInfo.InvariantCulture;
        if (a == MediaAvailability.Partial && count is { } c) h.T("media.state.partial_count", ("have", c.Have.ToString(number)), ("of", c.Of.ToString(number)));
        else if (a == MediaAvailability.Partial) h.T("media.state.partial", ("percent", PartialPercent(percent, count).ToString(number)));
        else if (a == MediaAvailability.Downloading && percent is { } p) h.T("media.state.downloading_percent", ("percent", p.ToString(number)));
        else h.T(Look(a).Key);
    }
}

/// <summary>
/// The list view of media: a column of <see cref="MediaItem"/>s, each its own plate with <c>--s2</c> between them. The head is the one of <see cref="MediaRow"/> without the arrows: an optional <see cref="Title"/> or <see cref="TitleKey"/> and the link <see cref="AllHref"/> ("See all", the chevron after the words),
/// so a page in list view can show every shelf as its first four items with "See all".
/// </summary>
public sealed class MediaItemList(params MediaItem[] items) : IComponent
{
    public string? Title { get; init; }
    public string? TitleKey { get; init; }
    public string? AllHref { get; init; }
    public string AllKey { get; init; } = "media.all";

    /// <summary>The size of the rows as a step from 1 (compact: a small cover, no description) to <see cref="MediaView.Steps"/> (large: a big cover, four lines), from the page's <c>?size=N</c> (<see cref="MediaView.ReadSize"/>), like <see cref="MediaRow.Size"/>: the list gets the classes <c>sized media-size-N</c>, which set the cover's width, the text sizes and the description's lines; a phone keeps the description hidden. Null: the list's own look (about step 4).</summary>
    public int? Size { get; init; }

    /// <summary>The id of the inner list (1 to 80 characters of a-z, 0-9, dash, like <see cref="MediaCard.Id"/>), so a page can add rows with a <see cref="Pager"/> whose <see cref="Pager.Into"/> names it (which takes at most 40); null for none.</summary>
    public string? ListId { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        MediaCard.CheckId(ListId, nameof(ListId));
        if (Size is { } size && (size < 1 || size > MediaView.Steps)) throw new ArgumentOutOfRangeException(nameof(Size), "A size is a step from 1 to " + MediaView.Steps + ".");
        h.Open(Tag.Section); h.Class("media-row"u8); h.Class("media-item-list"u8); h.Class("stack"u8); h.Class("s"u8);
        if (Size is { } step) { h.Class("sized"u8); h.Class(MediaRow.SizeClass[step - 1]); }
        if (Title is not null || TitleKey is not null || AllHref is not null)
        {
            h.Open(Tag.Div); h.Class("cluster"u8); h.Class("between"u8);
            h.Open(Tag.H2); h.Class("ct"u8); if (TitleKey is not null) h.T(TitleKey); else if (Title is not null) h.Text(Title); h.Close(Tag.H2);
            h.Open(Tag.Div); h.Class("cluster"u8); h.Class("media-row-tools"u8);
            if (AllHref is not null) { h.Open(Tag.A); h.Class("media-all"u8); h.Set(Attr.Href, AllHref); h.Open(Tag.Span); h.T(AllKey); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Right); h.Close(Tag.A); }
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Ul); h.Class("media-items"u8); if (ListId is not null) h.Set(Attr.Id, ListId);
        foreach (var item in items) { h.Open(Tag.Li); item.Write(ref h); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }
}
