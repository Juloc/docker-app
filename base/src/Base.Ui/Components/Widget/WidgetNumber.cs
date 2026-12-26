namespace Base.Ui;

/// <summary>
/// The one number of a widget over its words (<c>d-big</c>): "7" over "tasks open". For the body of a small or wide widget (<see cref="WidgetFrame"/>, SHELL-04); a page uses a <see cref="NumberBox"/>. Both are parts, so the number may be a formatted one
/// and the words a count with its noun.
/// </summary>
public sealed class WidgetNumber(IComponent number, IComponent words) : IComponent
{
    /// <summary>A plain number (written in the reader's format) over a text by key.</summary>
    public WidgetNumber(int number, string wordsKey) : this(new Digits(number), new T(wordsKey)) { }

    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css");
        h.Open(Tag.Div); h.Class("d-big"u8);
        h.Open(Tag.B); number.Write(ref h); h.Close(Tag.B);
        h.Open(Tag.Span); words.Write(ref h); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    private sealed class Digits(int n) : IComponent
    {
        public void Write(ref Html h) => h.Number(n);
    }
}
