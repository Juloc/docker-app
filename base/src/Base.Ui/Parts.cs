namespace Base.Ui;

/// <summary>The kind of a <see cref="Notice"/>: a quiet note, a success, a warning, a problem (announced at once).</summary>
public enum NoticeKind { Info, Ok, Warn, Danger }

/// <summary>
/// A message that stays in the page, in the markup of <c>notice()</c> of 0.x. Made with a name: <c>Notice.Info(...)</c>, <c>Notice.Ok(...)</c>, <c>Notice.Warn(...)</c>, <c>Notice.Danger(...)</c>, each with content or with the text key of one line;
/// a danger notice is announced at once (<c>role="alert"</c>). The icon follows the kind (info, check, alert).
/// </summary>
public sealed class Notice : IComponent
{
    private readonly string _kind;
    private readonly IComponent[] _content;
    private readonly IComponent? _title, _detail, _action;       // only the state line (State) has them; _title says that it is one

    private Notice(NoticeKind kind, IComponent title, IComponent? detail, IComponent? action) : this(kind, []) { _title = title; _detail = detail; _action = action; }

    /// <summary>The old way: <paramref name="kind"/> is <c>danger</c>, <c>warn</c>, <c>ok</c> or empty (<c>info</c> is the same).</summary>
    // the old call: Use Notice.Info(...), Notice.Ok(...), Notice.Warn(...) or Notice.Danger(...) (UI layer step 5). Not [Obsolete] yet, since the apps treat warnings as errors; it gets the attribute once they have moved
    public Notice(string kind, params IComponent[] content) { _kind = kind; _content = content; }

    public Notice(NoticeKind kind, params IComponent[] content)
    {
        _kind = kind switch { NoticeKind.Info => "", NoticeKind.Ok => "ok", NoticeKind.Warn => "warn", NoticeKind.Danger => "danger", _ => throw new ArgumentOutOfRangeException(nameof(kind)) };
        _content = content;
    }

    public static Notice Info(params IComponent[] content) => new(NoticeKind.Info, content);
    public static Notice Ok(params IComponent[] content) => new(NoticeKind.Ok, content);
    public static Notice Warn(params IComponent[] content) => new(NoticeKind.Warn, content);
    public static Notice Danger(params IComponent[] content) => new(NoticeKind.Danger, content);

    /// <summary>A notice of one line: the text of this key.</summary>
    public static Notice Info(string textKey) => new(NoticeKind.Info, new T(textKey));
    public static Notice Ok(string textKey) => new(NoticeKind.Ok, new T(textKey));
    public static Notice Warn(string textKey) => new(NoticeKind.Warn, new T(textKey));
    public static Notice Danger(string textKey) => new(NoticeKind.Danger, new T(textKey));

    /// <summary>
    /// The state of a whole page in one wide line under its title (decision 974): good or bad, one bold sentence, a quiet addition and at most one button (<paramref name="action"/>: a <see cref="Form"/> with its button, or a <see cref="LinkButton"/>).
    /// <paramref name="kind"/> is <c>Ok</c>, <c>Warn</c> or <c>Danger</c> (another throws); icon, tone and role are those of the kind. A ready text of the data is <c>new Text(value)</c>, encoded; words in a text are <c>new Say(key, ...)</c>.
    /// </summary>
    public static Notice State(NoticeKind kind, IComponent title, IComponent? detail = null, IComponent? action = null)
    {
        if (kind is not (NoticeKind.Ok or NoticeKind.Warn or NoticeKind.Danger)) throw new ArgumentOutOfRangeException(nameof(kind), "A state is Ok, Warn or Danger.");
        return new Notice(kind, title ?? throw new ArgumentNullException(nameof(title)), detail, action);
    }

    /// <summary>The same with text keys.</summary>
    public static Notice State(NoticeKind kind, string titleKey, string? detailKey = null, IComponent? action = null) =>
        State(kind, new T(titleKey), detailKey is null ? null : new T(detailKey), action);

    /// <summary>An icon of the one icon file in place of the one of the kind (a shield for "this still comes through", a clock for "this waits").</summary>
    public string? IconName { get; init; }

    public void Write(ref Html h)
    {
        var kind = _kind;
        var quiet = kind.Length == 0 || kind == "info";
        if (_title is not null) h.Use("c/NoticeState.css");
        h.Open(Tag.Div); h.Class("notice"u8); if (!quiet) h.Class(kind); if (_title is not null) h.Class("notice-state"u8); h.Set(Attr.Role, kind == "danger" ? "alert" : "note");
        Icon.WriteSmall(ref h, IconName ?? kind switch { "ok" => Ic.CheckCircle, "warn" or "danger" => Ic.Alert, _ => Ic.Info });
        h.Open(Tag.Div); h.Class("notice-text"u8);
        foreach (var c in _content) c.Write(ref h);
        if (_title is not null)
        {
            h.Open(Tag.B); h.Class("notice-say"u8); _title.Write(ref h); h.Close(Tag.B);
            if (_detail is not null) { h.Text(" "); h.Open(Tag.Span); h.Class("notice-more"u8); _detail.Write(ref h); h.Close(Tag.Span); }
        }
        h.Close(Tag.Div);
        if (_action is not null) { h.Open(Tag.Div); h.Class("notice-act"u8); _action.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Div);
    }
}

/// <summary>The kind of a <see cref="Badge"/>, the names of the Family Design: a label (<c>Neutral</c>, no icon), <c>Ok</c>, <c>Wait</c> (the colour), <c>Danger</c>, <c>Gone</c> (amber), <c>No</c> (quiet, a pause) and <c>Fail</c>, <c>Info</c>.</summary>
public enum BadgeKind { Neutral, Ok, Wait, Danger, Gone, No, Fail, Info }

/// <summary>
/// A small label with a state (<c>badge</c> of 0.x), a tag with a coloured dot. Made with a name: <c>Badge.Ok(key)</c>, <c>Badge.Wait(key)</c>, <c>Badge.Danger(key)</c>, <c>Badge.Gone(key)</c> (amber), <c>Badge.No(key)</c> (quiet), <c>Badge.Fail(key)</c>,
/// <c>Badge.Info(key)</c>, <c>Badge.Neutral(key)</c> (a label without a state) or <c>Badge.Category(key, "cat-3")</c> (a category colour). A word from data ("VPN · NL") is <c>Badge.OfText(text, kind)</c>. The kinds of 0.x as text: <c>accent</c> is wait, <c>warn</c> is gone, empty and <c>tertiary</c> are neutral.
/// </summary>
public sealed class Badge : IComponent
{
    private readonly string? _textKey;
    private readonly string _kind;
    private readonly string? _text;

    /// <summary>The old way: <paramref name="kind"/> is <c>ok</c>, <c>warn</c>, <c>danger</c>, <c>accent</c>, <c>tertiary</c>, one of the names of <see cref="BadgeKind"/> in lower case, or empty.</summary>
    // the old call: Use Badge.Ok(key), Badge.Wait(key), Badge.Danger(key), Badge.Gone(key), Badge.No(key), Badge.Fail(key), Badge.Info(key) or Badge.Neutral(key) (UI layer step 5). Not [Obsolete] yet, since the apps treat warnings as errors; it gets the attribute once they have moved
    public Badge(string textKey, string kind = "") { _textKey = textKey; _kind = kind; }

    public Badge(string textKey, BadgeKind kind) { _textKey = textKey; _kind = Name(kind); }

    private Badge(string textKey, string kind, bool _) { _textKey = textKey; _kind = kind; }

    private Badge(string? textKey, string? text, string kind) { _textKey = textKey; _text = text; _kind = kind; }

    private bool _soft;

    /// <summary>A badge with a ready text (a fact of the page such as "VPN · NL", encoded when written) instead of a text key; the kind keeps its tone and icon.</summary>
    public static Badge OfText(string text, BadgeKind kind = BadgeKind.Neutral) => new(null, text ?? throw new ArgumentNullException(nameof(text)), Name(kind));

    /// <summary>A badge whose words are a part (a count with its noun, "valid until" with a <c>time</c>, a name in fixed width): the same tag, tone and icon of the kind around it.</summary>
    public static Badge Of(IComponent content, BadgeKind kind = BadgeKind.Neutral) => new(null, null, Name(kind)) { Content = content ?? throw new ArgumentNullException(nameof(content)) };

    public static Badge Neutral(string textKey) => new(textKey, BadgeKind.Neutral);
    public static Badge Ok(string textKey) => new(textKey, BadgeKind.Ok);
    public static Badge Wait(string textKey) => new(textKey, BadgeKind.Wait);
    public static Badge Danger(string textKey) => new(textKey, BadgeKind.Danger);
    public static Badge Gone(string textKey) => new(textKey, BadgeKind.Gone);
    public static Badge No(string textKey) => new(textKey, BadgeKind.No);
    public static Badge Fail(string textKey) => new(textKey, BadgeKind.Fail);
    public static Badge Info(string textKey) => new(textKey, BadgeKind.Info);

