namespace Base.Ui;

/// <summary>
/// A row of <see cref="MediaCard"/>s under a title, with a link at the right ("See all"). The cards are ONE row that scrolls sideways at every width (the kit's <c>swipe</c>, with its soft edge): a category never becomes two rows.
/// At the right of the title stand the link and, with script, two round arrow buttons that scroll the row by a page (<c>MediaRow.js</c>; without script the row scrolls by hand and the buttons are not shown). The title is optional (a row without one is only the cards); it is words of the data (<see cref="Title"/>) or a text key (<see cref="TitleKey"/>); <see cref="AllHref"/> is the link, its words are <c>media.all</c> unless <see cref="AllKey"/> says otherwise.
/// </summary>
public sealed class MediaRow(params MediaCard[] cards) : IComponent
{
    public string? Title { get; init; }
    public string? TitleKey { get; init; }
    public string? AllHref { get; init; }
    public string AllKey { get; init; } = "media.all";

    /// <summary>The cards wrap into a grid instead of one sideways row (a full list page): the same cards and gaps. The default is the one row that scrolls sideways at every width.</summary>
    public bool Wrap { get; init; }

    /// <summary>The size of the cards as a step from 1 (small) to <see cref="MediaView.Steps"/> (large), from the page's <c>?size=N</c> (<see cref="MediaView.ReadSize"/>): the row gets the class <c>media-size-N</c>, which sets the card width (no style attribute). Null: the cards take the row's own columns.</summary>
    public int? Size { get; init; }

    /// <summary>The id of the inner list (1 to 80 characters of a-z, 0-9, dash, like <see cref="MediaCard.Id"/>), so a page can add rows with a <see cref="Pager"/> whose <see cref="Pager.Into"/> names it (which takes at most 40); null for none.</summary>
    public string? ListId { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        MediaCard.CheckId(ListId, nameof(ListId));
        if (Size is { } size && (size < 1 || size > MediaView.Steps)) throw new ArgumentOutOfRangeException(nameof(Size), "A size is a step from 1 to " + MediaView.Steps + ".");
        h.Use("c/MediaBack.js");        // the page notes where the person is, so a details page can go back to it
        h.Open(Tag.Section); h.Class("media-row"u8); h.Class("stack"u8); h.Class("s"u8);
        if (Size is { } step) { h.Class("sized"u8); h.Class(SizeClass[step - 1]); }
        if (Title is not null || TitleKey is not null || AllHref is not null)
        {
            h.Open(Tag.Div); h.Class("cluster"u8); h.Class("between"u8);
            h.Open(Tag.H2); h.Class("ct"u8); if (TitleKey is not null) h.T(TitleKey); else if (Title is not null) h.Text(Title); h.Close(Tag.H2);
            h.Open(Tag.Div); h.Class("cluster"u8); h.Class("media-row-tools"u8);
            if (AllHref is not null) { h.Open(Tag.A); h.Class("media-all"u8); h.Set(Attr.Href, AllHref); h.Open(Tag.Span); h.T(AllKey); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Right); h.Close(Tag.A); }
            if (!Wrap) { h.Use("c/MediaRow.js"); WriteArrow(ref h, "media.row.previous", Ic.Left, "-1"); WriteArrow(ref h, "media.row.next", Ic.Right, "1"); }
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        if (!Wrap) h.Use("c/Swipe.js");
        h.Open(Tag.Div); if (Wrap) h.Class("media-wrap"u8); else { h.Class("swipe"u8); h.Class("media-scroll"u8); }
        h.Open(Tag.Ul); h.Class("media-list"u8); if (ListId is not null) h.Set(Attr.Id, ListId);
        foreach (var c in cards) { h.Open(Tag.Li); c.Write(ref h); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        if (!Wrap) { h.Open(Tag.BSwipe); h.Close(Tag.BSwipe); }
        h.Close(Tag.Div);
        if (!Wrap) { h.Open(Tag.BRowScroll); h.Close(Tag.BRowScroll); }
        h.Close(Tag.Section);
    }

    internal static readonly string[] SizeClass = ["media-size-1", "media-size-2", "media-size-3", "media-size-4", "media-size-5", "media-size-6", "media-size-7"];

    // a round button that scrolls the row by a page; drawn from the first paint with script and not without (the row then scrolls by hand)
    private static void WriteArrow(ref Html h, string key, string icon, string step)
    {
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Quiet, iconOnly: true, wide: false); h.Class("media-arrow"u8); h.Set(Attr.Type, "button"); if (step == "-1") h.Flag(Attr.Disabled);     // the row starts at its beginning
        h.AttrT(Attr.AriaLabel, key); h.AttrT(Attr.Title, key); h.Set(Attr.Data("step"), step);
        Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }
}

