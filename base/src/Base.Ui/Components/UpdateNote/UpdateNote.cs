namespace Base.Ui;

/// <summary>The quiet line under the lists of an updates page, a green shield and one sentence of what happens before and after an update ("Before every update ... "). The words are the app's (encoded), because only the app knows what it does.</summary>
public sealed class UpdateNote(string text) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/UpdateNote.css");
        h.Open(Tag.P); h.Class("muted"u8); h.Class("ur-foot"u8);
        Icon.WriteSmall(ref h, Ic.Shield);
        h.Open(Tag.Span); h.Text(text); h.Close(Tag.Span);
        h.Close(Tag.P);
    }
}
