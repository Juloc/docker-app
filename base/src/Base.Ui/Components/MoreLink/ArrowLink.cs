namespace Base.Ui;

/// <summary>An inline underlined link with an arrow after its words, for a link inside a sentence (a hero line: "see <c>the forecast →</c>"). <paramref name="text"/> is the words (a <see cref="T"/> or <see cref="Text"/>); <paramref name="href"/> is an address the writer accepts.</summary>
public sealed class ArrowLink(string href, IComponent text) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("arrow-link"u8); h.Set(Attr.Href, href);
        text.Write(ref h); Icon.WriteSmall(ref h, Ic.Right);
        h.Close(Tag.A);
    }
}
