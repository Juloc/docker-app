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
public enum MediaAvailability { None, Have, Downloading, Requested, Requestable, Missing, Partial, Searching, Upcoming }

/// <summary>
/// A poster card for a medium (a film, a book, a game) as TWO blobs: the cover, a plate of its own with all four corners round (a little taller than 2:3), and under it, a little apart, the lower part, another plate (the kit's raised surface) with the title (one line with "...", the full title as a tooltip) and the info line (the kind as a word or, with <see cref="KindAsIcon"/>, as a small icon, then <see cref="Year"/>, <see cref="Genre"/> and the <see cref="Languages"/> as small flags; on a narrow card the genre drops out first, then the languages, then the year). The heart stands in the lower part at the right of the title, a quiet line that is full and red-pink on a favourite, so the picture stays clean (two more looks are there to choose from, <c>data-heart="a"</c> and <c>"c"</c> on any element round the cards). A card has no width of its own: <see cref="MediaRow"/> gives it one by the columns of its width (or by <see cref="MediaRow.Size"/>). The title is the one link of the card (it is stretched over the whole card, so a tap anywhere opens the detail); the heart and the check box are separate controls above it.
/// <see cref="Overlay"/> is a line at the foot of the picture (a play icon and "S3 · F1 · 11 min left") and <see cref="Progress"/> (whole percent) a flat 3 px bar at the cover's bottom edge; <see cref="Heart"/> adds the heart toggle;
/// <see cref="SelectName"/> adds a check box at the top left that shows on hover or focus (and always while <see cref="Selecting"/>; it stands in a label that, while selecting, covers the whole plate, so a tap anywhere on the card ticks it and the links do not lead away); <see cref="Rank"/> puts the large number beside the card (a top ten: in a <see cref="MediaRow"/> the pair of the big digit and the full card is the row's item, the digit behind the lower part; 10 and more have a smaller digit).
/// <see cref="Availability"/> puts a round sign at the top left of the cover that grows and shrinks with the cover: available (a fresh green disc with a tick), partly there (a warm orange-yellow disc with a ring at <see cref="AvailabilityCount"/> or <see cref="AvailabilityPercent"/>), downloading (accent, an arrow that bobs, the ring at the percent), searching (blue, a magnifier, a quarter of the ring that turns) and requested (quiet, a clock, no ring); each named for a screen reader. A requestable title shows a large accent plus in the middle of the cover on hover (always on a phone) and a missing one nothing.
/// On a card with <see cref="CoverHref"/> a title that is in the library or partly there also has a round play key in the lower corner of the cover (always on a phone, on hover with a mouse), also when it is started: the cover is its own link (a tap plays or requests) and the lower part has the title, whose link leads to the details; heart and check box stay separate controls. With <see cref="CoverPost"/> instead of <see cref="CoverHref"/> the cover is a submit button of a form (the same look), for a tap that changes data. A card with a tag cannot also have a check box.
/// Without <see cref="Image"/> the picture is a quiet tile with the kind's icon. Texts of the data (title, kind, year, genre) are written escaped.
/// </summary>
public sealed class MediaCard(string title, string href) : IComponent
{
    /// <summary>The address of the poster; null for the quiet tile with the kind's icon.</summary>
    public string? Image { get; init; }

    /// <summary>Smaller files of the same picture (250 and 500 px wide are the usual ones), so a small card loads a small file: <c>[new(250, "/cover/7?w=250"), new(500, "/cover/7?w=500")]</c>. Empty: only <see cref="Image"/>.</summary>
    public MediaSource[] Sources { get; init; } = [];

    /// <summary>When the picture is loaded; null leaves it to the row (<see cref="MediaRow.EagerFirst"/>), else <see cref="MediaLoad.Lazy"/>.</summary>
    public MediaLoad? Load { get; init; }

