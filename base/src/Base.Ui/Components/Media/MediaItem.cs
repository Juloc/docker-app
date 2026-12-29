namespace Base.Ui;

/// <summary>
/// One title as a calm row of the list view: its own plate (the kit's raised surface) with the cover at the left, the main column and, at the right, a column that is as wide in every row, so the eye runs down straight lines. The title is the one link (stretched over the plate; the cover is decoration, the controls stand above it).
/// The main column has the title, ONE line of plain facts (<see cref="Kind"/> as a word or, with <see cref="KindAsIcon"/>, as a small icon, <see cref="Year"/>, <see cref="Genre"/>, the star with <see cref="Rating"/>, then <see cref="Facts"/>: the length, the number of episodes; no tags; when it is too narrow the last facts drop out whole, then the genre ends in "..."),
/// the description <see cref="Text"/> (up to two lines, fewer in small rows, none on a phone) and, only for a title that is started (<see cref="Progress"/> above 0), a thin bar with <see cref="ProgressText"/>. The column at the right has the availability ("Available", "6 / 12", "Downloading - 40 %"), the <see cref="Languages"/> as flags and the keys:
/// <see cref="Primary"/> (a <see cref="LinkButton"/>) or <see cref="PrimaryPost"/> (the same as a post), <see cref="Heart"/>, then the "..." <see cref="MenuItems"/>: keys of one kind with icon and word, under each other in a high row and beside each other in a low one; a narrow list has round keys with the icon alone.
/// What no row of a list has takes no room. A state a key says already is not said twice: "Requestable" beside the key that asks, "Available" beside the key that plays in a narrow list. On a phone the availability and the flags stand under the facts. A press anywhere but on a key opens the title. <see cref="Rank"/> puts a big digit in front (a top ten). <see cref="Id"/> is the plate's id (a-z, 0-9, dash) so a page can return by <c>#id</c>. Words of the data are written escaped.
/// </summary>
public sealed class MediaItem(string title, string href) : IComponent
{
    /// <summary>The address of the poster; null for the quiet tile with the kind's icon.</summary>
    public string? Image { get; init; }

    /// <summary>Smaller files of the same picture (250 and 500 px wide are the usual ones), so a small card loads a small file: <c>[new(250, "/cover/7?w=250"), new(500, "/cover/7?w=500")]</c>. Empty: only <see cref="Image"/>.</summary>
    public MediaSource[] Sources { get; init; } = [];


    public string? Kind { get; init; }
    public string KindIcon { get; init; } = Ic.Film;

    /// <summary>The kind as the small icon instead of its word (the word stays for a screen reader).</summary>
    public bool KindAsIcon { get; init; }

    public string? Year { get; init; }
    public string? Genre { get; init; }

    /// <summary>Several genres, written joined with ", " where <see cref="Genre"/> stands; when given they replace it.</summary>
    public string[] Genres { get; init; } = [];

    /// <summary>A time before the line of facts ("17:30", a calendar of releases); null for none.</summary>
    public string? When { get; init; }

    /// <summary>The rating as the page writes it ("7.9"), behind a star in the line of facts.</summary>
    public string? Rating { get; init; }

    /// <summary>The description: up to two lines with an ellipsis, one or none in small rows (<see cref="MediaItemList.Size"/>), none on a phone.</summary>
    public string? Text { get; init; }

    /// <summary>The availability as a tag with its word, at the right; <see cref="MediaAvailability.None"/> for none.</summary>
    public MediaAvailability Availability { get; init; }

    /// <summary>A state of the page's own (a <see cref="Badge"/>: "waiting", "rejected") in the place of the availability, for a list of something else than titles (requests); not together with <see cref="Availability"/>.</summary>
    public IComponent? State { get; init; }

    /// <summary>One line of the page's own under the facts ("asked for 3 hours ago"); null for none.</summary>
    public IComponent? Line { get; init; }

    /// <summary>Whole percent 0 to 100 for <see cref="MediaAvailability.Partial"/> and <see cref="MediaAvailability.Downloading"/> (the arc of the ring and the number in the word).</summary>
    public int? AvailabilityPercent { get; init; }

