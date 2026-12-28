namespace Base.Ui;

/// <summary>The state of an episode for the person: not seen yet, seen, or missing (not in the library).</summary>
public enum EpisodeState { New, Seen, Missing }

/// <summary>How an <see cref="EpisodeGrid"/> lays its tiles out: <see cref="Tiles"/> with a large picture on top (four to six to a row on a computer, 2 on a phone), <see cref="List"/> with the picture at the left and the words beside it (1 to a row at every width) or
/// <see cref="Rows"/>: no picture, one slim row each with its number, name and length (the tracks of an album, chapters), in two columns where there is room.</summary>
public enum EpisodeLayout { Tiles, List, Rows }

/// <summary>The word for "done" of an <see cref="EpisodeCard"/>: an episode is seen, a volume read, a track heard.</summary>
public enum EpisodeWord { Seen, Read, Heard }

/// <summary>The picture at the start of a media row: the still (16:9) or the poster (2:3) as a raised plate of <see cref="MediaCard"/> (class <c>media-pic</c>), or the quiet tile with the kind's icon. Decoration: the title stands next to it.</summary>
internal sealed class MediaStill(string? image, bool backdrop, string icon) : IComponent
{
    public MediaLoad Load { get; init; }
    public MediaSource[] Sources { get; init; } = [];
    public string Room { get; init; } = "122px";

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Div); h.Class("media-pic"u8); if (backdrop) h.Class("backdrop"u8); h.Set(Attr.AriaHidden, "true");
        if (image is not null) MediaPicture.Write(ref h, image, Load, Sources, Room, icon);
        else MediaPicture.Sign(ref h, icon);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The keys "Seen" and "Up to here" of an <see cref="EpisodeCard"/> tile: one small post form with labelled buttons (never an empty circle). On a computer they appear while the pointer is on the tile or the keyboard focus is in it; on a touch
/// screen they are not drawn, there the same actions stand on the page behind <see cref="EpisodeCard.SheetHref"/> (a tile without one shows them under its words). An episode not seen has "Seen" (<c>seen=true</c>) and with <see cref="UpTo"/>
/// "Up to here" (<c>seen=upto</c>); a seen one has "Not seen" (<c>seen=false</c>). The given hidden fields travel with the post.
/// </summary>
public sealed record EpisodeSeen(string Action, params (string Name, string Value)[] Fields)
{
    /// <summary>The name of the posted field.</summary>
    public const string Field = "seen";

    /// <summary>Also offer "Up to here": this episode and every one before it.</summary>
    public bool UpTo { get; init; }

    /// <summary>"Seen", "Read" or "Heard".</summary>
    public EpisodeWord Word { get; init; }

    /// <summary>The parts of the page to swap in place after the post, see <see cref="Swap"/>; null for a plain post.</summary>
    public IReadOnlyList<string>? SwapParts { get; init; }

    /// <summary>What the person asked for: true to mark as seen (alone or <see cref="WantedUpTo"/>), false to take the mark away.</summary>
    public static bool Wanted(FormData form) => form.Get(Field) is "true" or "upto";

    /// <summary>Whether the person asked for "Up to here".</summary>
    public static bool WantedUpTo(FormData form) => form.Get(Field) == "upto";

    /// <summary>The text key of the word: "Seen", or with <paramref name="undo"/> "Not seen".</summary>
    public static string TextKey(EpisodeWord word, bool undo = false) => (undo ? "media.episode.un" : "media.episode.") + word switch { EpisodeWord.Read => "read", EpisodeWord.Heard => "heard", _ => "seen" };

