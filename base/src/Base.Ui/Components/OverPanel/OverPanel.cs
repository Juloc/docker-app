using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A panel over a thing that has to stay in sight while a person chooses: the settings of a video that goes on playing, the look of the page of a book. It floats at the right end over the thing (nothing gets darker, nothing moves), and on a phone held upright it is a sheet
/// from below. It is a popover of the browser: a key with <c>popovertarget</c> opens it, a press beside it or Escape closes it, one closes the other, all without script. A panel that a line of another one opens (<see cref="OverOpens"/>) lies in its place and its arrow leads
/// back; it is written AFTER the panel it is opened from, in the same parent.
/// <para>Where it stands is said by the page on an element around it, as custom properties: <c>--over-top</c> or <c>--over-bottom</c> (one of both), <c>--over-end</c>, <c>--over-w</c>, <c>--over-max</c> (its greatest height), <c>--over-sheet</c> (that of the sheet) and
/// <c>--over-fill</c> (a video shines through a little).</para>
/// <para>For a question the page waits for, or a form with a key that saves, take a dialog; for a panel that is an address, <see cref="SidePanel"/>.</para>
/// </summary>
/// <param name="id">The id its keys name in <c>popovertarget</c>.</param>
/// <param name="titleKey">Its heading (a text key), which names it for a screen reader too.</param>
/// <param name="body">Lines: <see cref="OverOpens"/>, <see cref="OverPicks"/>, <see cref="OverSwitch"/>, <see cref="OverRange"/>, <see cref="OverGroup"/>; or any other part.</param>
public sealed class OverPanel(string id, string titleKey, params IComponent[] body) : IComponent
{
    /// <summary><c>data-…</c> attributes the page's own program finds it by.</summary>
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];

    /// <summary>Open in its place in the page (for the catalogue). A page never sets it.</summary>
    public bool Held { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("over-panel"u8); if (Held) h.Class("held"u8); else h.Set(Attr.Popover, "auto");
        h.Set(Attr.Id, id); h.Set(Attr.Role, Held ? "group" : "dialog"); h.AttrT(Attr.AriaLabel, titleKey); Put(ref h, Data);
        h.Open(Tag.Div); h.Class("over-head"u8);
        h.Open(Tag.H2); h.T(titleKey); h.Close(Tag.H2);
        h.Open(Tag.Button); h.Class("btn icon-only over-key"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, id); h.Set(Attr.PopoverTargetAction, "hide"); h.AttrT(Attr.AriaLabel, "common.close");
        Icon.Write(ref h, Ic.X, "over-x"); Icon.Write(ref h, Ic.Left, "over-back");
        h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("over-body"u8);
        foreach (var part in body) part.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    internal static void Put(ref Html h, IReadOnlyList<(string Name, string Value)> data) { foreach (var (name, value) in data) h.Set(Attr.Data(name), value); }
}

/// <summary>A small heading between the lines of an <see cref="OverPanel"/>.</summary>
public sealed class OverGroup(string titleKey) : IComponent
{
    public void Write(ref Html h) { h.Open(Tag.H3); h.Class("over-group"u8); h.T(titleKey); h.Close(Tag.H3); }
}

/// <summary>A line of an <see cref="OverPanel"/> that opens another one: its name, what is chosen there, an arrow.</summary>
/// <param name="panelId">The id of the panel it opens.</param>
/// <param name="textKey">Its name (a text key).</param>
public sealed class OverOpens(string panelId, string textKey) : IComponent
{
    /// <summary>What is chosen there, as text.</summary>
    public string? Value { get; init; }

