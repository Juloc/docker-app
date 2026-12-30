namespace Base.Ui;

/// <summary>A share of a total in a table cell: a short bar (a <see cref="Meter"/> with <see cref="Meter.Bare"/>) and its figure ("40 %") on one line.</summary>
public sealed class ShareCell(Meter meter, string figure) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/ShareCell.css");
        h.Open(Tag.Span); h.Class("share-cell"u8);
        meter.Write(ref h);
        h.Open(Tag.Span); h.Class("muted small"u8); h.Text(figure); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}