    /// <summary>A badge in a category colour: <paramref name="cat"/> is <c>cat-0</c> to <c>cat-9</c> (<see cref="PartWords.CategoryClass"/>); another name throws.</summary>
    public static Badge Category(string textKey, string cat)
    {
        if (Array.IndexOf(PartWords.CategoryClass, cat) < 0) throw new ArgumentException("A category colour is cat-0 to cat-9.", nameof(cat));
        return new Badge(textKey, cat, true);
    }

    /// <summary>
    /// A small chip in a category colour whose words come from data (a person's own label such as "Home"; encoded when written): <paramref name="cat"/> is any whole number, taken modulo ten like <see cref="CategoryText"/> (the part of a page; CategoryText is the writer of a table cell).
    /// It is a <see cref="Category"/> badge with the soft tint of the colour (<c>cat-soft</c>), so the text stays readable; the words say it, the colour only helps.
    /// </summary>
    public static Badge OfCategory(string text, int cat) =>
        new(null, text ?? throw new ArgumentNullException(nameof(text)), PartWords.Category(cat)) { _soft = true };

    private static string Name(BadgeKind kind) => kind switch
    {
        BadgeKind.Neutral => "", BadgeKind.Ok => "ok", BadgeKind.Wait => "wait", BadgeKind.Danger => "danger", BadgeKind.Gone => "gone",
        BadgeKind.No => "no", BadgeKind.Fail => "fail", BadgeKind.Info => "info", _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>An icon of the one icon file instead of the one of the kind (decision 422); the empty text takes the icon away (the word and the tone stay).</summary>
    public string? IconName { get; init; }

    /// <summary>The same width as every badge of its kind (decision 422), for the base's own suggestion card; no app used it (decision 1139).</summary>
    internal bool Fixed { get; init; }

    private IComponent? Content { get; init; }

    public void Write(ref Html h)
    {
        if (Content is null) { Write(ref h, _textKey, _text, _kind, IconName, Fixed, soft: _soft); return; }
        h.Gap();
        h.Open(Tag.Span); h.Class("badge"u8); h.Class(ClassOf(_kind)); if (Fixed) h.Class("fixed"u8);
        if ((IconName ?? IconOf(_kind)) is { Length: > 0 } name) Icon.WriteSmall(ref h, name);
        Content.Write(ref h);
        h.Close(Tag.Span);
        h.Gap();
    }

    /// <summary>The class of a kind: the names of 0.x become those of the Family Design (accent is wait, warn is gone, none and tertiary are no).</summary>
    public static string ClassOf(string kind) => kind switch { "" or "tertiary" => "no", "accent" => "wait", "warn" => "gone", _ => kind };

    /// <summary>
    /// The icon a kind has by itself (decision 422, KIT-05): a state is never a colour alone. A neutral badge (no kind, or <c>tertiary</c>) has none, it is a label, not a state; a kind that is not a state (a category colour) has none either.
    /// </summary>
    public static string? IconOf(string kind) => kind switch
    {
        "ok" => Ic.CheckCircle,
        "warn" or "gone" => Ic.Alert,
        "danger" or "fail" => Ic.XCircle,
        "accent" or "wait" => Ic.Clock,
        "no" => Ic.Pause,
        "info" => Ic.Info,
        _ => null,
    };

    /// <summary>Straight into the writer, for a cell of a row.</summary>
    public static void Write(ref Html h, string textKey, BadgeKind kind, string? icon = null, bool fixedWidth = false) => Write(ref h, textKey, Name(kind), icon, fixedWidth);

    /// <summary>Straight into the writer, for a cell of a row; the kind as text (the names of 0.x too). Stays: a cell often picks its kind from a value.</summary>
    public static void Write(ref Html h, string textKey, string kind, string? icon = null, bool fixedWidth = false) => Write(ref h, textKey, null, kind, icon, fixedWidth);

    /// <summary>Straight into the writer, for a cell of a row: a badge with a ready text (data of the page, encoded when written) instead of a text key.</summary>
    public static void Text(ref Html h, string text, string kind, string? icon = null) => Write(ref h, null, text ?? throw new ArgumentNullException(nameof(text)), kind, icon, false);

    /// <summary>A category badge with a ready text in the soft tint of its colour (<c>cat-soft</c>, no dot); <paramref name="cat"/> is any whole number (taken modulo ten); a guessed category is italic.</summary>
    public static void CategoryText(ref Html h, string text, int cat, bool guess = false) => Write(ref h, null, text ?? throw new ArgumentNullException(nameof(text)), PartWords.Category(cat), null, false, guess, true);

    /// <summary>The warn tone (<c>badge warn</c>) with a chosen icon, for the tags of the update parts: no <see cref="BadgeKind"/> writes this class (the <c>warn</c> of 0.x is <c>gone</c>), and no other badge changes.</summary>
    internal static void WarnTone(ref Html h, string textKey, string icon) => Tagged(ref h, "warn", icon, textKey, false);

    /// <summary>A tag of an update part with a chosen tone class and icon; <paramref name="titled"/> gives it its word as the tooltip.</summary>
    internal static void Tagged(ref Html h, string tone, string icon, string textKey, bool titled)
    {
        h.Gap();
        h.Open(Tag.Span); h.Class("badge"u8); h.Class(tone); if (titled) h.AttrT(Attr.Title, textKey);
        Icon.WriteSmall(ref h, icon);
        h.T(textKey);
        h.Close(Tag.Span);
        h.Gap();
    }

    /// <summary>A large tag (<c>badge lg</c>) with a chosen icon, for the facts of an updates page (<see cref="UpdateFacts"/>); <paramref name="n"/> fills <c>{n}</c> of the words.</summary>
    internal static void Large(ref Html h, string tone, string icon, string textKey, int? n)
    {
        h.Gap();
        h.Open(Tag.Span); h.Class("badge"u8); h.Class("lg"u8); h.Class(tone);
        Icon.Write(ref h, icon);
        if (n is { } count) h.T(textKey, ("n", count)); else h.T(textKey);
        h.Close(Tag.Span);
        h.Gap();
    }

    private static void Write(ref Html h, string? textKey, string? text, string kind, string? icon, bool fixedWidth, bool guess = false, bool soft = false)
    {
        h.Gap();
        h.Open(Tag.Span); h.Class("badge"u8); h.Class(ClassOf(kind)); if (soft) h.Class("cat-soft"u8); if (fixedWidth) h.Class("fixed"u8); if (guess) h.Class("guess"u8);
        var name = icon ?? IconOf(kind);
        if (!string.IsNullOrEmpty(name)) Icon.WriteSmall(ref h, name);
        PartWords.Put(ref h, textKey, text);
        h.Close(Tag.Span);
        h.Gap();
    }
}

/// <summary>
/// The (i) beside a field and its help in a popover (UI-RULES D7, decision 433; taken over from the To-Do app, CODE-07): what a field would otherwise explain in a line under it. A popover of the platform: it opens on a
/// press (also without script), closes on a press elsewhere or Esc, and stands under the button, right edges together. <paramref name="id"/> is unique on the page.
/// </summary>
public sealed class InfoTip(string id, string textKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("info-tip-btn"u8); h.Set(Attr.Type, "button");
        h.Set(Attr.PopoverTarget, id); h.AttrT(Attr.AriaLabel, "infotip.label"); h.AttrT(Attr.Title, "infotip.label");
        Icon.Write(ref h, Ic.Info);
        h.Close(Tag.Button);
        h.Open(Tag.Div); h.Class("info-tip"u8); h.Set(Attr.Id, id); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "tooltip");
        h.T(textKey);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The state of an entry in a list as a soft tag with an icon (decision 397): <c>ok</c> (check in a circle), <c>warn</c> (alert), <c>blocked</c> (lock, danger), <c>hidden</c> (eye crossed, quiet) or <c>waiting</c> (clock).
/// It is a <see cref="Badge"/> with an icon in it (no dot), so the colour is never the only sign; the colours are the badge's, from the tokens. The words default to <c>state.&lt;state&gt;</c>;
/// <see cref="TextKey"/> or <see cref="Text"/> replace them, <see cref="Icon"/> replaces the icon. A number or a different shape of state is a <see cref="Badge"/> or a <see cref="StateChip"/>.
/// </summary>
public sealed class StateTag(string state) : IComponent
{
    /// <summary>A text key for the words, instead of <c>state.&lt;state&gt;</c>.</summary>
    public string? TextKey { get; init; }

    /// <summary>The words as they are (a fact of the page, written encoded), instead of a key.</summary>
    public string? Text { get; init; }

    /// <summary>An icon of the one icon file, instead of the default of the state.</summary>
    public string? Icon { get; init; }

    /// <summary>Every tag has the same width, so a column of tags is even (decision 422).</summary>
    public bool Fixed { get; init; }

    private static (string Kind, string Icon) Of(string state) => state switch
    {
        "ok" => ("ok", Ic.CheckCircle),
        "warn" => ("gone", Ic.Alert),
        "blocked" => ("danger", Ic.Lock),
        "hidden" => ("no", Ic.EyeOff),
        "waiting" => ("wait", Ic.Clock),
        _ => throw new ArgumentException("A state tag has no state '" + state + "' (ok, warn, blocked, hidden or waiting).", nameof(state)),
    };

    public void Write(ref Html h) => Write(ref h, state, TextKey, Text, Icon, Fixed);

