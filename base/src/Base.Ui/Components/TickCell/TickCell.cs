namespace Base.Ui;

/// <summary>The tone of a tick cell's ring (a priority): <see cref="Danger"/> a red ring, <see cref="Plain"/> the ring of the base, <see cref="Accent"/> a ring in the ink of the accent. A done row is the filled ring whatever the tone.</summary>
public enum TickTone { Plain, Danger, Accent }

/// <summary>What one part of a tick cell's meta line is: <see cref="Plain"/> small words, <see cref="Late"/> red, <see cref="Accent"/> in the accent ink (a time), <see cref="Label"/> a small tinted badge of a colour 0 to 9.</summary>
public enum TickPartKind { Plain, Late, Accent, Label }

/// <summary>One part of the meta line under a title: the words (the app's data or already translated, encoded when written), an optional icon name (<see cref="Ic"/>), the kind and, for a label, its colour 0 to 9.</summary>
public readonly record struct TickPart(string Text, string? Icon = null, TickPartKind Kind = TickPartKind.Plain, int Colour = 0);

/// <summary>
/// The cell of a table row that is a task (<c>Column&lt;T&gt;</c> writes it: <c>static (ref Html h, Row r) =&gt; new TickCell(...).Write(ref h)</c>): the round <see cref="TickButton"/> (a 26 px ring in a 44 px hit area, a tone for the priority, filled when done),
/// the title as a link (struck through when done) and under it a line of small parts (<see cref="TickPart"/>: icon and words, late text in red, label badges). <see cref="AnchorId"/> is the row's address on the page: the
/// post leads back to it and <c>:target</c> marks the row just changed. <see cref="Compact"/> is the dense row of a mouse on a wide table (one line, a smaller ring, no meta line: the table's other columns say it). Works without script (the ring is a post form).
/// </summary>
public sealed class TickCell(string title, string href, string tickAction, string tickLabelKey) : IComponent
{
    /// <summary>The ring's tone.</summary>
    public TickTone Tone { get; init; }

    /// <summary>The row is done: the ring is filled, the title struck through; it posts <see cref="DoneAction"/> (or <c>done=false</c> to the tick address).</summary>
    public bool Done { get; init; }

    /// <summary>The address a done row posts to instead (a remove, an undo); see <see cref="TickButton.DoneAction"/>. Its label key is <see cref="DoneLabelKey"/>.</summary>
    public string? DoneAction { get; init; }

    /// <summary>The text key of the ring's label when the row is done; null: the same key as for a row that is open.</summary>
    public string? DoneLabelKey { get; init; }

    /// <summary>Hidden fields that travel with the post (which row, where to go back to).</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>The meta line's parts; none: no line is written.</summary>
    public TickPart[] Meta { get; init; } = [];

    /// <summary>The row's id on the page (<c>id</c> of the cell, the focus key of a swap); null: none.</summary>
    public string? AnchorId { get; init; }

    /// <summary>The parts of the page to swap in place after the tick, see <see cref="TickButton.SwapParts"/>.</summary>
    public IReadOnlyList<string>? SwapParts { get; init; }

    /// <summary>The dense one-line row of a mouse on a wide table (the meta line is hidden there).</summary>
    public bool Compact { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("tick-cell"u8);
        if (Tone == TickTone.Danger) h.Class("tone-danger"u8); else if (Tone == TickTone.Accent) h.Class("tone-accent"u8);
        if (Done) h.Class("is-done"u8);
        if (Compact) h.Class("compact"u8);
        if (!string.IsNullOrEmpty(AnchorId)) h.Set(Attr.Id, AnchorId);
        TickButton.Write(ref h, Done ? "" : tickAction, Done, Done && DoneLabelKey is not null ? DoneLabelKey : tickLabelKey, Done ? DoneAction : null, [("title", title)], Fields, SwapParts, AnchorId);
        h.Open(Tag.A); h.Class("tick-main"u8); h.Set(Attr.Href, href);
        h.Open(Tag.Span); h.Class("tick-title"u8); if (Done) h.Class("done"u8); h.Text(title); h.Close(Tag.Span);
        if (Meta.Length > 0)
        {
            h.Open(Tag.Span); h.Class("tick-sub"u8);
            foreach (var p in Meta) Part(ref h, p);
            h.Close(Tag.Span);
        }
        h.Close(Tag.A);
        h.Close(Tag.Span);
    }

    private static void Part(ref Html h, TickPart p)
    {
        h.Open(Tag.Span);
        switch (p.Kind)
        {
            case TickPartKind.Late: h.Class("late-text"u8); break;
            case TickPartKind.Accent: h.Class("tm"u8); break;
            case TickPartKind.Label: h.Class("badge"u8); h.Class("cat-soft"u8); h.Class("cat-" + (p.Colour is >= 0 and <= 9 ? p.Colour : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)); break;
        }
        if (p.Icon is { } icon) Icon.WriteSmall(ref h, icon);
        h.Text(p.Text);
        h.Close(Tag.Span);
    }
}