/// <summary>One entry of a <see cref="RankList"/>: title, where it leads, the kind with its year and an optional poster.</summary>
public sealed record RankItem(string Title, string Href, string? Image = null, string? Kind = null, string? Year = null, string KindIcon = Ic.Video);

/// <summary>
/// "Top 10 today": a numbered list, each line the large rank number, a small poster, the title (the line's one link) and the kind with the year. The numbers come from the order (an ordered list, so a screen reader says them too);
/// the big digit is decoration. Two columns from 900 px.
/// </summary>
public sealed class RankList(string? titleKey, params RankItem[] items) : IComponent
{
    public string? Title { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Section); h.Class("media-ranks"u8); h.Class("stack"u8); h.Class("s"u8);
        if (titleKey is not null || Title is not null) { h.Open(Tag.H2); h.Class("ct"u8); if (titleKey is not null) h.T(titleKey); else h.Text(Title!); h.Close(Tag.H2); }
        h.Open(Tag.Ol); h.Class("media-rank-list"u8);
        var n = 0;
        foreach (var it in items)
        {
            n++;
            h.Open(Tag.Li); h.Class("media-card"u8); h.Class("ranked"u8);
            h.Open(Tag.Span); h.Class("media-rank"u8); h.Set(Attr.AriaHidden, "true"); h.Text(n.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span);
            h.Open(Tag.Div); h.Class("media-pic"u8);
            if (it.Image is not null) { h.Open(Tag.Img); h.Set(Attr.Src, it.Image); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Close(Tag.Img); }
            else Icon.Write(ref h, it.KindIcon);
            h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("media-body"u8);
            h.Open(Tag.H3); h.Class("media-title"u8); h.Open(Tag.A); h.Class("media-link"u8); h.Set(Attr.Href, it.Href); h.Text(it.Title); h.Close(Tag.A); h.Close(Tag.H3);
            if (it.Kind is not null || it.Year is not null)
            {
                h.Open(Tag.Div); h.Class("media-meta"u8); h.Open(Tag.Span); h.Class("media-kind"u8); Icon.WriteSmall(ref h, it.KindIcon);
                h.Open(Tag.Span); if (it.Kind is not null) h.Text(it.Kind); if (it.Kind is not null && it.Year is not null) h.Text(" \u00b7 "); if (it.Year is not null) h.Text(it.Year); h.Close(Tag.Span);
                h.Close(Tag.Span); h.Close(Tag.Div);
            }
            h.Close(Tag.Div);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
        h.Close(Tag.Section);
    }
}

/// <summary>The state symbol in front of a <see cref="MediaTag"/>: none, or one of the family's tones (in the library, accent, waiting, busy, quiet).</summary>
public enum MediaDot { None, Ok, Accent, Warn, Info, Quiet }

/// <summary>
/// One small glass pill of a details banner (<see cref="MediaHero.Tags"/>): <paramref name="Text"/>, optionally behind <paramref name="Lead"/> and an icon ("AniList" star "7,9"), optionally with a coloured <paramref name="Dot"/> in front ("Available 16 of 24"),
/// optionally a link (<paramref name="Href"/>). Words of the data; they are written escaped.
/// </summary>
public sealed record MediaTag(string Text, string? Lead = null, string? IconName = null, MediaDot Dot = MediaDot.None, string? Href = null);

