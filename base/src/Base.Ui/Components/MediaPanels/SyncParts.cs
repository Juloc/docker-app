namespace Base.Ui;

/// <summary>How two places stand to each other: the same, one is ahead (it goes over by itself), something needs the person, or the other place does not have it.</summary>
public enum SyncMood { InStep, OnItsWay, Attention, NotThere }

/// <summary>Whether an account elsewhere (AniList) and this app agree, as one plate with a sign everybody reads: the green disc with the tick, an arrow, or the warning; the sentence, what comes next, and one key when there is something to do.
/// The colour of "the same" is the app's with <c>--sync-mark</c> and <c>--on-sync-mark</c> (the blue of AniList).</summary>
public sealed class SyncLine(SyncMood mood, IComponent title, IComponent? sub, params IComponent[] keys) : IComponent
{
    /// <summary>One line of words with a small sign, without a plate: over a list or under a form, where the thing itself is the plate.</summary>
    public bool Slim { get; init; }

    /// <summary>Where the whole line leads (from the episodes to the entry); only for a line without keys. Null for nowhere.</summary>
    public string? Href { get; init; }

    public void Write(ref Html h)
    {
        if (Href is not null && keys.Length > 0) throw new InvalidOperationException("A SyncLine that is a link has no keys: a link cannot hold another control.");
        h.Use("c/MediaPanels.css");
        var tag = Href is null ? Tag.Div : Tag.A;
        h.Open(tag); h.Class("sync-line"u8); if (Slim) h.Class("slim"u8); h.Class(mood switch { SyncMood.InStep => "in-step"u8, SyncMood.OnItsWay => "on-way"u8, SyncMood.NotThere => "not-there"u8, _ => "attention"u8 }); if (Href is not null) h.Set(Attr.Href, Href);
        h.Open(Tag.Span); h.Class("sync-sign"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, mood switch { SyncMood.InStep => Ic.Check, SyncMood.OnItsWay => Ic.ArrowRight, SyncMood.NotThere => Ic.Minus, _ => Ic.Bang }); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("sync-words"u8); h.Open(Tag.Strong); title.Write(ref h); h.Close(Tag.Strong); if (sub is not null) { h.Open(Tag.Span); sub.Write(ref h); h.Close(Tag.Span); } h.Close(Tag.Div);
        if (keys.Length > 0) { h.Open(Tag.Div); h.Class("panel-keys"u8); foreach (var k in keys) k.Write(ref h); h.Close(Tag.Div); }
        h.Close(tag);
    }
}

/// <summary>One line of a <see cref="SyncTable"/>: what it is, what stands here and there, and whether both are the same.</summary>
public sealed record SyncRow(string KeyText, string Here, string There, bool Same);

/// <summary>Two places beside each other, line by line: here, there, and between them the sign for "the same" or "goes over". For a person who wants to see what is different.</summary>
public sealed class SyncTable(string hereName, string thereName, params SyncRow[] rows) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Table); h.Class("sync-table"u8);
        h.Open(Tag.Thead); h.Open(Tag.Tr); h.Open(Tag.Td); h.Close(Tag.Td); Head(ref h, hereName); h.Open(Tag.Td); h.Close(Tag.Td); Head(ref h, thereName); h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        foreach (var r in rows)
        {
            h.Open(Tag.Tr); if (!r.Same) h.Class("differs"u8);
            h.Open(Tag.Th); h.Set(Attr.Scope, "row"); h.T(r.KeyText); h.Close(Tag.Th);
            h.Open(Tag.Td); h.Text(r.Here); h.Close(Tag.Td);
            h.Open(Tag.Td); h.Class("sync-mid"u8); h.Open(Tag.Span); h.Class("sync-sign"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, r.Same ? "media.sync.same" : "media.sync.differs"); Icon.WriteSmall(ref h, r.Same ? Ic.Check : Ic.ArrowRight); h.Close(Tag.Span); h.Close(Tag.Td);
            h.Open(Tag.Td); h.Text(r.There); h.Close(Tag.Td);
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody); h.Close(Tag.Table);
    }

    private static void Head(ref Html h, string name) { h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.Text(name); h.Close(Tag.Th); }
}