    /// <summary>
    /// The tag straight into the writer, for a cell of a table (a <c>static</c> lambda makes no object per row, decision 424): <c>StateTag.Write(ref h, "ok", "items.state.done")</c>. Every tag has the same width by default, so a column of them is even
    /// (A8); the state is a word with an icon in a column of its own, never only a dot (C2).
    /// </summary>
    public static void Write(ref Html h, string state, string? textKey = null, string? text = null, string? icon = null, bool even = true)
    {
        var (kind, defaultIcon) = Of(state);
        h.Gap();
        h.Open(Tag.Span); h.Class("badge"u8); h.Class(kind); if (even) h.Class("fixed"u8);
        Base.Ui.Icon.WriteSmall(ref h, icon ?? defaultIcon);
        if (text is not null) h.Text(text); else h.T(textKey ?? "state." + state);
        h.Close(Tag.Span);
        h.Gap();
    }
}

/// <summary>
/// What a list or a page shows when there is nothing yet: says what belongs here and offers the first step as a link (LIST-02, <c>emptyState()</c> of 0.x). Without an
/// <paramref name="actionHref"/> there is no button (a viewer who may not write has no first step).
/// </summary>
public sealed class EmptyState(string icon, string titleKey, string? textKey = null, string? actionHref = null, string? actionKey = null, string actionIcon = Ic.Plus) : IComponent
{
    /// <summary>The first step opens as a dialog over the page, as the same button in the page head does (decision 525), and stays a link to its own page without script.</summary>
    public bool Dialog { get; init; }

    /// <summary>The smaller size for a small place (a chart, a feed, a day, a spark): less room, a smaller mark and words, no frame; the title is a paragraph, not a heading, so the page's outline stays as it was (decision 810).</summary>
    public bool Compact { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("empty"u8); if (Compact) h.Class("compact"u8);
        h.Open(Tag.Div); h.Class("empty-mark"u8); Icon.Write(ref h, icon); h.Close(Tag.Div);
        if (Compact) { h.Open(Tag.P); h.Class("empty-title"u8); h.T(titleKey); h.Close(Tag.P); }
        else { h.Open(Tag.H2); h.Class("empty-title"u8); h.T(titleKey); h.Close(Tag.H2); }
        if (textKey is not null) { h.Open(Tag.P); h.Class("empty-text"u8); h.T(textKey); h.Close(Tag.P); }
        if (actionHref is not null && actionKey is not null)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("go"u8); h.Set(Attr.Href, actionHref);
            if (Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
            Icon.WriteSmall(ref h, actionIcon); h.T(actionKey);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// What a list says when a search or filter finds nothing: one calm line "No matches" and, when the list has an address without the filters, the button "Reset filters" (a link to that address). It stands in the body of the list
/// under the bar that stays; it is the compact <see cref="EmptyState"/>, so a list that is empty with no filter says its own empty state and never this.
/// </summary>
public sealed class NoMatches(string? resetHref) : IComponent
{
    public void Write(ref Html h) => new EmptyState(Ic.Search, "table.no_matches", null, resetHref, resetHref is null ? null : "table.reset_filters", Ic.X) { Compact = true }.Write(ref h);
}

/// <summary>
/// A card (<c>section.card</c>) with an optional title, its children stacked. <see cref="Flush"/> takes the padding away (a table or a list inside). <see cref="Variant"/> names this card's own look
/// (<see cref="CardVariant"/>, written as the class <c>v-flat</c> and so on, decision 387); null leaves it to the app's default (<c>data-cards</c> on the page).
/// </summary>
public sealed class Card(string? titleKey, params IComponent[] children) : IComponent
{
    public bool Flush { get; init; }

    /// <summary>A part written beside the title, at the end of the card's head (a button or a link). Only with a title; the title and the action then stand in one <c>div.card-head</c> (the class the page cards use). Without it the markup is as it was.</summary>
    public IComponent? Action { get; init; }

    public CardVariant? Variant { get; init; }

    /// <summary>On a page of the layout <c>columns</c> (a grid): the card takes the whole row (decision 425).</summary>
    public bool Wide { get; init; }

    /// <summary>On a page of the layout <c>columns</c>: the card stands as high as two rows, so a column of two cards beside it ends level (decision 425).</summary>
    public bool Tall { get; init; }

    /// <summary>The id of the card, so a link inside the page (<c>#new-link</c>) can lead to it. Written escaped like every value.</summary>
    public string? Id { get; init; }

    /// <summary>Extra data attributes on the card for an app's script (<c>("data-x", "v")</c>; each name must start with <c>data-</c>); values are escaped. Null writes nothing.</summary>
    public (string Name, string Value)[]? Data { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); if (Id is { } id) h.Set(Attr.Id, id); h.Class("card"u8); if (!Flush) h.Class("pad"u8); h.Class(Flush ? "flush"u8 : "stack"u8);
        if (Wide) h.Class("wide"u8);
        if (Tall) h.Class("tall"u8);
        if (Variant is { } v) h.Class(Look.CardClasses[(int)v]);
        PartWords.Data(ref h, Data);
        if (titleKey is not null)
        {
            if (Action is not null) { h.Open(Tag.Div); h.Class("card-head"u8); }
            h.Open(Tag.H2); h.Class("ct"u8); h.T(titleKey); h.Close(Tag.H2);
            if (Action is { } a) { a.Write(ref h); h.Close(Tag.Div); }
        }
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Section);
    }
}

/// <summary>A place of a bar of links: where it leads, the key of its text, whether it is the page the person is on, and an optional icon.</summary>
public readonly record struct NavLink(string Href, string TextKey, bool Current = false, string? IconName = null)
{
    /// <summary>Words of the data (a name a person typed), written escaped instead of the text of <see cref="TextKey"/> (which may then be empty); null (the default): the key.</summary>
    public string? Text { get; init; }

    /// <summary>In a dialog over the page the link loads its card into that dialog (<c>data-dialog</c>, decision 1044): the ways of one window. Without script, and in a card that is the page itself, it is the link it always is.</summary>
    public bool Dialog { get; init; }

    /// <summary>In <see cref="Tabs"/>: what stands before the words instead of an icon (a <see cref="CatMark"/>); null (the default): none. <c>Capsule</c> and the other bars do not show it.</summary>
    public IComponent? Mark { get; init; }

    /// <summary>In <see cref="Tabs"/>: a quiet number after the words; null (the default): none.</summary>
    public int? Count { get; init; }

    /// <summary>In <see cref="Tabs"/> inside a <see cref="ReportPanels"/> with a third panel: this tab's list stands beside it on a very wide window, where the tab is left out.</summary>
    public bool Spare { get; init; }
}

/// <summary>
/// A bar of links to places or states (<c>capsule()</c> of 0.x): plain links, the current one marked with <c>aria-current</c> and drawn as the filled pill. The page decides which is current, from
/// its own query or path, so it works without script and shows the same after a reload.
/// </summary>
public sealed class Capsule(string labelKey, params NavLink[] items) : IComponent
{
    /// <summary>The items are their icons alone (tiles or list), each named for a screen reader and as a tooltip by its text; every one needs an <see cref="NavLink.IconName"/>.</summary>
    public bool IconsOnly { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Swipe.js"); h.Open(Tag.Nav); h.Class("capsule"u8); if (IconsOnly) h.Class("icons"u8); h.Class("swipe"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var i in items)
        {
            h.Open(Tag.A); h.Class("capsule-item"u8); h.Set(Attr.Href, i.Href); if (i.Current) h.Set(Attr.AriaCurrent, "page"); if (i.Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
            if (IconsOnly && i.IconName is null) throw new InvalidOperationException("A capsule of icons alone needs an icon for every item.");
            if (IconsOnly) { if (i.Text is { } name) { h.Set(Attr.AriaLabel, name); h.Set(Attr.Title, name); } else { h.AttrT(Attr.AriaLabel, i.TextKey); h.AttrT(Attr.Title, i.TextKey); } }
            if (i.IconName is not null) Icon.Write(ref h, i.IconName);
            if (!IconsOnly) { if (i.Text is { } own) h.Text(own); else h.T(i.TextKey); }
            h.Close(Tag.A);
        }
        h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
        h.Close(Tag.Nav);
    }
}

/// <summary>
/// A bar of tabs (<c>tabs()</c> of 0.x) whose tabs are links to pages, the current one marked: <c>aria-selected</c> for the look, <c>aria-current</c> for the screen reader. Tabs that only switch what
/// one page shows need script (step 5); tabs that are pages of their own do not.
/// </summary>
public sealed class Tabs(string labelKey, params NavLink[] items) : IComponent
{
    public bool Small { get; init; }

    /// <summary>The tabs wrap onto a second line on a phone instead of swiping sideways, and a tab is never wider than the row (class <c>wraps</c>, no swipe class, no script). false (the default): the row swipes, as before.</summary>
    public bool Wrap { get; init; }

    /// <summary>The bar is as wide as its tabs need, not as the page, and has no margin.</summary>
    public bool Fit { get; init; }

