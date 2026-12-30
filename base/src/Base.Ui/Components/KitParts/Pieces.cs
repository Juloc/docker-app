namespace Base.Ui;

// ---- the parts of a page's head ----

/// <summary>The one title of a page on its own (<c>h1.page-title</c>), with a second line when there is one. <see cref="PageHead"/> adds the way back and the actions.</summary>
public sealed class PageTitle(string? titleKey, string? titleText = null, string? subKey = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.H1); h.Class("page-title"u8); PartWords.Put(ref h, titleKey, titleText); h.Close(Tag.H1);
        if (subKey is not null) { h.Open(Tag.P); h.Class("page-sub"u8); h.T(subKey); h.Close(Tag.P); }
    }
}

/// <summary>The title of a page of one thing with a round picture before it (<see cref="Avatar"/>), a second line and, at the right, what stands there (tags, a button).</summary>
public sealed class TitleRow(IComponent lead, string? titleKey, string? titleText, IComponent? sub, params IComponent[] end) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("title-row"u8);
        lead.Write(ref h);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.H1); h.Class("page-title"u8); PartWords.Put(ref h, titleKey, titleText); h.Close(Tag.H1);
        if (sub is not null) { h.Open(Tag.P); h.Class("page-sub"u8); sub.Write(ref h); h.Close(Tag.P); }
        h.Close(Tag.Div);
        foreach (var e in end) e.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The way back above a page: an arrow and a word, one link to the page it came from (<c>back-link</c>). The desktop shell has none; a phone has no side menu, so it shows it.</summary>
public sealed class BackLink(string href, string labelKey = "common.back") : IComponent
{
    /// <summary>Only from 900 px: for a link in the page's body where a phone's bar has its own arrow already (the page also says <see cref="PageBody.Back"/>). Default false.</summary>
    public bool WideOnly { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("back-link"u8); if (WideOnly) h.Class("wide-only"u8); h.Set(Attr.Href, href);
        Icon.WriteSmall(ref h, Ic.Left);
        h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}

/// <summary>The big head of a page about one thing: a large round tile with an icon in a tone, the name, a second line and the tags at the right (<c>big-head</c>).</summary>
public sealed class BigHeader(string icon, string tone, IComponent title, IComponent? sub, params IComponent[] tags) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("big-head"u8);
        h.Open(Tag.Span); h.Class("dot"u8); h.Class("big"u8); if (tone.Length > 0) h.Class(tone); Icon.Write(ref h, icon); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.H1); h.Class("page-title"u8); title.Write(ref h); h.Close(Tag.H1);
        if (sub is not null) { h.Open(Tag.P); h.Class("page-sub"u8); sub.Write(ref h); h.Close(Tag.P); }
        h.Close(Tag.Div);
        foreach (var t in tags) t.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>One step of a <see cref="Breadcrumb"/>: a link (or, for the last step, none) and its words as a key or a text.</summary>
public readonly record struct Crumb(string? Href, string? TextKey, string? Text = null);

/// <summary>Where the page is in a tree of places (<c>crumbs</c>): links, and the last step plain and marked as the current page. A list for a screen reader; the separators are drawn by the style.</summary>
public sealed class Breadcrumb(string labelKey, params Crumb[] steps) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Nav); h.Class("crumbs"u8); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Ol);
        for (var i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            h.Open(Tag.Li);
            if (step.Href is not null && i < steps.Length - 1) { h.Open(Tag.A); h.Set(Attr.Href, step.Href); PartWords.Put(ref h, step.TextKey, step.Text); h.Close(Tag.A); }
            else { h.Open(Tag.Span); if (i == steps.Length - 1) h.Set(Attr.AriaCurrent, "page"); PartWords.Put(ref h, step.TextKey, step.Text); h.Close(Tag.Span); }
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
        h.Close(Tag.Nav);
    }
}

// ---- fields ----

/// <summary>Two fields side by side (<c>fld-pair</c>), also on a phone: two columns of the same width that may shrink (a date and a time, a port and a protocol).</summary>
public sealed class FieldPair(IComponent first, IComponent second) : IComponent
{
    /// <summary>The first field is a short one (a number before its unit): at most 7 rem, the second takes the rest; the two start on the same line. false (the default): two equal columns.</summary>
    public bool NarrowFirst { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("fld-pair"u8); if (NarrowFirst) { h.Use("c/FieldForms.css"); h.Class("narrow-first"u8); }
        first.Write(ref h); second.Write(ref h); h.Close(Tag.Div);
    }
}

// ---- small marks ----

/// <summary>
/// The chip of a state that is not final (<c>schip</c>): "asked", "certificate pending", "done", "failed". <c>wait</c> turns a small ring, <c>ok</c> carries a check, <c>fail</c> a cross, <c>paused</c> (quiet) a pause mark; the words say it too, so it does not rely on colour.
/// </summary>
public sealed class StateChip : IComponent
{
    private readonly string? _textKey, _text;
    private readonly string _state;

    public StateChip(string textKey, string state = "wait") { _textKey = textKey; _state = state; }

