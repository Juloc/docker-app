namespace Base.Ui;

/// <summary>
/// The widgets of a start page: one column on a phone, two equal columns from 900 px. <c>new WidgetGrid((1, a), (1, b), (2, c))</c>: an item with Span 2 spans both columns, one with Span 1 takes one; an item that writes nothing (a widget with
/// no data) takes no room, not even the gap. Works without script. (<see cref="PanelRow"/> is one row with weights, equal in height; this is a grid of rows that wrap, so it is a part of its own.)
/// </summary>
public sealed class WidgetGrid(params (int Span, IComponent Widget)[] items) : IComponent
{
    public void Write(ref Html h)
    {
        if (items.Length == 0) throw new ArgumentException("A grid holds at least one widget.", nameof(items));
        h.Open(Tag.Div); h.Class("widget-grid"u8);
        foreach (var (span, widget) in items)
        {
            if (span is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(items), "A span is 1 or 2.");
            h.Open(Tag.Div); h.Class("widget-grid-item"u8); if (span == 2) h.Class("w2"u8);
            widget.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