    public void Write(ref Html h)
    {
        if (!Wrap) h.Use("c/Swipe.js");
        if (Fit) h.Use("c/TabsFit.css");
        h.Open(Tag.Nav); h.Class("tabbar"u8); if (Fit) h.Class("fit"u8); h.Class(Wrap ? "wraps"u8 : "swipe"u8); if (Small) h.Class("s"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var i in items)
        {
            h.Open(Tag.A); h.Class("tabbar-item"u8); if (i.Spare) h.Class("spare"u8); h.Set(Attr.Href, i.Href);
            if (i.Current) h.Set(Attr.AriaCurrent, "page");
            if (i.Mark is { } mark) { h.Use("c/TabFill.css"); mark.Write(ref h); }
            else if (i.IconName is not null) Icon.Write(ref h, i.IconName);
            h.Open(Tag.Span); if (i.Text is { } own) h.Text(own); else h.T(i.TextKey); h.Close(Tag.Span);
            if (i.Count is { } n) { h.Open(Tag.Span); h.Class("tabbar-note"u8); h.Text(n.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        if (!Wrap) { h.Open(Tag.BSwipe); h.Close(Tag.BSwipe); }
        h.Close(Tag.Nav);
    }
}

/// <summary>Where the pill of an <see cref="ActionBar"/> stands on a computer (<see cref="ActionBar.Place"/>).</summary>
public enum ActionPlace
{
    /// <summary>The frame's dock at the bottom of the window.</summary>
    Dock,
    /// <summary>In the content, where the app writes <see cref="ActionBar.Here"/>.</summary>
    Under,
}

/// <summary>
/// The bar of actions of a page (<c>actionBar()</c> of 0.x): for the main step of a page ("New entry") or something that waits for a decision. The actions are buttons or links; the text and the icon are
/// optional. A page put into the frame of a signed-in person never has the bar in place (decision of 2026-12-14, the owner: "Ja, base für alle"): the frame writes its actions in the TOP BAR (<see cref="PageActions"/>)
/// and an app changes nothing. The first primary action (<see cref="LinkButton"/> or <see cref="Button"/> of <see cref="ButtonKind.Primary"/>) is the one main action: an icon beside the title on a phone, a button with its text in the
/// page's head on a computer; every other action stands behind the three dots (a popover, so it opens without script). Nothing floats over the content on a phone. Anywhere else (no frame) it is written in place as before.
/// <see cref="Pill"/> (decision 422) only matters for <see cref="SelectionForm"/> now. A list's bulk actions are its <see cref="SelectionActions"/>: while a check box of the <see cref="SelectionForm"/> is ticked the top bar becomes
/// the selection bar (clear, "n selected", the actions as icons, the rest behind the three dots) and a computer also shows the floating bar at the bottom; without script nothing changes and the bulk actions are the buttons of the form itself (PAGE-01).
/// </summary>
public sealed class ActionBar(string? textKey, string? iconName, params IComponent[] actions) : IComponent
{
    internal string? TextKey => textKey;
    internal string? IconName => iconName;
    internal IReadOnlyList<IComponent> Actions => actions;

    /// <summary>
    /// The first action of this bar is not "the main action" (no accent) but the page's one quiet key: an icon in the top bar of a phone, a key with its name in the dock of a computer (the notifications page's "Mark all read"). Never a button in the content.
    /// </summary>
    public bool FirstIsHeadKey { get; init; }

    /// <summary>The pill mode (decision 422); since 2026-12-14 only the switch for <see cref="SelectionForm"/>: every bar's actions stand in the top bar either way.</summary>
    public bool Pill { get; init; }

    /// <summary>The id of the form whose check boxes choose rows (<see cref="Form.Id"/>): while one is ticked the pill shows <see cref="SelectionActions"/> and the count. Only with <see cref="Pill"/>; it needs script and is hidden without it.</summary>
    public string? SelectionForm { get; init; }

    /// <summary>The actions of the selection state, buttons that name the form (<see cref="Button.FormId"/>), with their own name and value to tell the bulk step. On a computer they stand in one line; what does not fit goes into the pill's "⋮", the red ones at the end never (decision 977).</summary>
    public IReadOnlyList<IComponent>? SelectionActions { get; init; }

    /// <summary>The id of a form whose Save and Cancel these actions are (decision 488, UI-12): with script the pill appears only once something in that form has changed; without script it stays, as a page without script keeps all its buttons.</summary>
    public string? ShowOnChangeOf { get; init; }

    /// <summary>
    /// Where the pill of a computer stands. <see cref="ActionPlace.Under"/> (menu frame with its dock): not floating over the page but where <see cref="Here"/> is written, sticking to the bottom of its column while that place lies further
    /// down. The bar is added to the page as always (<c>page.Add(bar)</c>: a phone's top bar is as today) and <c>bar.Here</c> stands in the content, once. All the page's actions are in this one pill.
    /// </summary>
    public ActionPlace Place { get; init; }

    /// <summary>
    /// For <see cref="ActionPlace.Under"/>: where the column is too narrow for the keys' words, they show their sign alone (the main one too; the name stays as the tooltip and for a screen reader) and only what still has no room goes into the "⋮". The red delete key keeps
    /// its word and stands apart. The server adds up the widths and a container query on the column picks words or signs, so nothing changes after the first paint. With it <see cref="LinkButton.IconOnly"/> and <see cref="Button.IconOnly"/> of a key hold
    /// in the pill at every width. Off (the default): every key has its word and what has no room goes into the "⋮".
    /// </summary>
    public bool IconsWhenNarrow { get; init; }

    /// <summary>The place of the pill of a bar with <see cref="ActionPlace.Under"/> in the content; written by the server, no script moves it.</summary>
    public IComponent Here => new PillPlace(this);

    /// <summary>The page's actions, set by the frame before the content is written (only where the frame's dock would draw them).</summary>
    internal PageActions? Dock { get; set; }

    internal bool Registered { get; set; }

    private sealed class PillPlace(ActionBar bar) : IComponent
    {
        public void Write(ref Html h)
        {
            if (bar.Place != ActionPlace.Under) throw new InvalidOperationException("ActionBar.Here is the place of a bar with Place = ActionPlace.Under.");
            if (!bar.Registered) throw new InvalidOperationException("A bar with Place = ActionPlace.Under is added to the page too (page.Add(bar)).");
            h.Use("c/PillPlace.css");
            if (bar.Dock is not { } dock) return;
            if (!dock.Icons) { dock.WriteDock(ref h, ShellFrame.PageMorePage, under: true); return; }
            // the column of the pill is what the keys' words have to fit, so it is a box of its own that sticks
            h.Use("c/PillIcons.css");
            h.Open(Tag.Div); h.Class("pill-col"u8); dock.WriteDock(ref h, ShellFrame.PageMorePage, under: true); h.Close(Tag.Div);
        }
    }

    /// <summary>No effect since 2026-12-14: every bar's actions stand in the page's head on a computer and in the top bar on a phone; the bar floats only while rows are chosen (computer).</summary>
    public bool InHeadWide { get; init; }

    /// <summary>Only the selection state, as the floating bar a computer shows while rows are chosen (the phone's selection stands in its top bar, <see cref="PageActions"/>).</summary>
    internal void WriteSelectionOnly(ref Html h)
    {
        h.Open(Tag.Div); h.Class("action-bar"u8); h.Class("float-bar"u8); h.Class("action-pill"u8); h.Class("in-head-wide"u8); h.Class("sel-only"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, textKey ?? "bar.actions");
        WriteSelection(ref h);
        h.Close(Tag.Div);
    }

    /// <summary>A key of the floating bar is a large button, and only the accent and the red are coloured: every other kind is the white one (the bar is a plate, a quiet word had no edge on it).</summary>
    private static void Key(ref Html h, IComponent a, bool slot = false)
    {
        switch (a)
        {
            case Button b: b.WriteSlot(ref h, b.IconOnly, "lg", slot, as_: b.Kind is ButtonKind.Quiet or ButtonKind.Outline or ButtonKind.Neutral ? ButtonKind.Tonal : null); break;
            case JobKey j: j.WriteBar(ref h, null, j.Kind, "lg"); break;
            case LinkButton l: l.WriteSlot(ref h, l.IconOnly, "lg", slot, as_: l.Kind is ButtonKind.Quiet or ButtonKind.Outline or ButtonKind.Neutral ? ButtonKind.Tonal : null); break;
            default: a.Write(ref h); break;
        }
    }

    internal void WriteSelection(ref Html h)
    {
        if (!(Pill && SelectionForm is not null)) return;
        h.Use("c/ActionPill.js");
        h.Open(Tag.BPillSel); h.Class("pill-sel"u8); h.Set(Attr.Hidden, ""); h.Set(Attr.DataSelectForm, SelectionForm);
        h.Open(Tag.Span); h.Class("pill-sel-count"u8); h.Set(Attr.AriaLive, "polite");
        h.Open(Tag.B); h.Class("pill-sel-n"u8); h.Text("0"); h.Close(Tag.B);
        h.Open(Tag.Span); h.T("bar.selected"); h.Close(Tag.Span);
        h.Close(Tag.Span);
        if (SelectionActions is { Count: > 0 } keys)
        {
            // one line (decision 977): the "⋮" stands before the red actions at the end; ActionPill.js moves the keys that do not fit into its menu
            var red = keys.Count;
            while (red > 0 && keys[red - 1] is Button { Kind: ButtonKind.Danger or ButtonKind.QuietDanger } or LinkButton { Kind: ButtonKind.Danger or ButtonKind.QuietDanger }) red--;
            for (var i = 0; i < red; i++) Key(ref h, keys[i], slot: true);
            var menuId = SelectionForm + "-sel-more";
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("neutral"u8); h.Class("icon-only"u8); h.Class("lg"u8); h.Class("page-more-btn"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Hidden, "");
            h.Set(Attr.PopoverTarget, menuId); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "bar.more"); h.AttrT(Attr.Title, "bar.more");
            Icon.Write(ref h, Ic.More);
            h.Close(Tag.Button);
            h.Open(Tag.Div); h.Class("menu"u8); h.Class("act-menu"u8); h.Set(Attr.Id, menuId); h.Set(Attr.Popover, ""); h.Close(Tag.Div);
            for (var i = red; i < keys.Count; i++) Key(ref h, keys[i], slot: true);
        }
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("neutral"u8); h.Class("icon-only"u8); h.Class("lg"u8); h.Class("pill-sel-clear"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, "bar.clear"); h.AttrT(Attr.Title, "bar.clear");
        Icon.Write(ref h, Ic.X);
        h.Close(Tag.Button);
        h.Close(Tag.BPillSel);
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("action-bar"u8); h.Class("float-bar"u8); if (Pill) h.Class("action-pill"u8); if (InHeadWide) h.Class("in-head-wide"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, textKey ?? "bar.actions");
        if (iconName is not null) Icon.WriteSmall(ref h, iconName);
        if (textKey is not null) { h.Open(Tag.Span); h.Class("action-bar-text"u8); h.T(textKey); h.Close(Tag.Span); }
        foreach (var a in actions) Key(ref h, a);
        if (ShowOnChangeOf is { } changing) { h.Use("c/ActionPill.js"); h.Open(Tag.BChanged); h.Set(Attr.DataSelectForm, changing); h.Close(Tag.BChanged); }
        WriteSelection(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The bar at the foot of a step flow (decision 768): the first action on the left (a way back, "Zurück"), an optional text in the middle, the step's main action on the right. On a phone it is fixed at the bottom above the tab pill,
/// on a wide screen at the foot of the content; the frame never moves it into the top bar (it is no <see cref="ActionBar"/>, the frame collects only those), and a spacer before it lets the page's last line scroll clear of it.
/// Use it only for a flow whose main button must always be visible (an import's steps); a page's ordinary actions stay an <see cref="ActionBar"/>.
/// </summary>
public sealed class FootBar(IComponent? text, params IComponent[] actions) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("foot-bar-space"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("action-bar"u8); h.Class("float-bar"u8); h.Class("foot-bar"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, "bar.actions");
        for (var i = 0; i < actions.Length && i < 1; i++) actions[i].Write(ref h);
        if (text is not null) { h.Open(Tag.Span); h.Class("action-bar-text"u8); text.Write(ref h); h.Close(Tag.Span); }
        for (var i = 1; i < actions.Length; i++) actions[i].Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The list of the settings areas a person may open (decisions 422 and 859): rows with the icon, the name, a line and an arrow, as a phone shows the settings (a wide screen has the same areas in its side menu and goes from the list to the first area).
/// A page puts it first on the list page of the settings, or with <see cref="Admin"/> of the administration. It is written by the frame, because the places and the person's permissions are the frame's (a page that is no part of a frame writes nothing).
/// </summary>
public sealed class SettingsAreas : IComponent
{
    /// <summary>The address of an area whose sub areas this lists (decision 488): the list of the sub pages of Connections stands on that page. Null: the list of the settings (or of the administration).</summary>
    public string? Parent { get; init; }

    /// <summary>The list of the administration areas, not of the settings areas (decision 859). The base's page <c>/administration</c> is the one that sets it.</summary>
    public bool Admin { get; init; }

    public void Write(ref Html h) { }
}

/// <summary>A link that looks like a button (a way back, a way on that needs no form). <paramref name="href"/> must be an address the writer accepts.</summary>
public sealed class LinkButton(string href, string labelKey, ButtonKind kind) : IComponent
{
    public LinkButton(string href, string labelKey, bool primary = false) : this(href, labelKey, primary ? ButtonKind.Primary : ButtonKind.Quiet) { }

    internal string Href => href;
    internal string LabelKey => labelKey;
    internal ButtonKind Kind => kind;

    /// <summary>A rare action: a page's action bar keeps it behind the ⋮ from the start, as a normal menu line; elsewhere it changes nothing.</summary>
    public bool InMenu { get; init; }

    public string? IconName { get; init; }
    public bool IconOnly { get; init; }
    public bool Wide { get; init; }

    /// <summary>The link stands only under this window width: 1280 px (the keys "Previous" and "Next" of an entry, which the list beside it makes needless from there on); 0 (the default): at every width. A key of a page's bar too, also as a line of its "⋮".</summary>
    public int Below
    {
        get => _below;
        init => _below = value is 0 or 1280 ? value : throw new ArgumentOutOfRangeException(nameof(Below), "0 or 1280.");
    }

    private readonly int _below;

    private void Under(ref Html h)
    {
        if (_below == 0) return;
        h.Use("c/OnlyAt.css"); h.Class("below-1280"u8);
    }

    /// <summary>The size of the link, see <see cref="Button.Size"/>.</summary>
    public ButtonSize Size { get; init; }

    /// <summary>The small size of a row (<c>sm</c>), like <see cref="PostButton.Mini"/>: a row with a small icon link beside a small post button stays on one line on a phone. False (the default) is the full size.</summary>
    public bool Mini { get; init; }

    /// <summary>A round icon key on a narrow list, as <see cref="PostButton.PhoneRound"/>.</summary>
    public bool PhoneRound { get; init; }

    /// <summary>The key stands in its place but cannot be used now: written as a disabled button with this text (a key: why) as its tooltip, and no address. Null (the default): a link as ever.</summary>
    public string? OffKey { get; init; }

    /// <summary>The address is a hand-back address of a native app (<see cref="PageResult.HandBack"/>, decision 587): its custom scheme is written as it is, which the check of an address would refuse. Only that page sets it.</summary>
    internal bool NativeApp { get; init; }

    /// <summary>The link opens in a new tab (<c>target="_blank"</c> with <c>rel="noopener noreferrer"</c>): for a page of another place the person comes back from (a help page, a document). The address is checked as every address is.</summary>
    public bool NewTab { get; init; }

    /// <summary>The link loads the whole page, also from a window of the desk (<c>target="_top"</c>): for a page that must never stand in a frame (the switch of the account, decision 1156).</summary>
    public bool WholePage { get; init; }

    /// <summary>
    /// The link opens a window of this app that may talk to the page it came from (<c>target="_blank"</c> with <c>rel="opener"</c>): a sign-in or a connect window that ends by handing its answer back and closing itself. Only for an address of
    /// this server (<c>/path</c>): another place never gets a handle on the page, it opens with <see cref="NewTab"/>. The answer of that address must keep its opener (<c>SecurityHeaders.KeepOpener</c>). Not together with <see cref="NewTab"/>.
    /// </summary>
    public bool OwnWindow { get; init; }

    /// <summary>In a window of the desk a plain click opens the app of this address as a window of the desk, as a click on its tile does (decision 1049): only for a page of the desk's own server and an address of an app the desk shows as a tile.
    /// Everywhere else the link stays as it is written (use it with <see cref="NewTab"/>); where the desk does not take it, a new tab opens. Default false.</summary>
    public bool InDesk { get; init; }

    /// <summary>The answer of the address is a card: with script the link opens it as a dialog over the page the person is on (<c>DialogHost.js</c>, decision 483). A link to a page that calls <c>AddDialog</c> does so without this (decision 1090); it is for a card the search does not see.</summary>
    public bool Dialog { get; init; }

    /// <summary>The link leads back (the head's Back, the cross of a card that is the page): written with <c>data-back</c>, so Return.js takes it to the place the person came from (decision 1061). For an app's own link that ends a page
    /// without a post ("Discard"); its address is the fallback.</summary>
    public bool Back { get; init; }

    /// <summary>Extra data attributes on the link for an app's script (<c>("data-x", "v")</c>; each name must start with <c>data-</c>); values are escaped. Null writes nothing.</summary>
    public (string Name, string Value)[]? Data { get; init; }

    /// <summary>The <c>rel</c> of the link (<c>next</c> for a "more" link an app's script loads in place), written escaped. Ignored with <see cref="NewTab"/>, which writes its own <c>rel</c>. Null writes nothing.</summary>
    public string? Rel { get; init; }

    /// <summary>Words of the page for the places of the label (<c>{host}</c> in the text), like <see cref="Button.Words"/>; null: the label has none.</summary>
    public (string Name, string Value)[]? Words { get; init; }

    /// <summary>The id of the link, for a script of the page that needs to find it; null: none.</summary>
    public string? Id { get; init; }

    /// <summary>The link as the top bar writes it (<see cref="PageActions"/>); see <see cref="Button.WriteSlot"/>.</summary>
    internal void WriteSlot(ref Html h, bool iconOnly, string? extra, bool slot = false, bool menu = false, ButtonKind? as_ = null, bool tip = false)
    {
        if (OffKey is { } why)
        {
            h.Open(Tag.Button);
            if (menu) ButtonLook.MenuClasses(ref h, kind); else { ButtonLook.Classes(ref h, as_ ?? kind, iconOnly, Wide); if (!Wide) ButtonLook.SizeClass(ref h, Size); if (Mini) h.Class("sm"u8); if (PhoneRound) { h.Class("phone-round"u8); h.Use("c/RowKeys.css"); } }
            if (extra is not null) h.Class(extra);
            Under(ref h);
            h.Set(Attr.Type, "button"); h.Flag(Attr.Disabled); h.AttrT(Attr.Title, why);
            if (menu) ButtonLook.MenuInside(ref h, labelKey, IconName, Words); else ButtonLook.Inside(ref h, labelKey, IconName, iconOnly, Words, slot);
            h.Close(Tag.Button);
            return;
        }
        h.Open(Tag.A); if (Id is not null) h.Set(Attr.Id, Id);
        if (menu) { ButtonLook.MenuClasses(ref h, kind); if (extra is not null) h.Class(extra); } else { ButtonLook.Classes(ref h, as_ ?? kind, iconOnly, Wide); if (!Wide) ButtonLook.SizeClass(ref h, Size); if (extra is not null) h.Class(extra); if (Mini) h.Class("sm"u8); if (PhoneRound) { h.Class("phone-round"u8); h.Use("c/RowKeys.css"); } } Under(ref h); if (NativeApp) h.SetHandBack(Attr.Href, href); else h.Set(Attr.Href, href); if (NewTab) h.NewTab(); else if (WholePage) { h.Set(Attr.Target, "_top"); h.Use("c/Accounts.js"); }
        if (OwnWindow)
        {
            if (NewTab || !href.StartsWith('/') || href.StartsWith("//", StringComparison.Ordinal) || href.StartsWith("/\\", StringComparison.Ordinal)) throw new ArgumentException("A window that keeps its opener is an address of this server (/path), and not a NewTab.", nameof(OwnWindow));
            h.Set(Attr.Target, "_blank"); h.Set(Attr.Rel, "opener");
        }
        if (Rel is { } rel && !NewTab && !OwnWindow) h.Set(Attr.Rel, rel);
        PartWords.Data(ref h, Data);
        if (Back) h.Flag(BackMark);
        if (InDesk) DeskLink.Mark(ref h);
        if (Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        if (menu) { ButtonLook.MenuInside(ref h, labelKey, IconName, Words); h.Close(Tag.A); return; }
        ButtonLook.Content(ref h, labelKey, IconName, iconOnly, Words);
        if (tip && !iconOnly) h.AttrT(Attr.Title, labelKey);
        ButtonLook.Inside(ref h, labelKey, IconName, iconOnly, Words, slot, ButtonLook.Large(iconOnly, Mini ? ButtonSize.Small : Size, extra));
        h.Close(Tag.A);
    }

    private static readonly Attr BackMark = Attr.Data("back");

    public void Write(ref Html h) => WriteSlot(ref h, IconOnly, null);
}

/// <summary>
/// The way to the next rows of a list (LIST-01): a cursor in the address, never an offset. Nothing is written when there is no next page. Without script it is a real link. Endless: with <see cref="Part"/> (the address of a
/// <see cref="Base.Ui.Part"/> that answers the next rows, as one <c>ul</c> holding the items followed by the next <see cref="Pager"/>) or, without one (<see cref="Endless"/>, on by default), the next whole page is asked and its rows are taken;
/// the rows load in place when the end comes near, in the page or in the area that scrolls around the list, and with script no link is seen (<c>Pager.js</c>); a row-high line says when they are on their way, or that they could not be
/// loaded, with "Try again". The address of the page is kept. The pager finds its list by itself: the table or day list it stands in, else the list or table right before it (or <see cref="Into"/>); where it finds none it stays the link.
/// </summary>
public sealed class Pager(string? nextHref) : IComponent
{
    private static readonly Attr DataPart = Attr.UrlOf("data-part"), DataInto = Attr.Data("into"), DataWhole = Attr.Data("whole"), DataBack = Attr.Data("back"), DataKeep = Attr.Data("keep");

    /// <summary>
    /// The pager of a list that knows its number of rows (<see cref="ListPlace.Of"/>): the rows go on as with <see cref="Endless"/> (or <see cref="Part"/>, asked with <c>page</c> and <c>size</c>), a jump opens <c>?page=n</c> and the rows before it come
    /// when the person scrolls up, the address follows the page in view, and it writes the card of "Page x of y" whose key is a <see cref="PageKey"/> in the page's actions. Without script it is the links to the page before and after. <paramref name="into"/> is the id of the list, on every page of it; a table needs none.
    /// </summary>
    public static Pager Numbered(ListPlace place, string? into = null, string? part = null) => new(place.Page < place.Pages ? place.Href(place.Page + 1) : null) { Place = place, Into = into, Part = part };

    /// <summary>
    /// "Page x of y" of a list whose rows an app's own script holds and draws (a file explorer): only the card of the <see cref="PageKey"/>, no link and no rows, so without script nothing is seen. The script calls <c>show(page, total)</c> on the
    /// element (<c>b-pager[data-key]</c>) as the person scrolls and listens for <c>b-page</c> (<c>detail.page</c>: jump there) and <c>b-size</c> (<c>detail.size</c>: rows per page).
    /// </summary>
    public static Pager Held(ListPlace place) => new(null) { Place = place, Holds = true };

    private bool Holds { get; init; }

    internal ListPlace? Place { get; private init; }

    /// <summary>What names the list for the way back to a row, when the address of the page does not (a list beside an entry).</summary>
    public string? Back { get; init; }

    /// <summary>For the list of a <see cref="SplitView"/> whose entry stands beside it: the list also keeps its place after a press in the split view or in a window over it (choose, edit, save, delete), not only on the way back. Any other
    /// way to the page (its bar's "Today", the menu) begins at the top as always. Give the list a name with <see cref="Back"/> when the chosen entry stands in the address.</summary>
    public bool Keep { get; init; }

    /// <summary>The address of the part that answers the next rows; null is the plain link of the cursor.</summary>
    public string? Part { get; init; }

    /// <summary>Without a <see cref="Part"/>: the rows of the next whole page are added where they stand (default). False for a pager that is no list's way on: it stays a link.</summary>
    public bool Endless { get; init; } = true;

    /// <summary>The id of the list the rows are added to, when it does not stand right before the pager (a list inside a row, a grid): 1 to 40 characters of a-z, 0-9, dash, underscore. Null is the element right before the pager.</summary>
    public string? Into { get; init; }

    /// <summary>The words of the link without script when there is no <see cref="Part"/>.</summary>
    internal string? LabelKey { get; init; }

    public void Write(ref Html h)
    {
        if (Place is { } placed) { WriteNumbered(ref h, placed); return; }
        if (nextHref is null) return;
        if (Into is not null && !BottomSheet.IsId(Into)) throw new ArgumentException("A list id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(Into));
        var flows = Part is not null || Endless;
        if (flows)
        {
            h.Use("c/ListBack.first.js"); h.Use("c/Pager.js"); h.Use("c/PagerFlow.css"); h.Open(Tag.BPager);
            if (Back is not null) h.Set(DataBack, Back);
            if (Keep) h.Set(DataKeep, "");
            if (Into is not null) h.Set(DataInto, Into);
            if (Part is null) h.Set(DataWhole, Into ?? "table");
        }
        h.Open(Tag.Div); h.Class("pager"u8);
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("wide"u8); if (flows) h.Class("pager-go"u8); h.Set(Attr.Href, nextHref); h.Set(Attr.Rel, "next");
        if (Part is not null) h.Set(DataPart, Part);
        h.T(LabelKey ?? (Part is null ? "common.next" : "pager.more")); h.Close(Tag.A);
        if (flows) State(ref h, nextHref);
        h.Close(Tag.Div);
        if (flows) { h.Open(Tag.BListBack); h.Close(Tag.BListBack); h.Close(Tag.BPager); }
    }

    // what is said while rows are on their way, or could not be loaded
    private static void State(ref Html h, string retry)
    {
        h.Open(Tag.P); h.Class("pager-state"u8); h.Set(Attr.Role, "status");
        h.Open(Tag.Span); h.Class("pager-wait"u8); h.T("pager.loading"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("pager-fail"u8); h.T("pager.failed"); h.Text(" ");
        h.Open(Tag.A); h.Class("pager-retry"u8); h.Set(Attr.Href, retry); h.T("pager.retry"); h.Close(Tag.A);
        h.Close(Tag.Span);
        h.Close(Tag.P);
    }

    private void WriteNumbered(ref Html h, ListPlace place)
    {
        if (Into is not null && !BottomSheet.IsId(Into)) throw new ArgumentException("A list id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(Into));
        if (!Holds) h.Use("c/ListBack.first.js");
        h.Use("c/Pager.js"); h.Use("c/PagerFlow.css"); h.Use("c/PagerPlace.css");
        var number = System.Globalization.CultureInfo.InvariantCulture;
        h.Open(Tag.BPager);
        if (Holds) h.Flag(Attr.Data("held"));
        else
        {
            if (Into is not null) h.Set(DataInto, Into);
            if (Part is null) h.Set(DataWhole, Into ?? "table"); else h.Set(DataPart, Part);
        }
        h.Set(Attr.Data("page"), place.Page.ToString(number)); h.Set(Attr.Data("size"), place.Size.ToString(number)); h.Set(Attr.Data("total"), place.Total.ToString(number)); h.Set(Attr.Data("key"), place.Key);
        if (place.Cookie is { } cookie) h.Set(Attr.Data("cookie"), cookie);
        h.AttrT(Attr.Data("of"), "list.page_of"); h.AttrT(Attr.Data("range"), "list.range");
        if (!Holds)
        {
            h.Open(Tag.Div); h.Class("pager"u8);
            if (place.Page > 1) Link(ref h, place.Href(place.Page - 1), "prev", "list.prev");
            if (place.Page < place.Pages) Link(ref h, place.Href(place.Page + 1), "next", "list.next");
            State(ref h, place.Href(place.Page));
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("menu"u8); h.Class("pg-pop"u8); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "dialog"); h.AttrT(Attr.AriaLabel, "list.pages");
        new PageCard(place, "pop").Write(ref h);
        h.Close(Tag.Div);
        new BottomSheet("pg-" + place.Key, "list.pages", new PageCard(place, "sheet")).Write(ref h);
        if (!Holds) { h.Open(Tag.BListBack); h.Close(Tag.BListBack); }
        h.Close(Tag.BPager);

        static void Link(ref Html h, string href, string rel, string labelKey)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("wide"u8); h.Class("pager-go"u8); h.Set(Attr.Href, href); h.Set(Attr.Rel, rel); h.T(labelKey); h.Close(Tag.A);
        }
    }
}

/// <summary>The head of a page (<c>.page-head</c> of the 0.x shell): a way back, one title, a second line and the main action at the right.</summary>
public sealed class PageHead(string? titleKey, string? titleText, string? subKey, string? subText, string? back, IReadOnlyList<IComponent> actions, IReadOnlyList<IComponent>? wide = null, bool keepOnPhone = false) : IComponent
{
    /// <summary>The page's actions of its bars, as the frame writes them at the right of the title on a computer (<see cref="PageActions"/>).</summary>
    internal PageActions? Acts { get; init; }

    /// <summary>The way back leads to the list of the settings or of the administration (decision 859): a wide screen has "Back" in its swapped side menu, so the stylesheet hides this one there.</summary>
    internal bool BackIsList { get; init; }

    /// <summary>The page's tabs, right beside the title (<see cref="PageBody.HeadTabs"/>).</summary>
    internal IComponent? Tabs { get; init; }

    /// <summary><see cref="PageBody.CompactHead"/>.</summary>
    internal bool Compact { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("page-head"u8); if (keepOnPhone) h.Class("keep-title"u8); if (Tabs is not null) h.Class("with-tabs"u8);
        if (Compact) { h.Use("c/CompactHead.css"); h.Class("compact-head"u8); }
        if (back is not null)
        {
            h.Open(Tag.Span); h.Class("page-back"u8); if (BackIsList) h.Class("page-back-list"u8);
            new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true, Back = true }.Write(ref h);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Div); h.Class("page-head-text"u8);
        h.Open(Tag.H1); h.Class("page-title"u8); if (titleKey is not null) h.T(titleKey); else h.Text(titleText ?? ""); h.Close(Tag.H1);
        if (subKey is not null) { h.Open(Tag.P); h.Class("page-sub"u8); h.T(subKey); h.Close(Tag.P); }
        else if (subText is not null) { h.Open(Tag.P); h.Class("page-sub"u8); h.Text(subText); h.Close(Tag.P); }
        h.Close(Tag.Div);
        if (Tabs is not null) { h.Open(Tag.Div); h.Class("page-actions"u8); h.Class("page-tabs"u8); Tabs.Write(ref h); h.Close(Tag.Div); }     // of the class of the actions: a phone keeps a head that holds them
        // the actions of a bar that opted in (ActionBar.InHeadWide): at the right of the title on a computer, in the round button above the pill on a phone (P1, P6)
        Acts?.WriteButtons(ref h, ShellFrame.PageMorePage, "page-acts");
        if (wide is { Count: > 0 }) { h.Open(Tag.Div); h.Class("page-actions-wide"u8); foreach (var a in wide) a.Write(ref h); h.Close(Tag.Div); }
        if (actions.Count > 0)
        {
            h.Open(Tag.Div); h.Class("page-actions"u8);
            foreach (var a in actions) a.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A dialog written as a page of its own (DIALOG-01): the markup of <c>openDialog()</c>, as a centred card inside the shell. Its actions stand where 0.x puts them: the ones of
/// <paramref name="start"/> (delete) bottom left, <paramref name="end"/> (cancel, then the main action) bottom right, and on a phone the foot is fixed at the bottom. "Cancel" and the cross in the head
/// are links back (<paramref name="closeHref"/>). The size is s, m, l or w: a list to choose from, as wide as a page and always as high as the window, so nothing moves while its rows come in. A button that sends the form names it (<see cref="Button.FormId"/>), because the foot stands outside it. Step 5 opens the same address over the page with script.
/// </summary>
public sealed class DialogCard(string titleKey, string closeHref, IComponent[] body, IComponent[] start, IComponent[] end, char size = 'm') : IComponent
{
    /// <summary>
    /// The dialog stands over the page it was asked from (decision 439, from the To-Do app): a window in the middle on a computer, a sheet from below on a phone, the page dimmed behind it. The page writes it
    /// as part of itself (e.g. the list at <c>/items?new=task</c>), so it works without script, and closing is the link back. False (default): the dialog is the page.
    /// </summary>
    public bool Over { get; init; }

    /// <summary>
    /// The dialog looks like a <see cref="BottomSheet"/> (decision 1031): 560 px wide, the page behind it dimmed and not blurred, and no empty foot when it has no keys there. For a window whose keys stand in its body (<see cref="TaskSheet.Acts"/>)
    /// or that is one choice (<see cref="CheckList.AtOnce"/>).
    /// </summary>
    public bool AsSheet { get; init; }

    /// <summary>A quiet sentence over the keys of the foot, over the full width (what the main key will do, in figures), or null (decision 1044). A sheet (<see cref="AsSheet"/>) with one key and none at the start has that key over the full width.</summary>
    public IComponent? FootLine { get; init; }

    /// <summary>The cross loads the card of its address into the dialog that is open (a choice asked from a window leads back to that window) instead of closing it; without script it is the link it always is.</summary>
    public bool CrossGoesBack { get; init; }

    internal string CloseHref => closeHref;

    /// <summary>Words of the page that fill places of the title ("Delete {n} entries for good?"): a title that names the thing it is about (decision 485).</summary>
    public (string Name, string Value)[]? TitleValues { get; init; }

    public void Write(ref Html h)
    {
        h.Use("kit.js"); h.Use("c/DialogHost.js");        // Escape follows the cross of the head (DIALOG-01)
        if (Over) { h.Open(Tag.Div); h.Class("sheet-scrim"u8); h.Close(Tag.Div); }
        h.Open(Tag.Dialog); h.Class("sheet"u8); if (!Over) h.Class("as-page"u8);
        if (size is 's' or 'f') h.Class("size-s"u8); if (size == 'f') h.Class("size-f"u8); else if (size == 'l') h.Class("size-l"u8); else if (size == 'w') h.Class("size-w"u8);
        if (AsSheet) h.Class("like-sheet"u8);
        h.Set(Attr.AriaLabelledBy, "sheet-title"); h.Flag(Attr.Open);
        h.Open(Tag.Div); h.Class("sheet-head"u8);
        h.Open(Tag.H1); h.Class("sheet-title"u8); h.Set(Attr.Id, "sheet-title"); if (TitleValues is { } tv) h.T(titleKey, tv); else h.T(titleKey); h.Close(Tag.H1);
        new LinkButton(closeHref, "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true, Dialog = CrossGoesBack, Back = !Over && !CrossGoesBack }.Write(ref h);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8);
        foreach (var b in body) b.Write(ref h);
        h.Close(Tag.Div);
        if (!AsSheet || start.Length + end.Length > 0)
        {
            var one = AsSheet && start.Length == 0 && end.Length == 1;
            h.Open(Tag.Div); h.Class("sheet-foot"u8); if (one) h.Class("one-key"u8); if (FootLine is not null) h.Class("with-line"u8);
            if (FootLine is not null) { h.Open(Tag.Div); h.Class("sheet-foot-line"u8); FootLine.Write(ref h); h.Close(Tag.Div); }
            if (start.Length > 0) { h.Open(Tag.Div); h.Class("sheet-foot-start"u8); foreach (var s in start) SheetFoot.Key(ref h, s, start: true); h.Close(Tag.Div); }
            h.Open(Tag.Div); h.Class("sheet-foot-end"u8); foreach (var e in end) SheetFoot.Key(ref h, e, start: false); h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Open(Tag.I); h.Class("sheet-end"u8); h.Flag(Attr.Hidden); h.Close(Tag.I);       // the mark that the browser has read the whole card: a phone's small dialog page shows only then (decision 722)
        h.Close(Tag.Dialog);
    }
}

/// <summary>Placed in the foot of a dialog, a quiet button is the white one (a row of three quiet words had no edge), and the icon button at the start folds its words away on a phone (<c>fold</c>).</summary>
internal static class SheetFoot
{
    public static void Key(ref Html h, IComponent c, bool start)
    {
        switch (c)
        {
            case Button b: b.WriteSlot(ref h, b.IconOnly, start && b.IconName is not null && !b.IconOnly ? "fold" : null, as_: b.Kind == ButtonKind.Quiet && !b.IconOnly ? ButtonKind.Tonal : null); break;
            case LinkButton l: l.WriteSlot(ref h, l.IconOnly, start && l.IconName is not null && !l.IconOnly ? "fold" : null, as_: l.Kind == ButtonKind.Quiet && !l.IconOnly ? ButtonKind.Tonal : null); break;
            default: c.Write(ref h); break;
        }
    }
}

/// <summary>
/// The question before something that cannot be undone (<c>confirmDialog()</c> of 0.x), as a small dialog page. The button names the action, never just "OK". The question text may hold
/// <c>{name}</c>, filled with a word of the page itself (the title of the entry), encoded. "Cancel" leads back; the button posts to <paramref name="action"/>.
/// </summary>
public sealed class Confirm(string titleKey, string questionKey, string? questionName, string? questionValue, string confirmKey, string action, string cancelHref, bool danger = true) : IComponent
{
    internal string CancelHref => cancelHref;

    /// <summary>Fields that travel with the post (the entry's id is in the address; this is for anything else).</summary>
    public IReadOnlyList<(string Name, string Value)> Fields { get; init; } = [];

    /// <summary>Words of the page that fill places of the title: the question names the thing ("Delete 3 entries for good?", decision 485).</summary>
    public (string Name, string Value)[]? TitleValues { get; init; }

    /// <summary>The words of the question when it is made of more than one place ({titles}); they stand with <c>questionName</c>.</summary>
    public (string Name, string Value)[]? QuestionValues { get; init; }

    /// <summary>
    /// The icon of the button, named by the caller (<see cref="Ic.Trash"/> for a delete). Null: a danger button has none (it may be "Switch off" or "Block", where a bin is wrong), another button has the tick.
    /// </summary>
    public string? IconName { get; init; }

    private sealed class Question(string key, string? name, string? value, (string Name, string Value)[]? values) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.P); h.Class("muted"u8);
            if (values is not null) h.T(key, values); else if (name is not null && value is not null) h.T(key, name, value); else h.T(key);
            h.Close(Tag.P);
        }
    }

    public void Write(ref Html h)
    {
        const string id = "confirm-form";
        var hidden = new IComponent[Fields.Count];
        for (var i = 0; i < hidden.Length; i++) hidden[i] = new HiddenField(Fields[i].Name, Fields[i].Value);
        new DialogCard(titleKey, cancelHref,
            [new Question(questionKey, questionName, questionValue, QuestionValues), new Form(action, hidden) { Id = id, Layout = "" }],
            [],
            [new LinkButton(cancelHref, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button(confirmKey, danger ? ButtonKind.Confirm : ButtonKind.Primary) { FormId = id, IconName = IconName ?? (danger ? null : Ic.Check) }],
            size: 's') { TitleValues = TitleValues }.Write(ref h);
    }
}

/// <summary>The colours offered beside the app's own (<c>ACCENT_PRESETS</c> of 0.x): calm, far apart on the wheel, each readable with its derived text.</summary>
public static class AccentPresets
{
    public static readonly string[] All = ["#1e6fd9", "#00897b", "#2e7d32", "#f9a825", "#ef6c00", "#d32f2f", "#c2185b", "#7b1fa2", "#546e7a"];

    /// <summary>The file of the dots of the presets, made from the list above at start (so no colour value is written by hand, COLOR-01).</summary>
    public const string SwatchFile = "swatches.css";

    internal static byte[] SwatchCss() =>
        System.Text.Encoding.UTF8.GetBytes(string.Concat(All.Select(c => $".swatch-dot.sw-{c[1..]}{{--own:{c};background:var(--own)}}\n")));
}

/// <summary>
/// The person's own colour (COLOR-01, <c>colorPicker()</c> of 0.x) without script: round swatches in a radio group, the first the app's own colour (posted as an empty value), then the presets, last a free choice
/// through the browser's own colour input. A person who chose a colour of their own sees it in the last swatch. The page reads the answer with <see cref="Read"/>: a free choice wins when it was changed.
/// </summary>
public sealed class ColorChoice(string labelKey, string hintKey, FormState state, string current) : IComponent
{
    public const string Name = "accent", Custom = "accent_custom", CustomWas = "accent_custom_was", FreeStart = "#888888", Hub = "hub";

    /// <summary>The words of "as at the hub" (decision 1138): one more choice under the swatches, posted as <see cref="Hub"/>. Null (the default): not offered.</summary>
    public string? HubText { get; init; }

    private static readonly Attr DataApart = Attr.Data("apart");

    /// <summary>The colour is for a thing, not for the pages (the sign of an installed app): choosing one leaves the page as it is. False (the default): the page follows at once.</summary>
    public bool Apart { get; init; }

    private static bool IsHex(string v) => v.Length == 7 && v[0] == '#' && v.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    /// <summary>What the form says: <c>#rrggbb</c> in lower case, an empty text for the app's own colour, null when the value is not a colour at all.</summary>
    public static string? Read(FormData form) => Decide(form.Get(Custom), form.Get(CustomWas), form.Get(Name));

    private static string? Decide(string custom, string customWas, string chosen)
    {
        if (custom != customWas) return IsHex(custom) ? custom.ToLowerInvariant() : null;     // the free colour was changed: it is the choice
        return chosen.Length == 0 || chosen == Hub ? chosen : IsHex(chosen) ? chosen.ToLowerInvariant() : null;
    }

    public void Write(ref Html h)
    {
        h.Use(AccentPresets.SwatchFile); h.Use("c/Color.js"); h.Use("c/Swatch.css");
        // after a failed post: what was entered; else the colour the person has now
        var shown = state.Owns(h.FormId) ? (Decide(state.ValueIn(h.FormId, Custom), state.ValueIn(h.FormId, CustomWas), state.ValueIn(h.FormId, Name)) ?? "") : current;
        var preset = shown.Length == 0 || shown == Hub || Array.IndexOf(AccentPresets.All, shown) >= 0;
        // <b-color> is the field itself: with script a choice shows at once on the page (Color.js); without it the choice shows after saving
        h.Open(Tag.BColor); h.Class("field"u8); if (Apart) h.Flag(DataApart);
        h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.AriaHidden, "true"); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("swatches"u8); h.Class("keys"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, labelKey);
        Swatch(ref h, "", null, shown.Length == 0);
        foreach (var colour in AccentPresets.All) Swatch(ref h, colour, colour, shown == colour);
        h.Open(Tag.Label); h.Class("swatch-pick"u8); if (!preset) h.Class("on"u8); h.AttrT(Attr.Title, "color.custom");
        h.Open(Tag.Input); h.Set(Attr.Type, "color"); h.Set(Attr.NameOf, Custom); h.Set(Attr.Value, preset ? FreeStart : shown); h.AttrT(Attr.AriaLabel, "color.custom");
        h.Open(Tag.Span); h.Class("swatch-dot"u8); h.Class("free"u8); if (!preset) h.Class("chosen"u8);
        Icon.WriteSmall(ref h, preset ? Ic.Plus : Ic.Edit);
        h.Close(Tag.Span);
        h.Close(Tag.Label);
        h.Close(Tag.Div);
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, CustomWas); h.Set(Attr.Value, preset ? FreeStart : shown);
        if (HubText is not null)
        {
            h.Open(Tag.Label); h.Class("as-hub"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, Name); h.Set(Attr.Value, Hub); if (shown == Hub) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.Text(HubText); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Open(Tag.Span); h.Class("field-hint"u8); h.T(hintKey); h.Close(Tag.Span);
        h.Close(Tag.BColor);
    }

    private static void Swatch(ref Html h, string value, string? colour, bool on)
    {
        h.Open(Tag.Label); h.Class("swatch-pick"u8);
        if (colour is null) h.AttrT(Attr.Title, "color.app"); else h.Set(Attr.Title, colour);
        h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, Name); h.Set(Attr.Value, value);
        if (colour is null) h.AttrT(Attr.AriaLabel, "color.app"); else h.Set(Attr.AriaLabel, colour);
        if (on) h.Flag(Attr.Checked);
        h.Open(Tag.Span); h.Class("swatch-dot"u8);
        if (colour is null) h.Class("app"u8); else h.Class("sw-" + colour[1..]);
        Icon.WriteSmall(ref h, Ic.Check, "pick-tick");
        h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}