    private StateChip(string? textKey, string? text, string state) { _textKey = textKey; _text = text; _state = state; }

    /// <summary>A state chip with a ready text (a fact of the page such as "VPN · NL", encoded when written) instead of a text key.</summary>
    public static StateChip OfText(string text, string state = "wait") => new(null, text ?? throw new ArgumentNullException(nameof(text)), state);

    public void Write(ref Html h)
    {
        if (_state is not ("wait" or "ok" or "fail" or "paused")) throw new ArgumentException("A state chip has no state '" + _state + "' (wait, ok, fail or paused).", "state");
        h.Gap(); h.Open(Tag.Span); h.Class("schip"u8); h.Class(_state);
        if (_state == "wait") { h.Open(Tag.I); h.Close(Tag.I); }
        else Icon.WriteSmall(ref h, _state switch { "ok" => Ic.Check, "paused" => Ic.Pause, _ => Ic.X });
        PartWords.Put(ref h, _textKey, _text);
        h.Close(Tag.Span); h.Gap();
    }
}

/// <summary>
/// A tag that counts down to a moment ("in 12 minutes", <c>kit countdown</c>): it is the distance from now written at the time of the page, so it is as old as the page; calm far away, <c>warn</c> within the hour, <c>danger</c> when the moment has passed.
/// </summary>
public sealed class CountdownTag(DateTimeOffset at) : IComponent
{
    /// <summary>The tone of a tag with this much time left: empty (more than an hour), <c>warn</c> (an hour or less), <c>danger</c> (nothing left).</summary>
    public static string ToneOf(TimeSpan left) => left <= TimeSpan.Zero ? "danger" : left <= TimeSpan.FromHours(1) ? "warn" : "";

    /// <summary>The moment taken as now, for a part shown with a fixed moment (the catalogue); the page's now when null.</summary>
    public DateTimeOffset? Now { get; init; }

    public void Write(ref Html h)
    {
        var now = Now ?? h.Context.Now;
        var tone = ToneOf(at - now);
        h.Gap(); h.Open(Tag.Span); h.Class("badge"u8); h.Class("countdown"u8); h.Class(Badge.ClassOf(tone.Length > 0 ? tone : "accent"));
        Icon.WriteSmall(ref h, Ic.Clock);
        h.Ago(at, now);
        h.Close(Tag.Span); h.Gap();
    }
}

/// <summary>The words of something that is late: red text and nothing else, no tag and no tint (<c>late-text</c>); the line says it in words, colour only helps.</summary>
public sealed class LateText(string? textKey, string? text = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("late-text"u8); PartWords.Put(ref h, textKey, text); h.Close(Tag.Span);
    }
}

/// <summary>A small round dot in the colour of a category (<c>tint-dot</c>, the colour of a calendar): <see cref="Avatar"/>'s colours 0 to 9. Decoration unless it has a name.</summary>
public sealed class TintDot(int cat) : IComponent
{
    public string? LabelKey { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("tint-dot"u8); h.Class(PartWords.Category(cat));
        if (LabelKey is not null) { h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, LabelKey); } else h.Set(Attr.AriaHidden, "true");
        h.Close(Tag.Span);
    }
}

/// <summary>
/// The days of the week as chips you tick (<c>wdays</c>), two forms (decision 984, <see cref="PartForms.Weekdays"/>): A (the default) seven round keys, B one set-in track in which neighbouring chosen days grow together. It is a checkbox per day under the name of the field with the values 1 (Monday) to 7 (Sunday), posted as a repeated field; it works without script. The week starts on Monday unless
/// <paramref name="sundayFirst"/> says otherwise. The days are the short names of the language (<c>fmt.weekday.N</c>). The seven chips share the row at the same width (at most 46 px each in form A), also on a phone.
/// With <see cref="State"/> the chips are a field of a form (<c>field</c>: the label above in words, what was entered kept after a failed post, the error in words under them, FORM-01, FORM-02).
/// </summary>
public sealed class WeekdayChips(string name, string labelKey, IReadOnlyCollection<int>? chosen = null, bool sundayFirst = false) : IComponent
{
    private static readonly string[] WeekdayKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];
    private static readonly string[] PlainKeys = ["", "wdays.1", "wdays.2", "wdays.3", "wdays.4", "wdays.5", "wdays.6", "wdays.7"];

    /// <summary>The state of the form the chips stand in: they then write a field around themselves with the label above and the error under them.</summary>
    public FormState? State { get; init; }

    /// <summary>The words above the chips when they are a field (<see cref="State"/>); without it <paramref name="labelKey"/> is used.</summary>
    public string? FieldLabelKey { get; init; }

    /// <summary>The names of the days without the full stop (<c>Mo</c> in place of <c>Mo.</c>), for the narrow chip.</summary>
    public bool Plain { get; init; }

    /// <summary>The form of these chips: <see cref="PartForm.App"/> (the default) is what <see cref="Look.Forms"/> says.</summary>
    public PartForm Form { get; init; }

    public void Write(ref Html h)
    {
        var error = State?.Error(name);
        var days = State is { } st && st.Owns(h.FormId) ? [.. st.ValuesIn(h.FormId, name, null).Select(v => int.TryParse(v, out var d) ? d : 0)] : chosen;
        if (State is not null)
        {
            FieldFrame.Begin(ref h, error);
            h.Open(Tag.Span); h.Class("field-label"u8); h.T(FieldLabelKey ?? labelKey); h.Close(Tag.Span);
        }
        h.Open(Tag.Div); h.Class("chips"u8); h.Class("wdays"u8); if (PartForms.Of(Form, h.Forms.Weekdays) == PartForm.B) h.Class("f-b"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        for (var i = 0; i < 7; i++)
        {
            var day = sundayFirst ? (i == 0 ? 7 : i) : i + 1;
            var on = days?.Contains(day) == true;
            h.Gap(); h.Open(Tag.Label); h.Class("chip"u8); if (on) h.Class("on"u8);
            h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, PartWords.Number(day)); if (on) h.Flag(Attr.Checked); h.Close(Tag.Input);
            h.Open(Tag.Span); h.T(Plain ? PlainKeys[day] : WeekdayKeys[day]); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        if (State is not null) FieldFrame.End(ref h, "f-" + name, null, error);
    }
}

