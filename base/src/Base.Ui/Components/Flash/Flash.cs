namespace Base.Ui;

/// <summary>
/// An event in place (<c>flash()</c> of 0.x): the content lights up briefly when the page is shown (the <c>flash</c> class: a glow that fades after two seconds; with "reduce motion" a plain soft background). Use it
/// instead of a toast for what just happened on the page: the row a person added, the entry a redirect points at (<c>?new=id</c>). The page decides what to wrap; nothing moves, and it needs no script.
/// </summary>
public sealed class Flash(params IComponent[] children) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("flash"u8);
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Div);
    }
}