    /// <param name="formId">The id of the form, so the lines of the tile's menu can send it (<see cref="MenuItem.Submit"/>); null for none.</param>
    /// <param name="keys">False: the form alone, without keys of its own (a slim row has only its menu).</param>
    internal void Write(ref Html h, string name, bool seen, string? formId = null, bool keys = true)
    {
        var swap = Swap.Open(ref h, SwapParts);
        // the name stands on a box of its own: a form's first child is its hidden token, so nothing can be added to the form after it is begun
        h.Open(Tag.Div); h.Class(keys ? "episode-keys"u8 : "episode-form"u8); if (keys) { h.Set(Attr.Role, "group"); h.Set(Attr.AriaLabel, name); }
        Form.Begin(ref h, Action, "", formId);
        foreach (var f in Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        if (seen && keys) Key(ref h, TextKey(Word, undo: true), "false", Ic.X);
        else if (keys)
        {
            Key(ref h, TextKey(Word), "true", Ic.Check);
            if (UpTo) Key(ref h, "media.episode.up_to", "upto", Ic.CheckCircle);
        }
        h.Close(Tag.Form);
        h.Close(Tag.Div);
        if (swap) h.Close(Tag.BSwap);
    }

    private static void Key(ref Html h, string textKey, string value, string icon)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("cmp"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, Field); h.Set(Attr.Value, value);
        Icon.WriteSmall(ref h, icon); h.Open(Tag.Span); h.T(textKey); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }
}

/// <summary>
/// One episode as a line of a <see cref="RowList"/>: the kit's <see cref="ListRow"/> with the still as its lead, "S1 · F7 · title" as its name, the facts (length, air date: words of the page) as its second line, the state as a <see cref="Badge"/>
/// at the end and the progress as the kit's <see cref="Meter"/> under the facts. With <see cref="PlayHref"/> the whole row is the one link (it plays, or resumes at <see cref="ResumeAt"/>, which shows as words under the facts); without it
/// (a missing episode) the row is no link. Words of the data are written escaped.
/// </summary>
/// <param name="label">The number as the page writes it ("S1 · F7").</param>
/// <param name="title">The episode's title.</param>
public sealed class EpisodeCard(string label, string title) : IComponent
{
    public string? Image { get; init; }

    /// <summary>The line under the title ("42 min · 12 Dec 2026").</summary>
    public string? Facts { get; init; }
    public EpisodeState State { get; init; } = EpisodeState.New;

    /// <summary>Whole percent 0 to 100 of the bar under the facts; null for none (a bar is only for an episode that was started).</summary>
    public int? Progress { get; init; }

    /// <summary>Where the row leads: the player. Null for a row that leads nowhere.</summary>
    public string? PlayHref { get; init; }

    /// <summary>The place to resume at ("12:30"); the row then says "Resume 12:30", else "Play" when there is a <see cref="PlayHref"/>.</summary>
    public string? ResumeAt { get; init; }

    /// <summary>"S1 · F7 · title": the separator stands only between two words that are there (a book has no number: "Band 1" or the title alone, never "Band 1 ·").</summary>
    public string FullName => label.Length > 0 && title.Length > 0 ? label + " \u00b7 " + title : label.Length > 0 ? label : title;

    /// <summary>The tile form (in an <see cref="EpisodeGrid"/>): the labelled keys "Seen" and "Up to here"; null for none.</summary>
    public EpisodeSeen? SeenPost { get; init; }

    /// <summary>The tile form on a touch screen: the page about this episode (what it is about, its actions), opened as a sheet over the page. The picture still plays, the words lead here; a computer does not draw the link, the tile has the words and the keys there.</summary>
    public string? SheetHref { get; init; }

    /// <summary>The tile form: the episode the person is at. The words of the page ("15 min left"), written in the accent in the place of <see cref="Facts"/>; that alone says it, the tile has no frame.</summary>
    public string? HereText { get; init; }

    /// <summary>What the episode is about, in a few sentences: two lines in a tile, three in a row; a phone does not show it (it stands on the page of <see cref="SheetHref"/>).</summary>
    public string? Summary { get; init; }

    /// <summary>The air date as the page writes it ("12 Dec 2026"), after the facts; a phone does not show it.</summary>
    public string? Aired { get; init; }

    /// <summary>
    /// The lines of the "⋮" of the tile or row, at every width: play, seen, up to here, from the start, search, details. A line made with <see cref="MenuItem.Submit"/> sends the form of <see cref="SeenPost"/> (its hidden fields, its swap), so <see cref="Id"/> must be set.
    /// Null: the tile has no "⋮" of its own, on a touch screen the sign for <see cref="SheetHref"/> as before.
    /// </summary>
    public MenuItem[]? MenuItems { get; init; }