/// <summary>One box of <see cref="CheckChips"/>: the value posted, the words shown (data, encoded) and an optional colour 0 to 9 for the dot before the words (another number falls back to 0).</summary>
public sealed record CheckChip(string Value, string Text, int? Cat = null)
{
    /// <summary>The symbol of the chip; form A has a <see cref="TintDot"/> in its colour without one, form B a bookmark.</summary>
    public string? IconName { get; init; }
}

/// <summary>
/// Choices from data as chips you tick (<c>chips cchips</c>), two forms (decision 984, <see cref="PartForms.Chips"/>): A (the default) a key with its symbol, tinted and with a check when ticked; B tiles with a coloured symbol and a box. They are used for example a person's own labels in a form: a checkbox per item under the name of the field, posted as a repeated field with the item's value; it works without script.
/// The chips wrap onto more lines, a ticked one has the chosen look, the focused one a ring, and the hit area is 44 px high. <see cref="CheckChip.Cat"/> is the colour.
/// <paramref name="chosen"/> holds the values ticked at the start. With <see cref="State"/> the chips are a field of a form (the label above in words, what was entered kept after a failed post, the error in words under them, FORM-01, FORM-02).
/// </summary>
public sealed class CheckChips(string name, string labelKey, IReadOnlyList<CheckChip> items, IReadOnlyCollection<string>? chosen = null) : IComponent
{
    /// <summary>The state of the form the chips stand in: they then write a field around themselves with the label above and the error under them.</summary>
    public FormState? State { get; init; }

    /// <summary>The words above the chips when they are a field (<see cref="State"/>); without it <paramref name="labelKey"/> is used.</summary>
    public string? FieldLabelKey { get; init; }

    /// <summary>The form of these chips: <see cref="PartForm.App"/> (the default) is what <see cref="Look.Forms"/> says.</summary>
    public PartForm Form { get; init; }

    public void Write(ref Html h)
    {
        var tiles = PartForms.Of(Form, h.Forms.Chips) == PartForm.B;
        var error = State?.Error(name);
        IReadOnlyCollection<string>? ticked = State is { } st && st.Owns(h.FormId) ? st.ValuesIn(h.FormId, name, null) : chosen;
        if (State is not null)
        {
            FieldFrame.Begin(ref h, error);
            h.Open(Tag.Span); h.Class("field-label"u8); h.T(FieldLabelKey ?? labelKey); h.Close(Tag.Span);
        }
        h.Open(Tag.Div); h.Class("chips"u8); h.Class("wraps"u8); h.Class("cchips"u8); if (tiles) h.Class("f-b"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var item in items)
        {
            var on = ticked?.Contains(item.Value) == true;
            h.Gap(); h.Open(Tag.Label); h.Class("chip"u8); if (on) h.Class("on"u8); if (item.Cat is { } own) h.Class(PartWords.Category(own));
            h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, item.Value); if (on) h.Flag(Attr.Checked); h.Close(Tag.Input);
            if (tiles)
            {
                h.Open(Tag.Span); h.Class("cc-ic"u8); Icon.Write(ref h, item.IconName ?? Ic.Bookmark); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("cc-box"u8); Icon.Write(ref h, Ic.Check); h.Close(Tag.Span);
                h.Open(Tag.B); h.Text(item.Text); h.Close(Tag.B);
            }
            else
            {
                if (item.IconName is not null) Icon.Write(ref h, item.IconName);
                else if (item.Cat is { } cat) new TintDot(cat).Write(ref h);
                h.Open(Tag.Span); h.Text(item.Text); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("cc-ok"u8); Icon.Write(ref h, Ic.Check); h.Close(Tag.Span);
            }
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        if (State is not null) FieldFrame.End(ref h, "f-" + name, null, error);
    }
}
