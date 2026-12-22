namespace Base.Ui;

/// <summary>A short text in a side column (a contract, an account name): the quiet text colour, small, no pill, cut with an ellipsis when narrow. The text is data of the page, encoded when written.</summary>
public sealed class QuietMark(string text) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("quiet-mark"u8); h.Set(Attr.Title, text); h.Text(text); h.Close(Tag.Span);
    }
}