    /// <summary>The icon in the first column of a slim row that has no <see cref="Number"/> (a book, headphones: what an edition is); null: the play or read sign of one that opens.</summary>
    public string? KindIcon { get; init; }

    /// <summary>The number in the first column of a slim row (<see cref="EpisodeLayout.Rows"/>); null for none (a chapter whose name is its number).</summary>
    public string? Number { get; init; }

    /// <summary>What is there of the episode, as the round sign of a media card at the top left of the picture (the fresh green disc: available; a magnifier: searched for; a clock, a calendar), which widens into its words under the pointer; None for no sign.</summary>
    public MediaAvailability Availability { get; init; }

    /// <summary>The languages of its sound and its subtitles as the small flags of a media card, at the end of the facts; null for none.</summary>
    public LanguageFlag[]? Languages { get; init; }

    /// <summary>A class of the app's own on the tile or row, for an episode it counts apart: its rule sets <c>--seen-mark</c> and <c>--on-seen-mark</c>, the colour of the mark; null for none.</summary>
    public string? Class { get; init; }

    /// <summary>The id of the tile, so an address can lead to it (<c>#e12</c>); null for none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var state = State switch { EpisodeState.Seen => Badge.Ok("media.episode.seen"), EpisodeState.Missing => Badge.Gone("media.episode.missing"), _ => Badge.Info("media.episode.new") };
        new ListRow(new MediaStill(Image, true, Ic.Film), new Text(FullName), Facts is null ? null : new Text(Facts), state)
        {
            Href = PlayHref,
            Extra = [.. Progress is { } v ? new IComponent[] { new Meter(v, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" } } : [], new PlayWords(PlayHref is not null, ResumeAt)],
        }.Write(ref h);
    }

    /// <summary>The tile form for a grid: the still (16:9; the cover, upright, when <paramref name="poster"/>), number and title (the one link when there is a <see cref="PlayHref"/>, stretched over the tile), the facts with the air date (<see cref="HereText"/> in the accent for the
    /// current one), what it is about, and the bar of a started one: over the whole width under the picture, or in the column of the words in a row (<paramref name="side"/>). A seen one is quiet: a dimmed picture with a small tick. The keys of <see cref="SeenPost"/> come last.</summary>
    internal void WriteTile(ref Html h, bool poster = false, bool side = false)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css");
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var seen = State == EpisodeState.Seen;
        h.Open(Tag.Div); h.Class("episode-tile"u8); if (HereText is not null) h.Class("current"u8); if (seen) h.Class("seen"u8); if (State == EpisodeState.Missing) h.Class("missing"u8); if (Class is not null) h.Class(Class);
        if (Id is not null) h.Set(Attr.Id, Id);
        h.Open(Tag.Div); h.Class("episode-pic"u8);
        new MediaStill(Image, !poster, poster ? Ic.Book : Ic.Film).Write(ref h);
        // the picture plays too; the link a person tabs to and a screen reader hears is the title
        if (PlayHref is not null && MenuItems is not null) { h.Open(Tag.A); h.Class("episode-pic-link"u8); h.Set(Attr.Href, PlayHref); h.Set(Attr.Tabindex, "-1"); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.A); }
        if (PlayHref is not null) { h.Open(Tag.Span); h.Class("episode-play"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, poster ? Ic.Book : "play"); h.Close(Tag.Span); }      // the sign of the key the whole tile is: it answers the pointer, the link itself is the title
        // a row says in words beside the picture what is there and what is seen: nothing lies on it
        if (!side && Availability != MediaAvailability.None) { h.Open(Tag.Div); h.Class("media-corner"u8); MediaCard.WriteMark(ref h, Availability); h.Close(Tag.Div); }
        // the sign for seen is the key that changes it where the tile has its form: the disc of a seen one, a white key under the pointer on the others, in the same place
        var marks = SeenPost is not null && MenuItems is not null && FormId is not null;
        if (!side && marks) WriteSeenKey(ref h, seen);
        else if (!side && seen) SeenSign.Write(ref h, SeenPost?.Word ?? default, "episode-tick");
        h.Close(Tag.Div);
        if (!side) Bar(ref h);
        h.Open(Tag.Div); h.Class("episode-text"u8);
        var beside = MenuItems is { Length: > 0 } && !side;       // the "⋮" stands beside the name in a tile, at the end of a row
        if (beside) { h.Open(Tag.Div); h.Class("episode-name"u8); }
        h.Open(Tag.Strong);
        if (PlayHref is not null) { h.Open(Tag.A); h.Class("episode-link"u8); h.Set(Attr.Href, PlayHref); h.Text(FullName); h.Close(Tag.A); }
        else h.Text(FullName);
        h.Close(Tag.Strong);
        if (beside) { WriteMenu(ref h); h.Close(Tag.Div); }
        if (HereText is not null || Facts is not null || Aired is not null || Languages is { Length: > 0 })
        {
            h.Open(Tag.Span); h.Class("episode-facts"u8);
            if (HereText is not null) { h.Open(Tag.B); h.Class("episode-here"u8); h.Text(HereText); h.Close(Tag.B); }
            else if (Facts is not null) { h.Open(Tag.Span); h.Text(Facts); h.Close(Tag.Span); }
            if (Aired is not null) { h.Open(Tag.Span); h.Class("episode-date"u8); h.Text(Aired); h.Close(Tag.Span); }
            if (Languages is { Length: > 0 }) { h.Open(Tag.Span); h.Class("episode-langs"u8); new LanguageFlags(Languages).Write(ref h); h.Close(Tag.Span); }
            h.Close(Tag.Span);
        }
        if (side) Bar(ref h);
        if (Summary is not null) { h.Open(Tag.P); h.Class("episode-about"u8); h.Text(Summary); h.Close(Tag.P); }
        if (SheetHref is not null)
        {
            h.Use("c/DialogHost.js");
            h.Open(Tag.A); h.Class("episode-more"u8); h.Set(Attr.Href, SheetHref); h.Flag(Attr.DataDialog); h.AttrT(Attr.AriaLabel, "media.episode.about", ("title", FullName)); if (MenuItems is null) Icon.WriteSmall(ref h, Ic.More); h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        SeenPost?.Write(ref h, FullName, seen, MenuItems is null ? null : FormId, keys: !marks);
        if (side) { WriteActs(ref h); WriteMenu(ref h); }
        h.Close(Tag.Div);
    }

    // the round key at the lower end of the picture: it sends the form of the tile
    private void WriteSeenKey(ref Html h, bool seen)
    {
        var key = EpisodeSeen.TextKey(SeenPost!.Word, undo: seen);
        h.Open(Tag.Button); h.Class("episode-tick"u8); h.Class("seen-sign"u8); if (!seen) h.Class("open"u8);
        h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, FormId!); h.Set(Attr.NameOf, EpisodeSeen.Field); h.Set(Attr.Value, seen ? "false" : "true");
        h.AttrT(Attr.AriaLabel, key); h.AttrT(Attr.Title, key);
        Icon.WriteSmall(ref h, Ic.Check);
        h.Close(Tag.Button);
    }