    /// <summary>The shape of the picture: <see cref="MediaShape.Poster"/> (2:3, as always) or <see cref="MediaShape.Notebook"/> (3:4, a notebook's cover); it adds the class <c>notebook</c> to the picture and changes nothing else; <see cref="MediaShape.Square"/> (1:1) adds <c>square</c> the same way.</summary>
    public MediaShape Shape { get; init; }

    /// <summary>The picture alone at 55 percent (a title the library lacks): the class <c>dim</c> on the picture's box; keys and tags on it stay full. It is a look only, so say the lack in words too (<see cref="Kind"/> or <see cref="Availability"/>).</summary>
    public bool Dimmed { get; init; }

    /// <summary>The kind in words from the data ("Film", "Series", "Book"). <see cref="KindIcon"/> is the icon of the quiet tile a card without a picture shows (the meta line has no kind icon).</summary>
    public string? Kind { get; init; }
    public string KindIcon { get; init; } = Ic.Film;
    public string? Year { get; init; }

    /// <summary>The line at the foot of the picture ("S1 E7 - 12 min left") with a play icon; null for none.</summary>
    public string? Overlay { get; init; }
    public string OverlayIcon { get; init; } = "play";

    /// <summary>Whole percent 0 to 100 of a bar under the overlay line; null for none.</summary>
    public int? Progress { get; init; }

    public MediaHeart? Heart { get; init; }

    /// <summary>The lines of the "..." menu at the top right of the cover; null for no menu.</summary>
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

    /// <summary>For a page that only holds what is there (a library): a title that is there whole has no sign of it, only one that is there in part says so. What the cover does stays the same.</summary>
    public bool HaveUnsaid { get; init; }

    /// <summary>Whole percent 0 to 100 for <see cref="MediaAvailability.Partial"/> (how much of the title is there: the arc of the ring) and <see cref="MediaAvailability.Downloading"/> (how far the download is); null for none (a partial one then shows half, a download an empty ring).</summary>
    public int? AvailabilityPercent { get; init; }

    /// <summary>For <see cref="MediaAvailability.Partial"/>: how many of how many are there (8 of 12 episodes). On hover the sign at the top left widens into a pill with "8 / 12"; the arc of the ring is that share. <c>Of</c> is more than 0 and <c>Have</c> from 0 to <c>Of</c>.</summary>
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

    /// <summary>The same places on every card, with a mouse and by touch (a calendar of releases): what a press on the cover does stands as one small round key in its lower corner at the start, the heart in the other lower corner, both always there, so nothing covers the middle of the
    /// picture and nothing appears on hover. The tag at the top left then also says <see cref="MediaAvailability.Missing"/> and <see cref="MediaAvailability.Upcoming"/>. The key shows for every card with a <see cref="CoverHref"/> or <see cref="CoverPost"/>.</summary>
    public bool Corners { get; init; }

    /// <summary>A title the person has begun (a "continue" row): what a press on the cover does stands as a small round key in its lower corner at the start at all times, <see cref="Progress"/> is a thin bar on the picture without a shade (so it has no
    /// <see cref="Overlay"/>), and <see cref="ProgressText"/> says where he is. The heart is where every card has it.</summary>
    public bool Started { get; init; }

    /// <summary>How far the person is, after the kind in the info line ("S1 \u00b7 E5 \u00b7 12 min"); it ends in an ellipsis where the card is narrow. Null for none.</summary>
    public string? ProgressText { get; init; }

    /// <summary>The compact form for a narrow column (a day of a week): a small cover, <see cref="When"/> and the info line beside it and the title below over the whole width, up to three lines; where the card is wide the title stands beside the cover too.</summary>
    public bool Slim { get; init; }

    /// <summary>A time or a day before the info line ("17:30"); null for none.</summary>
    public string? When { get; init; }

    public void Write(ref Html h) => WriteIn(ref h, MediaLoad.Lazy, MediaPicture.CardRoom(null, grid: false));