    /// <summary><c>data-…</c> attributes of the value, so a program can keep it true.</summary>
    public IReadOnlyList<(string Name, string Value)> ValueData { get; init; } = [];
    public string? IconName { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Button); h.Class("over-line"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, panelId);
        if (IconName is not null) Icon.Write(ref h, IconName);
        h.Open(Tag.Span); h.Class("over-name"u8); h.T(textKey); h.Close(Tag.Span);
        if (Value is not null || ValueData.Count > 0) { h.Open(Tag.Span); h.Class("over-value"u8); OverPanel.Put(ref h, ValueData); if (Value is not null) h.Text(Value); h.Close(Tag.Span); }
        Icon.Write(ref h, Ic.Right);
        h.Close(Tag.Button);
    }
}

/// <summary>A line of an <see cref="OverPanel"/> that does something at once (a key of the page's program), or leads somewhere (<see cref="Href"/>).</summary>
/// <param name="textKey">Its name (a text key).</param>
public sealed class OverAct(string textKey) : IComponent
{
    public string? IconName { get; init; }
    public string? Href { get; init; }

    /// <summary>The address is a file to keep.</summary>
    public bool Download { get; init; }

    /// <summary>The name as text instead of the key.</summary>
    public string? Text { get; init; }

    /// <summary>What stands at its end: a time, a number.</summary>
    public string? Note { get; init; }

    /// <summary>On or off, for a key that switches something; null for one that does not.</summary>
    public bool? Pressed { get; init; }

    /// <summary>The place one is at, for a line that leads somewhere (the chapter that is open).</summary>
    public bool Current { get; init; }
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Open(Href is null ? Tag.Button : Tag.A); h.Class("over-line"u8);
        if (Href is null) h.Set(Attr.Type, "button"); else { h.Set(Attr.Href, Href); if (Download) h.Flag(Attr.Download); }
        if (Pressed is { } on) h.Set(Attr.AriaPressed, on ? "true" : "false");
        if (Current) h.Set(Attr.AriaCurrent, "true");
        OverPanel.Put(ref h, Data);
        if (IconName is not null) Icon.Write(ref h, IconName);
        h.Open(Tag.Span); h.Class("over-name"u8); if (Text is not null) h.Text(Text); else h.T(textKey); h.Close(Tag.Span);
        if (Note is not null) { h.Open(Tag.Span); h.Class("over-value"u8); h.Text(Note); h.Close(Tag.Span); }
        h.Close(Href is null ? Tag.Button : Tag.A);
    }
}

/// <summary>One of the choices of <see cref="OverPicks"/>.</summary>
/// <param name="Value">What its radio button holds.</param>
/// <param name="TextKey">Its name (a text key), unless <see cref="Text"/> is given.</param>
public sealed record OverPick(string Value, string? TextKey = null)
{
    /// <summary>The name as text (a language, a track of a file).</summary>
    public string? Text { get; init; }

    /// <summary>What stands before the name: a flag, a swatch.</summary>
    public IComponent? Lead { get; init; }

    /// <summary>What stands at its end, quiet: the format of a track.</summary>
    public string? Note { get; init; }
    public bool Chosen { get; init; }
    public bool Off { get; init; }
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];
}