    /// <summary>How many actions of a row a computer shows as keys.</summary>
    internal const int Acts = 3;

    /// <summary>A row on a computer has the room: the first lines of the menu stand under each other as keys at its end, in the place of the "⋮" (owner, 23 Dec). A phone draws the "⋮" alone.</summary>
    private void WriteActs(ref Html h)
    {
        if (MenuItems is not { Length: > 0 } lines) return;
        h.Open(Tag.Div); h.Class("episode-acts"u8); h.Set(Attr.Role, "group"); h.Set(Attr.AriaLabel, FullName);
        var n = 0;
        foreach (var x in lines)
        {
            if (n == Acts) break;
            if (x.TextKey is not { } key || (SheetHref is not null && x.Target == SheetHref)) continue;      // the sheet has what a row says already: it stays in the menu
            switch (x.Kind)
            {
                case MenuKind.Link: new LinkButton(x.Target!, key, ButtonKind.Neutral) { IconName = x.IconName, Mini = true, Dialog = x.Dialog }.Write(ref h); break;
                case MenuKind.Post: new PostButton(x.Target!, key) { Kind = ButtonKind.Neutral, IconName = x.IconName, Fields = x.Fields ?? [] }.Write(ref h); break;
                case MenuKind.Submit:
                    h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false); h.Class("sm"u8);
                    h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, x.FormId ?? FormId!); h.Set(Attr.NameOf, x.Name!); h.Set(Attr.Value, x.Value ?? "");
                    if (x.IconName is { } icon) Icon.WriteSmall(ref h, icon);
                    h.Open(Tag.Span); h.T(key); h.Close(Tag.Span);
                    h.Close(Tag.Button);
                    break;
                default: continue;
            }
            n++;
        }
        h.Close(Tag.Div);
    }

    private string? FormId => Id is null ? null : Id + "-f";

    private void WriteMenu(ref Html h)
    {
        if (MenuItems is not { Length: > 0 } lines) return;
        var own = new MenuItem[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            own[i] = lines[i];
            if (lines[i].Kind != MenuKind.Submit || lines[i].FormId is not null) continue;
            if (SeenPost is null || FormId is null) throw new InvalidOperationException("A line of the menu that sends the tile's form needs " + nameof(SeenPost) + " and " + nameof(Id) + ".");
            own[i] = lines[i] with { FormId = FormId };
        }
        h.Open(Tag.Div); h.Class("row-more"u8); h.Class("episode-menu"u8);      // row-more: the panel opens in the top layer, on a phone as a sheet
        new Menu("media.episode.menu", own) { KeyClasses = "sm", RowName = FullName }.Write(ref h);
        h.Close(Tag.Div);
    }

    /// <summary>The slim form (<see cref="EpisodeLayout.Rows"/>): number, name, what is left or the date, the length, the sign of one that is done, the "⋮"; the whole row is the link. The number gives way to the play sign under the pointer.</summary>
    internal void WriteRow(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css");
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var seen = State == EpisodeState.Seen;
        h.Open(Tag.Div); h.Class("episode-row"u8); if (HereText is not null) h.Class("current"u8); if (seen) h.Class("seen"u8); if (State == EpisodeState.Missing) h.Class("missing"u8); if (Class is not null) h.Class(Class);
        if (Id is not null) h.Set(Attr.Id, Id);
        h.Open(Tag.Span); h.Class("episode-no"u8); h.Set(Attr.AriaHidden, "true");
        if (Number is not null) { h.Open(Tag.B); h.Text(Number); h.Close(Tag.B); }
        if (Number is null && KindIcon is not null) Icon.WriteSmall(ref h, KindIcon);
        else if (PlayHref is not null) Icon.WriteSmall(ref h, SeenPost?.Word == EpisodeWord.Read ? Ic.Book : "play");
        h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("episode-text"u8);
        h.Open(Tag.Strong);
        var name = Number is not null && title.Length > 0 ? title : FullName;
        if (PlayHref is not null) { h.Open(Tag.A); h.Class("episode-link"u8); h.Set(Attr.Href, PlayHref); h.Text(name); h.Close(Tag.A); } else h.Text(name);
        h.Close(Tag.Strong);
        if (HereText is not null) { h.Open(Tag.B); h.Class("episode-here"u8); h.Text(HereText); h.Close(Tag.B); }
        h.Close(Tag.Div);
        if (Aired is not null) { h.Open(Tag.Span); h.Class("episode-date"u8); h.Text(Aired); h.Close(Tag.Span); }
        if (Facts is not null) { h.Open(Tag.Span); h.Class("episode-facts"u8); h.Text(Facts); h.Close(Tag.Span); }
        if (seen) SeenSign.Write(ref h, SeenPost?.Word ?? default, "small");
        WriteMenu(ref h);
        SeenPost?.Write(ref h, FullName, seen, FormId, keys: false);
        Bar(ref h);
        h.Close(Tag.Div);
    }

    private void Bar(ref Html h)
    {
        if (Progress is not { } p) return;
        h.Open(Tag.Div); h.Class("episode-bar"u8); new Meter(p, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h); h.Close(Tag.Div);
    }
}

