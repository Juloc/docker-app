namespace Base.Ui;

/// <summary>A group of ticks side by side that wraps (the days of a week), under the words that name it.</summary>
public sealed class CheckWrap(string labelKey, params IComponent[] checks) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/FieldForms.css");
        h.Open(Tag.Div); h.Class("field"u8);
        h.Open(Tag.P); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("check-wrap"u8);
        foreach (var c in checks) c.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>One entry of a form that edits many: its mark and name in a line, under the name its fields (an area with its icon and colour).</summary>
public sealed class MarkedFields(IComponent mark, IComponent name, params IComponent[] fields) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/FieldForms.css");
        h.Open(Tag.Div); h.Class("marked-fields"u8);
        mark.Write(ref h);
        h.Open(Tag.Strong); name.Write(ref h); h.Close(Tag.Strong);
        foreach (var f in fields) f.Write(ref h);
        h.Close(Tag.Div);
    }
}
