namespace Base.Ui;

/// <summary>
/// The phone view of a session (decision 972): the picture fills the screen, one flat row of keys lies at the bottom edge and one sheet directly above it, with the strip of its parts at its lower edge. The app's script builds the
/// elements; this part is their look and the contract of their class names: <c>.prow</c> with <c>.pwho</c>, <c>.psc</c> of <c>.pk</c> and <c>.pright</c>; <c>.psh</c> with <c>.psb</c> (holding <c>.xmn</c>, or <c>.xsw</c> with the
/// machines) and <c>.pst</c>; over the picture <c>.pnet</c>, <c>.phmsg</c> and <c>.pmap</c>; all inside <c>.rs2.rs-phone</c>. A page with such a session writes this part once, after <see cref="SessionBar"/>.
/// </summary>
public sealed class SessionPhone : IComponent
{
    /// <summary>Writes a standing example of the sheet and the row (the catalogue); a session page leaves it out and its script fills the place.</summary>
    public bool Sample { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/SessionPhone.css");
        if (!Sample) return;
        h.Open(Tag.Div); h.Class("rs2"u8); h.Class("ph-sample"u8);
        h.Open(Tag.Div); h.Class("psh"u8);
        h.Open(Tag.Div); h.Class("psb"u8); h.Open(Tag.Div); h.Class("xmn"u8); h.Open(Tag.Div); h.Class("xsw"u8);
        foreach (var (key, name, open) in ((string, string, bool)[])[("01", "Test-Desktop", true), ("02", "Test-Shell", false)])
        {
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); if (open) h.Class("on"u8);
            h.Open(Tag.Span); h.Class("xth"u8); ServerMark.Write(ref h, key, name, "monitor"); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("who"u8); ServerMark.Write(ref h, key, name, "monitor");
            h.Open(Tag.Span); h.Class("n"u8); h.Open(Tag.Span); h.Class("cut"u8); h.Text(name); h.Close(Tag.Span); if (open) { h.Open(Tag.Small); h.Text("open"); h.Close(Tag.Small); } h.Close(Tag.Span);
            h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div); h.Close(Tag.Div); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("prow"u8);
        h.Open(Tag.Div); h.Class("psc"u8);
        foreach (var key in (string[])["Esc", "Tab", "Ctrl", "Alt"]) { h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("pk"u8); h.Text(key); h.Close(Tag.Button); }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