/// <summary>The progress block INSIDE a details banner above the buttons: <paramref name="Title"/> in bold ("4 of 24 episodes seen"), <paramref name="Detail"/> quiet after it ("Next: S1 E5 ... - 15 min left") and a thin bar of <paramref name="Percent"/> (0 to 100).</summary>
public sealed record MediaHeroProgress(string Title, string? Detail, int Percent);

/// <summary>
/// The banner of a page: the kit's card with the title, a short text and buttons (the first the main one, the others secondary). With <see cref="Image"/> the picture is the banner's background behind the words (the kit's <c>--scrim-cover</c> darkens it so the words,
/// white on it in both schemes, stay legible); without a picture the banner is the plain card. Words of the data (title, text) are written escaped.
/// The start page's look: <see cref="Compact"/> (a lower banner, the title at most two lines), <see cref="Rating"/> and <see cref="Facts"/> (one line under the title, the star first), <see cref="Poster"/> (the cover at the right, turned a little and raised;
/// at the top right on a phone). The text may be empty: then there is no paragraph. A banner that is not compact is a details page's head: with a picture its scrim is strong under the text column (white words read on a bright picture) and fades out to the picture side;
/// With <see cref="Shot"/> and <see cref="Tone"/> (both or none, not together with <see cref="Image"/>) the ground is a gradient of one of the category colours and the picture stands at the right as a window, cut at the right and bottom edge; on a phone it lies dimmed behind the words like <see cref="Image"/>.
/// <see cref="Back"/> puts a glass pill with the arrow and the word "Back" inside the banner at the top left; on a phone (under 600 px) the poster is not drawn and the banner is lower, the text keeps all its lines.
/// </summary>
public sealed class MediaHero(string title, string text) : IComponent
{
    public string? Image { get; init; }

    /// <summary>A screenshot of the thing the banner is about (a path of this server), shown as a window at the right on the ground of <see cref="Tone"/>; null for none.</summary>
    public string? Shot { get; init; }

    /// <summary>A small picture (an app's icon) shown whole and about 160 px at the right of the ground of <see cref="Tone"/>, never stretched or cut; on a phone under the words. Not together with <see cref="Image"/> or <see cref="Shot"/>.</summary>
    public string? Mark { get; init; }

    /// <summary>The category colour of the ground behind <see cref="Shot"/>, 0 to 7 (<c>--cat-0</c> to <c>--cat-7</c>); set with <see cref="Shot"/> only.</summary>
    public int? Tone { get; init; }

    public LinkButton? Primary { get; init; }
    public LinkButton? Secondary { get; init; }

    /// <summary>A lower banner for a start page (about two poster widths high, a little lower on a phone) with the title at its size and at most two lines (three on a phone).</summary>
    public bool Compact { get; init; }

    /// <summary>The address of the glass pill with the arrow and "Back" at the top left INSIDE the banner, for a details page whose head is the banner (the page then writes no head of its own); null for none. Without script (or with no history) the pill follows this address (the app passes the list); with script, when the person came from exactly that address in one step (the pages note it in sessionStorage; base sends no referrer), it goes back in the history, so the list shows as it was at the same scroll place (<c>MediaBack.js</c>, loaded by the rows, the bar and the banner).</summary>
    public string? Back { get; init; }

    /// <summary>The way back stands in the banner from 900 px only: a page with <see cref="PageBody.Back"/> has it in the phone's bar already.</summary>
    public bool BackWideOnly { get; init; }

    /// <summary>The "⋮" of the banner (decision 956): the actions of the thing it is about that are not buttons (repair, remove), as a glass key at the top right; empty writes none.</summary>
    public MenuItem[] Menu { get; init; } = [];

    /// <summary>The "⋮" of <see cref="Menu"/> only from 900 px: for a page whose phone bar holds the same lines in its own "⋮" (<see cref="PageBody.HeadMenu"/>), so a phone shows one.</summary>
    public bool MenuWideOnly { get; init; }

    /// <summary>The address of the poster drawn at the right of the banner (decoration, empty alt: the buttons lead on); null for none.</summary>
    public string? Poster { get; init; }

