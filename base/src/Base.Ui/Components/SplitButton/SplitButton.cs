namespace Base.Ui;

/// <summary>
/// One action of a <see cref="SplitButton"/>: its words, and what it does. With <paramref name="Href"/> it is a link; without, a button that sends its form (the form the split button stands in, or the one named by
/// <paramref name="FormId"/> of the split button), and a <paramref name="Name"/> and <paramref name="Value"/> say which of the actions was pressed ("save" or "save and apply").
/// </summary>
public readonly record struct SplitChoice(string TextKey, string? Href = null, string? Name = null, string? Value = null, string? IconName = null, bool Danger = false);

/// <summary>
/// A split button (<c>splitButton()</c> of 0.x): the main action and a small arrow beside it that shows the alternatives, e.g. "Save and apply" with "Save only". Made of the browser's own <c>&lt;details&gt;</c>, so
/// the arrow opens and closes the alternatives with no script (<c>Menu.js</c> adds the close on a press outside and on Escape). Opened, every alternative is a button of the split button's own shape and width, stacked directly above it (below with <see cref="Below"/>),
/// the first one nearest. The arrow is a button of its own with a name for a screen reader.
/// </summary>
public sealed class SplitButton(SplitChoice main, params SplitChoice[] more) : IComponent
{
    public ButtonKind Kind { get; init; } = ButtonKind.Primary;
    public bool Below { get; init; }
    public string? FormId { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Menu.js");
        h.Open(Tag.BMenu);
        h.Open(Tag.Div); h.Class("btn-split"u8); if (Below) h.Class("below"u8);
        Choice(ref h, main, Kind, "split-main");
        h.Open(Tag.Details); h.Class("split-wrap"u8);
        h.Open(Tag.Summary); ButtonLook.Classes(ref h, Kind, iconOnly: false, wide: false); h.Class("split-more"u8);
        h.AttrT(Attr.AriaLabel, "common.more_choices"); h.AttrT(Attr.Title, "common.more_choices");
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("split-pop"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "common.more_choices");
        for (var i = 0; i < more.Length; i++) Choice(ref h, more[i], more[i].Danger ? ButtonKind.Danger : Kind);
        h.Close(Tag.Div);
        h.Close(Tag.Details);
        h.Close(Tag.Div);
        h.Close(Tag.BMenu);
    }

    private void Choice(ref Html h, in SplitChoice c, ButtonKind kind, string? shape = null)
    {
        var link = c.Href is not null;
        h.Open(link ? Tag.A : Tag.Button); ButtonLook.Classes(ref h, kind, iconOnly: false, wide: false); if (shape is not null) h.Class(shape);
        if (link) h.Set(Attr.Href, c.Href!);
        else
        {
            h.Set(Attr.Type, "submit");
            if (FormId is not null) h.Set(Attr.FormId, FormId);
            if (c.Name is not null) { h.Set(Attr.NameOf, c.Name); h.Set(Attr.Value, c.Value ?? ""); }
        }
        if (c.IconName is not null) Icon.WriteSmall(ref h, c.IconName);
        h.Open(Tag.Span); h.T(c.TextKey); h.Close(Tag.Span);
        h.Close(link ? Tag.A : Tag.Button);
    }
}
