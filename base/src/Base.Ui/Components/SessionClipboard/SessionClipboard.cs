namespace Base.Ui;

/// <summary>
/// The clipboard of a session (decision 981): a search, the entries with where each was copied and a pin, what can be done with one, the direction of the sharing. The app's script builds the elements; this part is their look and the contract of
/// their class names: <c>.fm.cm</c> with <c>.cse</c> (<c>.xse</c> and a key), <c>.cl</c> of <c>.ci</c> (row <c>.cr</c>, what can be done <c>.ca</c>), <c>.mlab</c> and <c>.mr</c> with <c>.csw</c>. A page with such a session writes this part once, after
/// <see cref="SessionBar"/> and <see cref="SessionPhone"/>.
/// </summary>
public sealed class SessionClipboard : IComponent
{
    /// <summary>Writes a standing example (the catalogue); a session page leaves it out and its script fills the place.</summary>
    public bool Sample { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/SessionClipboard.css");
        if (!Sample) return;
        h.Open(Tag.Div); h.Class("cm"u8);
        h.Open(Tag.Ul); h.Class("cl"u8);
        foreach (var text in (string[])["docker compose up -d", "https://example.com/status"])
        {
            h.Open(Tag.Li); h.Class("ci"u8); h.Open(Tag.Div); h.Class("cr"u8);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Open(Tag.Span); h.Class("xk"u8); h.Class("text"u8); Icon.Write(ref h, "file"); h.Close(Tag.Span); h.Open(Tag.Span); h.Text(text); h.Close(Tag.Span); h.Close(Tag.Button);
            h.Close(Tag.Div); h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
    }
}