    /// <summary>The rating shown first in the facts line behind a star ("7,9"); null for none.</summary>
    public string? Rating { get; init; }

    /// <summary>The details form: the facts as small glass pills (<see cref="MediaTag"/>) instead of the facts line (it then replaces <see cref="Rating"/> and <see cref="Facts"/>).</summary>
    public MediaTag[] Tags { get; init; } = [];

    /// <summary>The details form: the progress block inside the banner above the buttons; null for none.</summary>
    public MediaHeroProgress? Progress { get; init; }

    /// <summary>The facts of the work in one line after the rating ("Anime", "2026", "Action"), joined with a middle dot.</summary>
    public string[] Facts { get; init; } = [];

    /// <summary>More buttons after the second (a banner with more than two): the first is the main one, every other is a secondary.</summary>
    public LinkButton[] More { get; init; } = [];

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Shot is not null && Image is not null) throw new ArgumentException("A banner has a picture behind the words (Image) or a window (Shot), not both.", nameof(Shot));
        if (Mark is not null && (Shot is not null || Image is not null)) throw new ArgumentException("A banner has one picture: Image, Shot or Mark.", nameof(Mark));
        if ((Shot is null && Mark is null) != (Tone is null)) throw new ArgumentException("A window (Shot) or a mark stands on a ground (Tone): both or none.", nameof(Tone));
        if (Mark is not null && !Base.Service.RequestChecks.IsOwnImagePath(Mark)) throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(Mark));
        if (Tone is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(Tone), "A tone is a category colour from 0 to 7.");
        if (Shot is not null && !Base.Service.RequestChecks.IsOwnImagePath(Shot)) throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(Shot));
        var picture = Shot ?? Mark ?? Image;
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("media-hero"u8); if (picture is not null) h.Class("has-image"u8); if (Tone is { } tone) { h.Class("has-shot"u8); h.Class("tone-" + tone.ToString(System.Globalization.CultureInfo.InvariantCulture)); } if (Mark is not null) h.Class("has-mark"u8); if (Compact) h.Class("compact"u8); if (Back is not null) h.Class("has-back"u8); if (Menu.Length > 0) h.Class("has-menu"u8);
        if (picture is not null)
        {
            h.Open(Tag.Div); h.Class("media-bg"u8); h.Set(Attr.AriaHidden, "true");
            h.Open(Tag.Img); h.Set(Attr.Src, picture); h.Set(Attr.Alt, ""); h.Close(Tag.Img);
            h.Close(Tag.Div);
        }
        if (Back is not null)
        {
            h.Use("c/MediaBack.js");
            h.Open(Tag.Div); h.Class("media-hero-back"u8); if (BackWideOnly) h.Class("wide-only"u8);
            h.Open(Tag.BBack);
            new LinkButton(Back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }.Write(ref h);
            h.Close(Tag.BBack);
            h.Close(Tag.Div);
        }
        if (Menu.Length > 0)
        {
            h.Open(Tag.Div); h.Class("media-hero-more"u8); if (MenuWideOnly) h.Class("wide-only"u8);
            new Ui.Menu("shell.head_more", Menu).Write(ref h);
            h.Close(Tag.Div);
        }
        if (Poster is not null)
        {
            h.Open(Tag.Div); h.Class("media-hero-poster"u8); h.Set(Attr.AriaHidden, "true");
            h.Open(Tag.Img); h.Set(Attr.Src, Poster); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Close(Tag.Img);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("stack"u8);
        h.Open(Tag.H2); h.Class("h1"u8); h.Text(title); h.Close(Tag.H2);
        if (Tags.Length > 0) WriteTags(ref h);
        else if (Rating is not null || Facts.Length > 0)
        {
            h.Open(Tag.P); h.Class("media-facts"u8);
            if (Rating is not null) { h.Open(Tag.Span); h.Class("media-rating"u8); Icon.WriteSmall(ref h, Ic.Star); h.Open(Tag.Span); h.Text(Rating); h.Close(Tag.Span); h.Close(Tag.Span); }
            if (Facts.Length > 0) { h.Open(Tag.Span); h.Text((Rating is not null ? " \u00b7 " : "") + string.Join(" \u00b7 ", Facts)); h.Close(Tag.Span); }
            h.Close(Tag.P);
        }
        if (text.Length > 0) { h.Open(Tag.P); h.Text(text); h.Close(Tag.P); }
        if (Progress is { } pr)
        {
            if (pr.Percent < 0 || pr.Percent > 100) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
            h.Open(Tag.Div); h.Class("media-hero-progress"u8);
            h.Open(Tag.P); h.Open(Tag.B); h.Text(pr.Title); h.Close(Tag.B); if (pr.Detail is not null) { h.Open(Tag.Span); h.Text(pr.Detail); h.Close(Tag.Span); } h.Close(Tag.P);
            new Meter(pr.Percent, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
            h.Close(Tag.Div);
        }
        if (Primary is not null || Secondary is not null || More.Length > 0)
        {
            h.Open(Tag.Div); h.Class("cluster"u8); h.Class("media-actions"u8);
            Primary?.Write(ref h);
            Secondary?.Write(ref h);
            foreach (var b in More) b.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }

    private void WriteTags(ref Html h)
    {
        h.Open(Tag.Div); h.Class("media-tags"u8);
        foreach (var t in Tags)
        {
            var link = t.Href is not null;
            h.Open(link ? Tag.A : Tag.Span); h.Class("media-tag"u8); if (link) h.Set(Attr.Href, t.Href!);
            if (t.Dot != MediaDot.None)
            {
                // the symbol of the state in its tone, never a dot
                var (tone, symbol) = t.Dot switch { MediaDot.Ok => ("ok", Ic.CheckCircle), MediaDot.Accent => ("accent", Ic.Spark), MediaDot.Warn => ("warn", Ic.Alert), MediaDot.Info => ("info", Ic.Info), _ => ("quiet", Ic.Pause) };
                h.Open(Tag.I); h.Class("media-dot"u8); h.Class(tone); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, symbol); h.Close(Tag.I);
            }
            if (t.Lead is not null) h.Text(t.Lead + (t.IconName is null ? " " : ""));
            if (t.IconName is not null) Icon.WriteSmall(ref h, t.IconName);
            h.Text(t.Text);
            h.Close(link ? Tag.A : Tag.Span);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>The kinds of media of a <see cref="MediaKindBar"/>, with the words (<c>media.kind.*</c>) and an icon of the sprite each.</summary>
public enum MediaKind { Watch, AnimeManga, Read, Listen, Play }

/// <summary>
/// The bar of media kinds (Watch, Anime and manga, Read, Listen, Play) with icons: the kit's <see cref="Capsule"/> (links to places; the current one is the white key on the set-in track, and on a phone the bar scrolls sideways) with the kinds filled in.
/// <paramref name="hrefs"/> gives the address of each kind in the order of <see cref="MediaKind"/>; <paramref name="current"/> is the one the page shows.
/// </summary>
public sealed class MediaKindBar(MediaKind current, string[] hrefs) : IComponent
{
    private static readonly string[] Keys = ["media.kind.watch", "media.kind.anime", "media.kind.read", "media.kind.listen", "media.kind.play"];
    private static readonly string[] Icons = [Ic.Video, Ic.Star, Ic.Book, Ic.Headphones, Ic.Gamepad];

    public void Write(ref Html h)
    {
        if (hrefs.Length != Keys.Length) throw new ArgumentException("One address for each of the five kinds.", nameof(hrefs));
        var links = new NavLink[Keys.Length];
        for (var i = 0; i < links.Length; i++) links[i] = new NavLink(hrefs[i], Keys[i], i == (int)current, Icons[i]);
        new Capsule("media.kind.label", links).Write(ref h);
    }
}

/// <summary>The stylesheets of the media parts, served on their own: a page links them only when it shows one. The keys' looks stand with the button (Components/Button/MediaKeys.css).</summary>
internal static class MediaStyles
{
    public static void Use(ref Html h) { h.Use("c/Media.css"); h.Use("c/MediaKeys.css"); }
}