/// <summary>One choice out of a few, as lines of an <see cref="OverPanel"/>: the chosen one wears the accent and a tick. They are radio buttons, so arrow keys go through them and a program hears <c>change</c>.</summary>
/// <param name="name">The name of the radio buttons.</param>
/// <param name="labelKey">What is chosen (a text key, for a screen reader).</param>
/// <param name="picks">The choices.</param>
public sealed class OverPicks(string name, string labelKey, IReadOnlyList<OverPick> picks) : IComponent
{
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("over-lines"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, labelKey); OverPanel.Put(ref h, Data);
        foreach (var pick in picks)
        {
            h.Open(Tag.Label); h.Class("over-line"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, pick.Value); if (pick.Chosen) h.Flag(Attr.Checked); if (pick.Off) h.Flag(Attr.Disabled); OverPanel.Put(ref h, pick.Data); h.Close(Tag.Input);
            pick.Lead?.Write(ref h);
            h.Open(Tag.Span); h.Class("over-name"u8); if (pick.Text is { } text) h.Text(text); else h.T(pick.TextKey ?? throw new InvalidOperationException("A choice has a name.")); h.Close(Tag.Span);
            if (pick.Note is { } note) { h.Open(Tag.Span); h.Class("over-value"u8); h.Text(note); h.Close(Tag.Span); }
            Icon.Write(ref h, Ic.Check, "over-tick");
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>Something that is on or off, as a line of an <see cref="OverPanel"/>.</summary>
public sealed class OverSwitch(string name, string textKey, bool on) : IComponent
{
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Open(Tag.Label); h.Class("over-line"u8);
        h.Open(Tag.Span); h.Class("over-name"u8); h.T(textKey); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("switch bare"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.NameOf, name); if (on) h.Flag(Attr.Checked); OverPanel.Put(ref h, Data); h.Close(Tag.Input);
        h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}

/// <summary>A number one pulls, as a line of an <see cref="OverPanel"/>: its name and the number, and the slider of the family under them. The number follows the knob (<c>kit.js</c>).</summary>
/// <param name="name">The name of the field.</param>
/// <param name="textKey">Its name (a text key).</param>
public sealed class OverRange(string name, string textKey, decimal min, decimal max, decimal value) : IComponent
{
    private static readonly Attr Number = Attr.Data("over-number");

    public decimal Step { get; init; } = 1;

    /// <summary>What stands behind the number: " px", " %".</summary>
    public string Unit { get; init; } = "";
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];

    private static string N(decimal number) => number.ToString("0.##", CultureInfo.InvariantCulture);

    public void Write(ref Html h)
    {
        var filled = (int)Math.Round((Math.Clamp(value, min, max) - min) * 100 / (max - min));
        h.Open(Tag.Label); h.Class("over-range"u8);
        h.Open(Tag.Span); h.Class("over-name"u8); h.T(textKey); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("over-value"u8); h.Set(Number, Unit); h.Text(N(value) + Unit); h.Close(Tag.Span);
        h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, filled);
        h.Set(Attr.Type, "range"); h.Set(Attr.NameOf, name); h.Set(Attr.Min, N(min)); h.Set(Attr.Max, N(max)); h.Set(Attr.Step, N(Step)); h.Set(Attr.Value, N(value)); OverPanel.Put(ref h, Data); h.Close(Tag.Input);
        h.Close(Tag.Label);
    }
}

/// <summary>A number with a key on both sides that makes it smaller or larger, as a line of an <see cref="OverPanel"/>: how much later the sound comes, a size with few steps. The page's program does the counting.</summary>
/// <param name="textKey">Its name (a text key).</param>
/// <param name="value">The number as it is written, with its unit.</param>
/// <param name="lessKey">The name of the key before it (a text key).</param>
/// <param name="moreKey">The name of the key after it (a text key).</param>
public sealed class OverStep(string textKey, string value, string lessKey, string moreKey) : IComponent
{
    public IReadOnlyList<(string Name, string Value)> ValueData { get; init; } = [];
    public IReadOnlyList<(string Name, string Value)> LessData { get; init; } = [];
    public IReadOnlyList<(string Name, string Value)> MoreData { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("over-step"u8);
        h.Open(Tag.Span); h.Class("over-name"u8); h.T(textKey); h.Close(Tag.Span);
        Key(ref h, lessKey, Ic.Minus, LessData);
        h.Open(Tag.Span); h.Class("over-value"u8); h.Set(Attr.AriaLive, "polite"); OverPanel.Put(ref h, ValueData); h.Text(value); h.Close(Tag.Span);
        Key(ref h, moreKey, Ic.Plus, MoreData);
        h.Close(Tag.Div);
    }

    private static void Key(ref Html h, string word, string icon, IReadOnlyList<(string Name, string Value)> data)
    {
        h.Open(Tag.Button); h.Class("btn icon-only over-key"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, word); h.AttrT(Attr.Title, word); OverPanel.Put(ref h, data); Icon.Write(ref h, icon); h.Close(Tag.Button);
    }
}