    /// <summary>The card in a row: what the row says of the loading of its pictures and the width its cards have.</summary>
    internal void WriteIn(ref Html h, MediaLoad load, string room)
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
        h.Open(Tag.Div); h.Class("media-card"u8); if (split) h.Class("media-split"u8); if (Corners) h.Class("corners"u8); if (Slim) h.Class("slim"u8); if (Rank is not null) h.Class("ranked"u8); if (Selecting) h.Class("selecting"u8);
        if (Rank is { } rank) { h.Open(Tag.Span); h.Class("media-rank"u8); if (rank > 9) h.Class("two"u8); h.Set(Attr.AriaHidden, "true"); h.Text(rank.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
        // ONE plate (the kit's card): the cover on top to its edges, under it the lower part with the title and the kind line
        h.Open(Tag.Div); h.Class("media-body"u8); h.Class("media-plate"u8); h.Class("card"u8); if (Id is not null) h.Set(Attr.Id, Id);
        WritePicture(ref h, Load ?? load, room);
        if (Heart is { } heart) { h.Open(Tag.Div); h.Class("media-fav"u8); WriteHeartForm(ref h, heart, title); h.Close(Tag.Div); }       // beside the picture, not on it: the stylesheet lays it over the title part or the cover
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

    private void WritePicture(ref Html h, MediaLoad load, string room)
    {
        h.Open(Tag.Div); h.Class("media-pic"u8); if (Shape == MediaShape.Notebook) h.Class("notebook"u8); else if (Shape == MediaShape.Square) h.Class("square"u8);
        if (Dimmed) h.Class("dim"u8);
        if (Image is not null) MediaPicture.Write(ref h, Image, load, Sources, room, KindIcon);
        else MediaPicture.Sign(ref h, KindIcon);
        if (Started)
        {
            if (Overlay is not null) throw new InvalidOperationException("A started card has no words on its picture (Overlay); ProgressText stands in its info line.");
            if (Progress is { } done) { h.Open(Tag.Div); h.Class("media-line"u8); new Meter(done, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h); h.Close(Tag.Div); }
        }
        else if (Overlay is not null || Progress is not null)
        {
            h.Open(Tag.Div); h.Class("media-foot"u8);
            if (Overlay is not null) { h.Open(Tag.Span); h.Class("media-said"u8); Icon.WriteSmall(ref h, OverlayIcon); h.Open(Tag.Span); h.Text(Overlay); h.Close(Tag.Span); h.Close(Tag.Span); }
            if (Progress is { } p) new Meter(p, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
            h.Close(Tag.Div);
        }
        if (CoverHref is not null) { h.Open(Tag.A); h.Class("media-cover"u8); h.Set(Attr.Href, CoverHref); h.AttrT(Attr.AriaLabel, CoverKey, ("title", title)); if (Corners || Started) h.AttrT(Attr.Title, CoverKey, ("title", title)); h.Close(Tag.A); }
        else if (CoverPost is { } post) WriteCoverPost(ref h, post);
        if (Corners || Started) { if (CoverHref is not null || CoverPost is not null) WriteCornerKey(ref h); }
        else if (Availability == MediaAvailability.Requestable) WritePlus(ref h);
        else if (Availability is MediaAvailability.Have or MediaAvailability.Partial && (CoverHref is not null || CoverPost is not null)) WritePlay(ref h);
        if (Availability == MediaAvailability.Have && !HaveUnsaid || Availability is MediaAvailability.Partial or MediaAvailability.Downloading or MediaAvailability.Searching or MediaAvailability.Requested
            || Corners && Availability is MediaAvailability.Missing or MediaAvailability.Upcoming)
        {
            // the glass pill with its icon at the top left of the cover (requestable and missing show nothing there)
            h.Open(Tag.Div); h.Class("media-corner"u8);
            WriteMark(ref h, Availability, AvailabilityPercent, AvailabilityCount);
            h.Close(Tag.Div);
        }
        if (MenuItems is { Length: > 0 } items)
        {
            // the "..." menu at the top right of the cover: on hover and focus on a wide screen with a mouse, always on a phone
            h.Open(Tag.Div); h.Class("media-tools"u8);
            new Menu("media.menu", items) { AlignStart = false, Kind = ButtonKind.Neutral }.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    /// <summary>The cover as a post: the form lies where the link would (class <c>media-cover</c>), its one button fills it.</summary>
    private void WriteCoverPost(ref Html h, MediaPost post)
    {
        Form.Begin(ref h, post.Action, "media-cover");
        foreach (var f in post.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        h.Open(Tag.Button); h.Class("media-cover-key"u8); h.Set(Attr.Type, "submit"); h.AttrT(Attr.AriaLabel, CoverKey, ("title", title)); if (Corners || Started) h.AttrT(Attr.Title, CoverKey, ("title", title)); h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    /// <summary>The sign of an availability at the top left of the cover: a full green disc with a tick ("available"), a warm disc with a ring that is as full as the title is there, an arrow (downloading), a magnifier (searching), a clock (requested); it grows and shrinks
    /// with the cover, and on hover it widens into a pill with its words. Named for a screen reader. "Requestable" has no sign here: its key with the plus stands in the lower corner of the cover.</summary>
    internal static void WriteMark(ref Html h, MediaAvailability state, int? percent = null, (int Have, int Of)? count = null)
    {
        var (cls, icon, _) = MediaState.Look(state);
        h.Open(Tag.Span); h.Class("media-mark"u8); h.Class(cls); h.Set(Attr.Role, "img"); MediaState.Name(ref h, state, percent, count);
        h.Open(Tag.Span); h.Class("media-mark-ic"u8);
        WriteSign(ref h, state, icon, percent, count);
        h.Close(Tag.Span);
        // the words ("6 / 12") come out on hover and focus of the card, as the sign widens into a pill; a phone keeps the sign only
        h.Open(Tag.Span); h.Class("media-mark-words"u8); MediaState.Words(ref h, state, percent, count); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>What stands in the round sign of a state: the ring (partly there: the ring alone, its arc is the share; a download and a search: round their icon) and the icon. Shared with <see cref="MediaItem"/>.</summary>
    internal static void WriteSign(ref Html h, MediaAvailability state, string icon, int? percent, (int Have, int Of)? count)
    {
        var arc = MediaState.Arc(state, percent, count);
        if (arc >= 0) WriteRing(ref h, arc);
        if (state != MediaAvailability.Partial) Icon.WriteSmall(ref h, icon);
    }

    /// <summary>The ring of an availability sign: a track and an arc of <paramref name="arc"/> percent (0: the track only), written as markup of our own (numbers only), as the activity ring is. Shared with <see cref="MediaItem"/>.</summary>
    internal static void WriteRing(ref Html h, int arc)
    {
        var text = "<svg class=\"media-ring\" viewBox=\"-1 -1 38 38\" aria-hidden=\"true\"><circle class=\"media-ring-track\" cx=\"18\" cy=\"18\" r=\"15\"/>"
            + (arc > 0 ? "<circle class=\"media-ring-arc\" cx=\"18\" cy=\"18\" r=\"15\" pathLength=\"100\" stroke-dasharray=\"" + arc.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 100\" transform=\"rotate(-90 18 18)\"/>" : "") + "</svg>";
        h.Raw(System.Text.Encoding.ASCII.GetBytes(text));
    }

    /// <summary>The round key with a plus in the lower corner of the cover of a requestable title, as large as the heart: decoration over the cover (the cover link, when there is one, is what is tapped), named for a screen reader.</summary>
    private static void WritePlus(ref Html h)
    {
        h.Open(Tag.Span); h.Class("media-plus"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, "media.avail.requestable");
        h.Open(Tag.Span); Icon.WriteSmall(ref h, Ic.Plus); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>The round play key in the lower corner of the cover of a title that is there, as large as the heart; a started title has the sign in its foot line instead (decoration: the cover link is what is tapped and has the name). On a phone, where nothing hovers, it always shows; on a wide screen with a mouse it shows while the card is hovered or has focus.</summary>
    private void WritePlay(ref Html h)
    {
        h.Open(Tag.Span); h.Class("media-play"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Span); Icon.WriteSmall(ref h, OverlayIcon); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>The small round key in the lower corner of a card with <see cref="Corners"/> or <see cref="Started"/> (decoration: the cover is what is pressed and has the name): a plus for a request, else <see cref="OverlayIcon"/>.</summary>
    private void WriteCornerKey(ref Html h)
    {
        h.Open(Tag.Span); h.Class("media-key"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Span); Icon.WriteSmall(ref h, CoverKey == "media.cover.request" ? Ic.Plus : OverlayIcon); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    /// <summary>The heart toggle (a post form with one button): shared with <see cref="MediaItem"/>.</summary>
    internal static void WriteHeartForm(ref Html h, MediaHeart heart, string title, bool word = false)
    {
        h.Use("c/MediaHeart.css");
        Form.Begin(ref h, heart.Action, "media-heart");
        foreach (var f in heart.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, MediaHeart.Field); h.Set(Attr.Value, heart.On ? "false" : "true");
        h.Open(Tag.Button); if (word) ButtonLook.Classes(ref h, ButtonKind.Tonal, iconOnly: false, wide: false); else { ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: true, wide: false); h.Class("sm"u8); } h.Set(Attr.Type, "submit");
        var key = heart.On ? "media.unlike" : "media.like";
        h.AttrT(Attr.AriaLabel, key, ("title", title)); h.AttrT(Attr.Title, key, ("title", title)); h.Set(Attr.AriaPressed, heart.On ? "true" : "false");
        Icon.WriteSmall(ref h, Ic.HeartLine, "heart-off"); Icon.WriteSmall(ref h, "heart", "heart-on");        // a full heart is a favourite, a line is not one yet: aria-pressed shows one of them, so a script changes that word only
        if (word) h.T("media.favourite");
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    private void WriteMeta(ref Html h)
    {
        var langs = Languages is { Length: > 0 } ? Languages.Length > 2 ? Languages[..2] : Languages : null;
        if (When is null && Kind is null && ProgressText is null && Year is null && Genre is null && Language is null && langs is null) return;
        h.Open(Tag.Div); h.Class("media-meta"u8);
        if (When is not null) { h.Open(Tag.B); h.Class("media-when"u8); h.Text(When); h.Close(Tag.B); }
        h.Open(Tag.Span); h.Class("media-kind"u8);
        // the info line: the kind (a word, or a small icon with the word for a screen reader), the year, the genre, the languages; each later part has its dot in front. On a narrow card the genre drops out first, whole,
        // then the languages, then the year (container queries on the pill); the kind stays
        var before = false;
        var dot = Slim ? "" : "\u00b7 ";        // the compact card wraps its facts, so a dot would stand at the start of a line
        if (Kind is not null)
        {
            h.Open(Tag.Span);
            if (KindAsIcon) { h.Class("media-kindic"u8); Icon.WriteSmall(ref h, KindIcon); h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(Kind); h.Close(Tag.Span); }
            else h.Text(Kind);
            h.Close(Tag.Span);
            before = !KindAsIcon;       // no dot after an icon, as in a row (MediaItem)
        }
        if (ProgressText is not null) { h.Open(Tag.Span); h.Class("media-left"u8); h.Text((before ? dot : "") + ProgressText); h.Close(Tag.Span); before = true; }
        if (Year is not null) { h.Open(Tag.Span); h.Class("media-yr"u8); h.Text((before ? dot : "") + Year); h.Close(Tag.Span); before = true; }
        if (Genre is not null) { h.Open(Tag.Span); h.Class("media-genre"u8); h.Text((before ? dot : "") + Genre); h.Close(Tag.Span); before = true; }
        if (langs is not null)
        {
            h.Open(Tag.Span); h.Class("media-langs"u8);
            if (before && !Slim) h.Text("\u00b7 ");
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