/// <summary>
/// A grid of <see cref="EpisodeCard"/> tiles. <see cref="EpisodeLayout.Tiles"/>: a large picture on top (four to six to a row on a computer, 2 on a phone), under it number and title, length and date, two lines of what it is about; <see cref="EpisodeLayout.List"/>: the picture (220 px) at the left,
/// 1 to a row at every width, with three lines of it. The tiles of one row are equally high. With <see cref="Poster"/> (volumes, books, albums) the tiles are upright covers, 3 to a row on a phone up to 8 wide.
/// The same cards as in a <see cref="RowList"/> (the list form stays for other pages); here each is the tile form with its keys, and the current one (<see cref="EpisodeCard.HereText"/>) says so in the accent.
/// </summary>
public sealed class EpisodeGrid(params EpisodeCard[] cards) : IComponent
{
    /// <summary>Where the picture stands: on top (the default) or at the left. The page offers the switch (its own words, a query value).</summary>
    public EpisodeLayout Layout { get; init; }

    /// <summary>The picture is the upright cover (2:3) instead of the still (16:9): volumes, books, albums.</summary>
    public bool Poster { get; init; }

    /// <summary>The size of the pictures, 0 to 100, as the slider beside the switch stands (<see cref="MediaSizer.ForEpisodes"/>); the smaller they are, the fewer words stand beside them, so a row is as high as its picture. Null: the one size of before.</summary>
    public int? Size { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        MediaView.CheckSize(Size, nameof(Size));
        h.Open(Tag.Div); h.Class("episode-wrap"u8); if (Size is { } size) { h.Class("sized"u8); PercentClass.Write(ref h, size); }      // the columns follow the room the grid has (a container), not the window
        var rows = Layout == EpisodeLayout.Rows;
        h.Open(Tag.Ul); h.Class("episode-grid"u8); h.Class(rows ? "slim"u8 : Poster ? "posters"u8 : Layout == EpisodeLayout.List ? "pic-side"u8 : "pic-top"u8);     // own words: the kit has .tiles and .list
        foreach (var c in cards) { h.Open(Tag.Li); if (rows) c.WriteRow(ref h); else c.WriteTile(ref h, Poster, !Poster && Layout == EpisodeLayout.List); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
    }
}

/// <summary>The one sign for "seen", "read" or "heard" of a title, wherever it stands (an episode, a season, a track): a small raised disc in the accent with the relief tick (a done circle of the family; the green disc of a cover says "is there", not "seen").</summary>
internal static class SeenSign
{
    public static void Write(ref Html h, EpisodeWord word, string? cls = null, bool silent = false)
    {
        h.Open(Tag.Span); h.Class("seen-sign"u8); if (cls is not null) h.Class(cls);
        if (silent) h.Set(Attr.AriaHidden, "true"); else { h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, EpisodeSeen.TextKey(word)); }
        Icon.WriteSmall(ref h, Ic.Check);
        h.Close(Tag.Span);
    }
}