/// <summary>
/// A whole number with a round key at each side ("- 14 of 25 +"): the number is a field one can also type into, set in between the keys; the script only presses the field's own steps, so without it the field works alone. For a small count (an episode, how often a thing was repeated).
/// </summary>
public sealed class FormStepper(string name, string labelKey, FormState state, int min, int max, int start) : IComponent
{
    /// <summary>What stands behind the number ("of 25"); null for nothing.</summary>
    public string? After { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css"); h.Use("c/FormStepper.js");
        var id = "f-" + name; var invariant = System.Globalization.CultureInfo.InvariantCulture;
        h.Open(Tag.Div); h.Class("field"u8);
        h.Open(Tag.Label); h.Set(Attr.For, id); h.T(labelKey); h.Close(Tag.Label);
        h.Open(Tag.BStepper);
        Key(ref h, Ic.Minus, "-1", "media.stepper.less");
        h.Open(Tag.Span); h.Class("stepper-value"u8);
        h.Open(Tag.Input); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "number"); h.Set(Attr.Inputmode, "numeric"); h.Set(Attr.Min, min.ToString(invariant)); h.Set(Attr.Max, max.ToString(invariant)); h.Set(Attr.Value, state.ValueIn(h.FormId, name, start.ToString(invariant))); h.Close(Tag.Input);
        if (After is not null) { h.Open(Tag.Span); h.Text(After); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Key(ref h, Ic.Plus, "1", "media.stepper.more");
        h.Close(Tag.BStepper);
        h.Close(Tag.Div);
    }

    private static void Key(ref Html h, string icon, string step, string key)
    {
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: true, wide: false); h.Set(Attr.Type, "button"); h.Set(Attr.Data("step"), step); h.AttrT(Attr.AriaLabel, key); h.AttrT(Attr.Title, key);
        Icon.WriteSmall(ref h, icon); h.Close(Tag.Button);
    }
}

/// <summary>What a person says of a title, one plate for each thing (<see cref="OwnTile"/>): beside each other, one under the other on a phone.</summary>
public sealed class OwnTiles(params OwnTile[] tiles) : IComponent
{
    public void Write(ref Html h) { h.Use("c/MediaPanels.css"); h.Open(Tag.Div); h.Class("own-tiles"u8); foreach (var t in tiles) t.Write(ref h); h.Close(Tag.Div); }
}

/// <summary>One plate: the icon and name of the thing, its value large (<see cref="OwnValue"/>) and the keys that change it.</summary>
public sealed class OwnTile(string icon, string titleKey, params IComponent[] children) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("own-tile"u8);
        h.Open(Tag.H3); Icon.WriteSmall(ref h, icon); h.Open(Tag.Span); h.T(titleKey); h.Close(Tag.Span); h.Close(Tag.H3);
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Section);
    }
}

/// <summary>A value large with quiet words behind it ("14 of 25 episodes") and, for a part of a whole, its bar.</summary>
public sealed class OwnValue(string value, string? after = null, (int At, int Of)? bar = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.P); h.Class("own-value"u8); h.Text(value); if (after is not null) { h.Open(Tag.Span); h.Text(after); h.Close(Tag.Span); } h.Close(Tag.P);
        if (bar is { Of: > 0 } b) new Meter(Math.Min(b.At, b.Of), b.Of) { Bare = true, LabelKey = "media.progress" }.Write(ref h);
    }
}

/// <summary>A choice where a press counts at once: submit buttons of one form in a set-in tray, the chosen one raised (a status), or narrow and beside each other (a score of ten). Works without script; it stands inside a <see cref="Form"/>.</summary>
public sealed class PressRow(string name, string labelKey, string chosen, (string Value, string Text)[] choices) : IComponent
{
    /// <summary>All in one line, for numbers.</summary>
    public bool Narrow { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class(Narrow ? "own-scores"u8 : "own-states"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var (value, text) in choices) { h.Open(Tag.Button); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); h.Set(Attr.AriaPressed, value == chosen ? "true" : "false"); h.Text(text); h.Close(Tag.Button); }
        h.Close(Tag.Div);
    }
}

/// <summary>One friendly invitation in the place of a part that needs something first (an account to connect): its large icon, one sentence, why it is worth it, and its key.</summary>
public sealed class InviteCard(string icon, string titleKey, string textKey, params IComponent[] keys) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Section); h.Class("invite"u8);
        h.Open(Tag.Span); h.Class("fact-icon"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, icon); h.Close(Tag.Span);
        h.Open(Tag.H2); h.T(titleKey); h.Close(Tag.H2); h.Open(Tag.P); h.T(textKey); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("panel-keys"u8); foreach (var k in keys) k.Write(ref h); h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>The choice of a <see cref="PressRow"/> as a field of a form that is saved with a key: one of a few words in a set-in tray of three columns, the chosen one raised. For more words than a segmented choice holds in one line.</summary>
public sealed class FormPick(string name, string labelKey, FormState state, (string Value, string Text)[] choices, string start = "") : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        var chosen = state.ValueIn(h.FormId, name, start);
        h.Open(Tag.Div); h.Class("field"u8); h.Open(Tag.Span); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("own-states"u8); h.Class("pick"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var (value, text) in choices) { h.Open(Tag.Label); h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); if (value == chosen) h.Flag(Attr.Checked); h.Close(Tag.Input); h.Open(Tag.Span); h.Text(text); h.Close(Tag.Span); h.Close(Tag.Label); }
        h.Close(Tag.Div); h.Close(Tag.Div);
    }
}