    /// <summary>For <see cref="MediaAvailability.Partial"/>: how many of how many are there ("8 of 12 episodes"): the tag says "8 / 12" and the arc of the ring is that share. <c>Of</c> is more than 0 and <c>Have</c> from 0 to <c>Of</c>.</summary>
    public (int Have, int Of)? AvailabilityCount { get; init; }

    /// <summary>The languages as small flags (at most two) at the right; see <see cref="LanguageFlags"/>.</summary>
    public LanguageFlag[]? Languages { get; init; }
    public string? LanguageRegion { get; init; }

    /// <summary>More plain facts at the end of the line ("24 episodes", "118 min"); keep it to what a person chooses by. They drop out whole, the last first, when the row is narrow.</summary>
    public string[] Facts { get; init; } = [];

    /// <summary>Whole percent 0 to 100 of the progress bar; null and 0 (not started) for none.</summary>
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

    /// <summary>The main action, a key with its <see cref="LinkButton.IconName"/> (a chevron when it has none) and its word; its kind is that of every key of the row.</summary>
    public LinkButton? Primary { get; init; }

    /// <summary>Instead of <see cref="Primary"/> (both throw): the main key as a submit button of a small post form, for a tap that changes data (a request). It looks like <see cref="Primary"/>, with <see cref="PrimaryPostKey"/> as its name and <see cref="PrimaryPostIcon"/>.</summary>
    public MediaPost? PrimaryPost { get; init; }

    /// <summary>The text key of the words of <see cref="PrimaryPost"/>; needed with it.</summary>
    public string? PrimaryPostKey { get; init; }

    /// <summary>The icon of <see cref="PrimaryPost"/>; null for a chevron.</summary>
    public string? PrimaryPostIcon { get; init; }
    public MediaHeart? Heart { get; init; }
    public MenuItem[]? MenuItems { get; init; }

    /// <summary>The id of the plate (a-z, 0-9, dash); null for none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h) => WriteIn(ref h, MediaLoad.Lazy, MediaPicture.ItemRoom(MediaView.Default));