/// <summary>
/// One season of a <see cref="SeasonTabs"/>: where it leads, its name, and how far the person is: <paramref name="Done"/> of <paramref name="Of"/>. <paramref name="Short"/> is the name when there are many ("12"); <paramref name="Note"/> is said of one not begun
/// in the place of "New" ("13 episodes", "not here yet").
/// </summary>
public sealed record SeasonTab(string Href, string Name, bool Current, int Done, int Of, string? Short = null, string? Note = null)
{
    /// <summary>What is there of the season, as a small round sign at the corner of its plate: all of it, a part, looked for, loading, asked for; <see cref="MediaAvailability.Missing"/>, <see cref="MediaAvailability.Requestable"/> and <see cref="MediaAvailability.Upcoming"/> make the name faint instead. None: nothing is said.</summary>
    public MediaAvailability Availability { get; init; }
}

/// <summary>
/// The second level under the tabs of a title: a small plate for each season (or the volumes and the chapters, or the hundreds of a long season) with its name and how far the person is in it: the sign and "Seen", "3 / 12" with a thin bar, or "New". The chosen one is the
/// white raised key, all in ONE set-in track of one row that never wraps: it scrolls sideways (swipe, the wheel, a key at each end) and opens with the chosen one in view. More than <see cref="Many"/> become small numbered plates with the sign alone.
/// </summary>
public sealed class SeasonTabs(string labelKey, params SeasonTab[] items) : IComponent
{
    /// <summary>From more than this many on the plates are small: the number and its sign.</summary>
    public const int Many = 8;

