namespace Base.Ui;

/// <summary>
/// The files of a session (decision 981): this device beside the computer in one menu (on a phone one at a time, in the sheet), what runs as one line with a bar, what arrived below. The app's script builds the elements; this part is their look and
/// the contract of their class names: <c>.fpanel.fm</c> with <c>.fsw</c>, <c>.f2</c> of <c>.fc</c> (head <c>.fh</c>, lines <c>.ff</c> or <c>.fl-row</c>), <c>.ftr</c> of <c>.fx</c> and <c>.fb</c>. A page with such a session writes this part once, after
/// <see cref="SessionBar"/> and <see cref="SessionPhone"/>.
/// </summary>
public sealed class SessionFiles : IComponent
{
    /// <summary>Writes a standing example of one side (the catalogue); a session page leaves it out and its script fills the place.</summary>
    public bool Sample { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/SessionFiles.css");
        if (!Sample) return;
        h.Open(Tag.Div); h.Class("fm"u8);
        h.Open(Tag.Div); h.Class("fc"u8);
        h.Open(Tag.Div); h.Class("fh"u8); h.Open(Tag.B); h.Text("This device"); h.Close(Tag.B); h.Close(Tag.Div);
        foreach (var (name, size) in ((string, string)[])[("Documents", ""), ("notes.txt", "4 KB")])
        {
            h.Open(Tag.Div); h.Class("ff"u8); h.Open(Tag.Span); h.Class("xk"u8); Icon.Write(ref h, "file"); h.Close(Tag.Span); h.Open(Tag.Span); h.Class("cut"u8); h.Class("grow"u8); h.Text(name); h.Close(Tag.Span); h.Open(Tag.Small); h.Text(size); h.Close(Tag.Small); h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("fb"u8); h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("mb"u8); h.Text("Send file"); h.Close(Tag.Button); h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