/// <summary>How large an <see cref="OverKey"/> is: the usual 44 px, 56 px for the keys that matter while it plays, 72 px in the accent for the one main key, and that key in a bar, 48 px.</summary>
public enum OverKeySize { Usual, Large, Main, MainInBar }

/// <summary>
/// A round key with a sign over a thing that has to stay in sight (a video, a book, a cover): play, back, the next one. It has no plate of its own, so that the thing stays free; the main one wears the accent.
/// With two signs (<see cref="OtherIcon"/>) it shows the second one while the page's program has set <c>data-on</c> on it: play and pause, a heart and a filled one.
/// </summary>
/// <param name="textKey">Its name (a text key), for the hint and a screen reader.</param>
/// <param name="iconName">Its sign.</param>
public sealed class OverKey(string textKey, string iconName) : IComponent
{
    public string? OtherIcon { get; init; }
    public OverKeySize Size { get; init; }

    /// <summary>On or off, for a key that switches something; null for one that does not.</summary>
    public bool? Pressed { get; init; }

    /// <summary>The id of the panel it opens and closes.</summary>
    public string? Opens { get; init; }
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Open(Tag.Button); h.Class("btn icon-only over-key"u8); if (Size == OverKeySize.Large) h.Class("large"u8); else if (Size == OverKeySize.Main) h.Class("go main"u8); else if (Size == OverKeySize.MainInBar) h.Class("go in-bar"u8); if (OtherIcon is not null) h.Class("two"u8);
        h.Set(Attr.Type, "button"); if (Opens is not null) h.Set(Attr.PopoverTarget, Opens); if (Pressed is { } on) h.Set(Attr.AriaPressed, on ? "true" : "false");
        h.AttrT(Attr.AriaLabel, textKey); h.AttrT(Attr.Title, textKey); OverPanel.Put(ref h, Data);
        Icon.Write(ref h, iconName); if (OtherIcon is not null) Icon.Write(ref h, OtherIcon);
        h.Close(Tag.Button);
    }
}

/// <summary>
/// A key with a sign and a word over or beside a thing that stays in sight: what one can choose. The word stands beside the sign; an element around the keys sets <c>--tool-way: column</c> where it is to stand under it (the row of keys of a phone).
/// </summary>
/// <param name="textKey">Its word (a text key).</param>
/// <param name="iconName">Its sign.</param>
public sealed class OverTool(string textKey, string iconName) : IComponent
{
    /// <summary>The word as text instead of the key (a speed that is chosen); <paramref name="textKey"/> names it then.</summary>
    public string? Text { get; init; }

    /// <summary><c>data-…</c> attributes of the word, so a program can keep it true.</summary>
    public IReadOnlyList<(string Name, string Value)> TextData { get; init; } = [];
    public bool? Pressed { get; init; }
    public string? Opens { get; init; }
    public string? Href { get; init; }
    public IReadOnlyList<(string Name, string Value)> Data { get; init; } = [];

    public void Write(ref Html h)
    {
        var tag = Href is null ? Tag.Button : Tag.A;
        h.Open(tag); h.Class("btn over-tool"u8); if (Href is null) h.Set(Attr.Type, "button"); else h.Set(Attr.Href, Href);
        if (Opens is not null) h.Set(Attr.PopoverTarget, Opens); if (Pressed is { } on) h.Set(Attr.AriaPressed, on ? "true" : "false");
        if (Text is not null) h.AttrT(Attr.AriaLabel, textKey); OverPanel.Put(ref h, Data);
        Icon.Write(ref h, iconName);
        h.Open(Tag.Span); OverPanel.Put(ref h, TextData); if (Text is not null) h.Text(Text); else h.T(textKey); h.Close(Tag.Span);
        h.Close(tag);
    }
}
