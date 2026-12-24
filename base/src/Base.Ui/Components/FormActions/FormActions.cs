namespace Base.Ui;

/// <summary>The row of keys under a form or a card (at the right, wrapping when narrow) for keys that stand outside a <see cref="Form"/>'s own row, so a page writes no class for it.</summary>
public sealed class FormActions(params IComponent[] keys) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("form-actions"u8);
        foreach (var key in keys) key.Write(ref h);
        h.Close(Tag.Div);
    }
}
