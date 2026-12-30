namespace Base.Ui;

/// <summary>
/// A small icon and a name in a table cell, the icon in the room of a tick ring, so the names of one table start at the edge of those with a ring. With <paramref name="href"/> the name is a link
/// (<see cref="Dialog"/>: over the page), <see cref="Sub"/> stands under it.
/// </summary>
public sealed class NameCell(IComponent? icon, IComponent name, string? href = null) : IComponent
{
    public bool Dialog { get; init; }
    public IComponent? Sub { get; init; }

    /// <summary>The cell's id on the page; null: none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/NameCell.css");
        h.Open(Tag.Div); h.Class("cell-icon"u8);
        if (Id is not null) h.Set(Attr.Id, Id);
        icon?.Write(ref h);
        h.Open(Tag.Div);
        if (href is not null)
        {
            h.Open(Tag.A); h.Set(Attr.Href, href);
            if (Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
            name.Write(ref h);
            h.Close(Tag.A);
        }
        else name.Write(ref h);
        Sub?.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