    /// <summary>"Seen", "Read" or "Heard".</summary>
    public EpisodeWord Word { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css"); h.Use("c/Swipe.js");
        var many = items.Length > Many && items.All(x => x.Short is not null);
        h.Open(Tag.Div); h.Class("season-row"u8); if (many) h.Class("many"u8);
        if (many) { h.Open(Tag.Span); h.Class("season-word"u8); h.Set(Attr.AriaHidden, "true"); h.T(labelKey); h.Close(Tag.Span); }
        h.Open(Tag.Div); h.Class("season-track"u8);
        h.Open(Tag.Nav); h.Class("season-tabs"u8); h.Class("swipe"u8); if (many) h.Class("many"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var x in items)
        {
            if (x.Done < 0 || x.Of < 0 || x.Done > x.Of) throw new ArgumentOutOfRangeException(nameof(items), "How far a season is seen is 0 to its episodes.");
            var done = x.Of > 0 && x.Done == x.Of;
            var begun = !done && x.Done > 0;
            h.Open(Tag.A); h.Class("season-tab"u8); if (done) h.Class("done"u8); if (begun) h.Class("begun"u8); if (x.Availability is MediaAvailability.Missing or MediaAvailability.Requestable or MediaAvailability.Upcoming) h.Class("gone"u8); h.Set(Attr.Href, x.Href); if (x.Current) h.Set(Attr.AriaCurrent, "true");
            if (many) h.Set(Attr.Title, x.Name);
            h.Open(Tag.Strong);
            if (many) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(x.Name); h.Close(Tag.Span); h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true"); h.Text(x.Short!); h.Close(Tag.Span); }
            else h.Text(x.Name);
            h.Close(Tag.Strong);
            Mark(ref h, x.Availability);
            h.Open(Tag.Span); h.Class("season-state"u8);
            if (done) { SeenSign.Write(ref h, Word, "small", silent: true); h.Open(Tag.Span); if (many) h.Class("sr-only"u8); h.T(EpisodeSeen.TextKey(Word)); h.Close(Tag.Span); }
            else if (begun)
            {
                h.Open(Tag.Span); if (many) h.Class("sr-only"u8); h.Number(x.Done); h.Text(" / "); h.Number(x.Of); h.Close(Tag.Span);
                new Meter(x.Done, x.Of) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
            }
            else { h.Open(Tag.Span); if (many) h.Class("sr-only"u8); if (x.Note is not null) h.Text(x.Note); else h.T("media.episode.new"); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
        h.Close(Tag.Nav);
        new RowEnds("media.row.previous", "media.row.next").Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Mark(ref Html h, MediaAvailability state)
    {
        var (sign, say, icon) = state switch
        {
            MediaAvailability.Have => ("have", "media.avail.have", Ic.Check),
            MediaAvailability.Partial => ("partial", "media.avail.part", (string?)null),
            MediaAvailability.Searching => ("searching", "media.avail.searching", Ic.Search),
            MediaAvailability.Downloading => ("searching", "media.avail.downloading", Ic.ArrowDown),
            MediaAvailability.Requested => ("asked", "media.avail.requested", Ic.Clock),
            _ => (null, "", null),
        };
        if (sign is null) return;
        h.Open(Tag.Span); h.Class("season-mark"u8); h.Class(sign); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, say); h.AttrT(Attr.Title, say);
        if (icon is not null) Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Span);
    }
}

/// <summary>
/// The head of a long <see cref="EpisodeGrid"/>: the choice of the season (<see cref="Chips"/>) at the left and the switch of the view (a <see cref="Capsule"/>: tiles or list) at the right, in one row on a computer. It stays at the top of the window while the list scrolls under it.
/// </summary>
/// <param name="choice">The seasons, or the blocks of a very long one; null for none.</param>
/// <param name="view">The switch of the view; null for none (covers have one form).</param>
public sealed class EpisodeHead(Chips? choice, Capsule? view) : IComponent
{
    /// <summary>A second choice under the first (the hundreds of a long season); null for none.</summary>
    public Chips? Blocks { get; init; }