    /// <summary>The row in its list: what the list says of the loading of its pictures and the width its covers have.</summary>
    internal void WriteIn(ref Html h, MediaLoad load, string room)
    {
        MediaStyles.Use(ref h); h.Use("c/MediaItems.css");
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        if (AvailabilityPercent is { } ap && (ap < 0 || ap > 100)) throw new ArgumentOutOfRangeException(nameof(AvailabilityPercent), "An availability is a whole percent from 0 to 100.");
        MediaState.CheckCount(AvailabilityCount, nameof(AvailabilityCount));
        if (Rank is { } r && (r < 1 || r > 99)) throw new ArgumentOutOfRangeException(nameof(Rank), "A rank is 1 to 99.");
        if (Id is not null && !(Id.Length is > 0 and <= 80 && Id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))) throw new ArgumentException("An item id is 1 to 80 characters of a-z, 0-9 and dash.", nameof(Id));
        if (Primary is not null && PrimaryPost is not null) throw new InvalidOperationException("An item's main key is a link (Primary) or a post (PrimaryPost), not both.");
        if (PrimaryPost is not null && PrimaryPostKey is null) throw new InvalidOperationException("A PrimaryPost needs the text key of its words (PrimaryPostKey).");
        h.Open(Tag.Div); h.Class("media-item"u8); if (Rank is not null) h.Class("ranked"u8); if (Selecting) h.Class("selecting"u8); if (Id is not null) h.Set(Attr.Id, Id);
        if (Rank is { } rank) { h.Open(Tag.Span); h.Class("media-item-rank"u8); h.Set(Attr.AriaHidden, "true"); h.Text(rank.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
        h.Open(Tag.Div); h.Class("media-item-cover"u8); new MediaStill(Image, false, KindIcon) { Load = load, Sources = Sources, Room = room }.Write(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("media-item-main"u8);
        h.Open(Tag.H3); h.Class("media-item-title"u8); h.Open(Tag.A); h.Class("media-link"u8); h.Set(Attr.Href, href); h.Set(Attr.Title, title); h.Text(title); h.Close(Tag.A); h.Close(Tag.H3);
        WriteMeta(ref h);
        if (Line is not null) { h.Open(Tag.P); h.Class("media-item-line"u8); Line.Write(ref h); h.Close(Tag.P); }
        if (Text is not null) { h.Open(Tag.P); h.Class("media-item-text"u8); h.Text(Text); h.Close(Tag.P); }
        if (Progress is > 0 and { } pr)
        {
            h.Open(Tag.Div); h.Class("media-item-prog"u8);
            new Meter(pr, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
            if (ProgressText is not null) { h.Open(Tag.Span); h.Text(ProgressText); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        WriteSide(ref h);
        WriteKeys(ref h);
        // as on a card: the label is the last child, so while selecting it covers the whole row
        if (SelectName is not null) MediaCard.WritePick(ref h, SelectName, Value, Selected, title);
        h.Close(Tag.Div);
    }

    /// <summary>One line of plain facts: the kind, the year and the genre as one text that may end in an ellipsis, the rating, then the other facts, each whole or not at all.</summary>
    private void WriteMeta(ref Html h)
    {
        var genre = Genres.Length > 0 ? string.Join(", ", Genres) : Genre;
        if (When is null && Kind is null && Year is null && genre is null && Rating is null && Facts.Length == 0) return;
        h.Open(Tag.P); h.Class("media-item-meta"u8);
        var before = false;
        if (When is not null || Kind is not null || Year is not null || genre is not null)
        {
            h.Open(Tag.Span); h.Class("media-item-info"u8);
            if (When is not null) { h.Open(Tag.B); h.Class("media-when"u8); h.Text(When); h.Close(Tag.B); h.Text(" "); }
            if (Kind is not null)
            {
                if (KindAsIcon) { h.Open(Tag.Span); h.Class("media-kindic"u8); Icon.WriteSmall(ref h, KindIcon); h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(Kind); h.Close(Tag.Span); h.Close(Tag.Span); if (Year is not null || genre is not null) h.Text(" "); }
                else { h.Text(Kind); before = true; }
            }
            if (Year is not null) { h.Text((before ? " \u00b7 " : "") + Year); before = true; }
            if (genre is not null) h.Text((before ? " \u00b7 " : "") + genre);
            h.Close(Tag.Span);
            before = true;
        }
        if (Rating is not null) { h.Open(Tag.Span); h.Class("media-item-rating"u8); if (before) h.Text("\u00b7 "); Icon.WriteSmall(ref h, Ic.Star); h.Text(Rating); h.Close(Tag.Span); before = true; }
        if (Facts.Length > 0)
        {
            h.Open(Tag.Span); h.Class("media-item-facts"u8);
            foreach (var fact in Facts) { h.Open(Tag.Span); h.Text((before ? "\u00b7 " : "") + fact); h.Close(Tag.Span); before = true; }
            h.Close(Tag.Span);
        }
        h.Close(Tag.P);
    }

    /// <summary>The availability and the flags, each in its own place of the column at the right (an empty place stays, so the rows line up).</summary>
    private void WriteSide(ref Html h)
    {
        h.Open(Tag.Div); h.Class("media-item-side"u8);
        var said = Availability == MediaAvailability.Requestable && PrimaryPost is not null;       // its key says it
        if (Availability != MediaAvailability.None) { if (!said) WriteState(ref h); }
        else if (State is not null) { h.Open(Tag.Span); h.Class("media-item-state"u8); State.Write(ref h); h.Close(Tag.Span); }
        if (Languages is { Length: > 0 } langs) { h.Open(Tag.Span); h.Class("media-item-langs"u8); new LanguageFlags(langs.Length > 2 ? langs[..2] : langs) { Region = LanguageRegion }.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }

    /// <summary>The keys: the main action, the heart, the menu. All of one kind (<see cref="ButtonKind.Tonal"/>); the stylesheet of the list says whether a key shows its word.</summary>
    private void WriteKeys(ref Html h)
    {
        h.Open(Tag.Div); h.Class("media-item-acts"u8);
        if (Primary is { } main) (main.IconName is null ? new LinkButton(main.Href, main.LabelKey, main.Kind) { IconName = Ic.Right, NewTab = main.NewTab, Dialog = main.Dialog, Data = main.Data, Words = main.Words, Id = main.Id, Rel = main.Rel } : main).WriteSlot(ref h, iconOnly: false, extra: null, as_: ButtonKind.Tonal);
        else if (PrimaryPost is { } post) new PostButton(post.Action, PrimaryPostKey!) { IconName = PrimaryPostIcon ?? Ic.Right, Fields = post.Fields }.Write(ref h);
        if (Heart is { } heart) MediaCard.WriteHeartForm(ref h, heart, title, word: true);
        if (MenuItems is { Length: > 0 } items) new Menu("media.menu", items) { AlignStart = false }.Write(ref h);
        h.Close(Tag.Div);
    }

    /// <summary>The availability as a tag: its round sign and its words.</summary>
    private void WriteState(ref Html h)
    {
        MediaState.Write(ref h, Availability, AvailabilityPercent, AvailabilityCount);
    }
}

/// <summary>
/// A state of a thing in a management list, with the sign and the colour the same state has on every cover, and words of the page's own ("2 missing", "in 5 days", "Loading 42 %"): plain, never a plate. What is missing is red here, because somebody has to act.
/// </summary>
/// <param name="State">Which sign and colour.</param>
/// <param name="Text">The words, written escaped.</param>
public sealed record MediaNote(MediaAvailability State, string Text) : IComponent
{
    /// <summary>The ring of a download (whole percent).</summary>
    public int? Percent { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("media-state"u8); h.Class(MediaState.Look(State).Class); h.Class("note"u8);
        h.Open(Tag.Span); h.Class("media-state-ic"u8); h.Set(Attr.AriaHidden, "true"); MediaCard.WriteSign(ref h, State, MediaState.Look(State).Icon, Percent, null); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Text(Text); h.Close(Tag.Span);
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
        MediaAvailability.Upcoming => ("soon", Ic.Calendar, "media.state.upcoming"),
        _ => ("gone", Ic.X, "media.state.missing"),
    };

    /// <summary>The percent of a partial title: the given one, else the share of a count, else half.</summary>
    public static int PartialPercent(int? percent, (int Have, int Of)? count) => percent ?? (count is { } c ? c.Have * 100 / c.Of : 50);

    /// <summary>The arc of the ring in percent; -1 for a state with no ring.</summary>
    public static int Arc(MediaAvailability a, int? percent, (int Have, int Of)? count) => a switch
    {
        MediaAvailability.Have => -1,       // a full disc with a tick: a ring round it would say nothing more
        MediaAvailability.Partial => PartialPercent(percent, count),
        MediaAvailability.Downloading => percent ?? 0,
        MediaAvailability.Searching => 25,
        MediaAvailability.Requested or MediaAvailability.Requestable or MediaAvailability.Missing => -1,
        _ => -1,
    };

    /// <summary>The state as a tag, its round sign and its words (<c>media-state</c>): in a row of the list view and at the end of the facts of a details banner.</summary>
    public static void Write(ref Html h, MediaAvailability a, int? percent, (int Have, int Of)? count)
    {
        h.Open(Tag.Span); h.Class("media-state"u8); h.Class(Look(a).Class); h.Set(Attr.Role, "img"); Name(ref h, a, percent, count);
        h.Open(Tag.Span); h.Class("media-state-ic"u8); MediaCard.WriteSign(ref h, a, Look(a).Icon, percent, count); h.Close(Tag.Span);
        h.Open(Tag.Span); Words(ref h, a, percent, count); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>The words of a state, short: "Available", "6 / 12" (or the percent), "Downloading - 40 %", "Searching" ...</summary>
    public static void Words(ref Html h, MediaAvailability a, int? percent, (int Have, int Of)? count)
    {
        if (a == MediaAvailability.Partial && count is { } c) h.T("media.state.partial_count", ("have", Number(c.Have)), ("of", Number(c.Of)));
        else if (a == MediaAvailability.Partial) h.T("media.state.partial", ("percent", Number(PartialPercent(percent, count))));
        else if (a == MediaAvailability.Downloading && percent is { } p) h.T("media.state.downloading_percent", ("percent", Number(p)));
        else h.T(Look(a).Key);
    }

    /// <summary>The name of a state on the open element, for a screen reader and as a tooltip: "6 / 12" says too little when it is only heard, so it is "6 of 12 available" there.</summary>
    public static void Name(ref Html h, MediaAvailability a, int? percent, (int Have, int Of)? count)
    {
        if (a == MediaAvailability.Partial && count is { } c) { Say(ref h, "media.avail.partial_count", ("have", Number(c.Have)), ("of", Number(c.Of))); return; }
        if (a == MediaAvailability.Partial) { Say(ref h, "media.avail.partial", ("percent", Number(PartialPercent(percent, count)))); return; }
        var key = a switch
        {
            MediaAvailability.Have => "media.avail.have",
            MediaAvailability.Downloading => "media.avail.downloading",
            MediaAvailability.Searching => "media.avail.searching",
            MediaAvailability.Requested => "media.avail.requested",
            MediaAvailability.Requestable => "media.state.requestable",
            MediaAvailability.Upcoming => "media.avail.upcoming",
            _ => "media.avail.missing",
        };
        Say(ref h, key);
    }

    private static void Say(ref Html h, string key, params (string Name, string Value)[] words) { h.AttrT(Attr.AriaLabel, key, words); h.AttrT(Attr.Title, key, words); }

    private static string Number(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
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

    /// <summary>The size of the rows from 0 to 100, the one <see cref="MediaView.SizeOf"/> gives (the slider of the "View" panel), like <see cref="MediaRow.Size"/>: it sets the cover's width and the text sizes. Null: <see cref="MediaView.Default"/>.</summary>
    public int? Size { get; init; }

    /// <summary>How many of the first rows load their pictures at once (<see cref="MediaLoad.Eager"/>), for a list that is seen when the page opens; the others are lazy.</summary>
    public int EagerFirst { get; init; }

    /// <summary>The id of the inner list (1 to 80 characters of a-z, 0-9, dash, like <see cref="MediaCard.Id"/>), so a page can add rows with a <see cref="Pager"/> whose <see cref="Pager.Into"/> names it (which takes at most 40); null for none.</summary>
    public string? ListId { get; init; }

    /// <summary>For rows with little to say (no description: a request, the most played titles): on a wide screen they stand beside each other, as many as fit, instead of one stretched row per line; a phone has one per line as always.</summary>
    public bool Beside { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/MediaItems.css"); h.Use("c/MediaBack.js");
        MediaCard.CheckId(ListId, nameof(ListId));
        MediaView.CheckSize(Size, nameof(Size));
        h.Open(Tag.Section); h.Class("media-row"u8); h.Class("media-item-list"u8); h.Class("stack"u8); h.Class("s"u8);
        h.Class("sized"u8); PercentClass.Write(ref h, Size ?? MediaView.Default);
        if (Title is not null || TitleKey is not null || AllHref is not null)
        {
            h.Open(Tag.Div); h.Class("cluster"u8); h.Class("between"u8);
            h.Open(Tag.H2); h.Class("ct"u8); if (TitleKey is not null) h.T(TitleKey); else if (Title is not null) h.Text(Title); h.Close(Tag.H2);
            h.Open(Tag.Div); h.Class("cluster"u8); h.Class("media-row-tools"u8);
            if (AllHref is not null) { h.Open(Tag.A); h.Class("media-all"u8); h.Set(Attr.Href, AllHref); h.Open(Tag.Span); h.T(AllKey); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Right); h.Close(Tag.A); }
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Ul); h.Class("media-items"u8); if (Beside) h.Class("beside"u8); if (ListId is not null) h.Set(Attr.Id, ListId);
        var room = MediaPicture.ItemRoom(Size ?? MediaView.Default);
        for (var i = 0; i < items.Length; i++) { h.Open(Tag.Li); items[i].WriteIn(ref h, i < EagerFirst ? MediaLoad.Eager : MediaLoad.Lazy, room); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }
}
