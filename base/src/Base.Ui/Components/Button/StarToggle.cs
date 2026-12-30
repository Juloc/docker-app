namespace Base.Ui;

/// <summary>The star of a row or of a head: a quiet icon key in a place of fixed size, pale while off, in the first category colour while on. The key is a star-icon <see cref="Button"/> (alone or in its form);
/// without one the place stays empty, so rows with and without a star have the same columns.</summary>
public sealed class StarToggle(bool on, params IComponent[] key) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/StarToggle.css");
        h.Open(Tag.Div); h.Class("star-key"u8); if (on) h.Class("on"u8);
        foreach (var c in key) c.Write(ref h);
        h.Close(Tag.Div);
    }
}