    /// <summary>The seasons (or volumes and chapters) with how far the person is in each, in the place of plain chips; null for none.</summary>
    public SeasonTabs? Seasons { get; init; }

    /// <summary>The hundreds of a long season with how far the person is in each, under <see cref="Seasons"/>; null for none.</summary>
    public SeasonTabs? Parts { get; init; }

    /// <summary>The size of the pictures (<see cref="MediaSizer.ForEpisodes"/>), beside the switch where there is room; null for none.</summary>
    public MediaSizer? Sizer { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css");
        if (choice is null && view is null && Sizer is null && Blocks is null && Seasons is null && Parts is null) return;
        h.Open(Tag.Div); h.Class("episode-head"u8);
        if (choice is not null || Blocks is not null || Seasons is not null || Parts is not null) { h.Open(Tag.Div); h.Class("episode-choice"u8); Seasons?.Write(ref h); choice?.Write(ref h); Parts?.Write(ref h); Blocks?.Write(ref h); h.Close(Tag.Div); }
        Sizer?.Write(ref h);
        view?.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>"Play" or "Resume 12:30" with the play icon, in the quiet words of a media card's kind line (the classes of <see cref="MediaCard"/>); nothing when the row leads nowhere.</summary>
internal sealed class PlayWords(bool on, string? at) : IComponent
{
    public void Write(ref Html h)
    {
        if (!on) return;
        h.Open(Tag.Span); h.Class("media-meta"u8); h.Open(Tag.Span); h.Class("media-kind"u8);
        Icon.WriteSmall(ref h, "play");
        h.Open(Tag.Span); if (at is null) h.T("media.play"); else h.T("media.resume", ("at", at)); h.Close(Tag.Span);
        h.Close(Tag.Span); h.Close(Tag.Span);
    }
}

/// <summary>
/// The way back to what a person was in the middle of (a book, a series) as a line of a <see cref="RowList"/>: the kit's <see cref="ListRow"/> with the poster as its lead, the title, the unit ("Band 16", "S3 F1") as its second line,
/// the progress as the kit's <see cref="Meter"/>, the one link "Continue" under them (the row itself is no link, so the small menu beside it is a separate control) and the kit's <see cref="Menu"/> ("Mark as read", "Remove from the row").
/// </summary>
public sealed class ContinueReading(string title, string href) : IComponent
{
    public string? Image { get; init; }
    public string KindIcon { get; init; } = Ic.Book;

    /// <summary>Where the person is: "Band 16", "S3 F1".</summary>
    public string? Unit { get; init; }

    /// <summary>Whole percent 0 to 100; null for no bar.</summary>
    public int? Progress { get; init; }

    /// <summary>The lines of the small menu; null for none.</summary>
    public MenuItem[]? MenuItems { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var go = new LinkButton(href, "media.continue", true) { IconName = "play", Mini = true };
        IComponent[] end = MenuItems is { } items ? [new Menu("media.menu", items)] : [];
        new ListRow(new MediaStill(Image, false, KindIcon), new Text(title), Unit is null ? null : new Text(Unit), end)
        {
            Extra = [.. Progress is { } v ? new IComponent[] { new Meter(v, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" } } : [], go],
        }.Write(ref h);
    }
}
