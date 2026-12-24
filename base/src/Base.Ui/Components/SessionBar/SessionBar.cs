namespace Base.Ui;

/// <summary>
/// The bar of a session on a PC and its menus (decision 972): one flat row of 38 px over a remote picture or a terminal, a sign and a word per menu, each menu a popup under its word, the switch of the machine a grid of tiles with their
/// pictures. The app's script builds the elements (it holds the session); this part is their look and the contract of their class names: <c>.rs-top.pcrow</c> with <c>.xname</c>, <c>.xwds</c> of <c>.xwd</c>, <c>.msgwrap</c>,
/// <c>.xload</c> (the machine's load; <c>.ldb</c> its three small columns, <c>.ldl</c> the rows with the sizes), <c>.xst</c> and <c>.xctl</c>; <c>.xpop</c> holding <c>.xmn</c> (rows <c>.mr</c>, choices <c>.xseg</c>, sliders <c>.msl</c>) or <c>.xsw</c>; all inside <c>.rs2</c>. A page with such a session writes this part once.
/// </summary>
public sealed class SessionBar : IComponent
{
    /// <summary>Writes a standing example of the row and one menu (the catalogue); a session page leaves it out and its script fills the place.</summary>
    public bool Sample { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/SessionBar.css");
        h.Use("c/Meter.css");          // the exact sizes of the machine's load are rows of Meter, built by the app's script
        if (!Sample) return;
        h.Open(Tag.Div); h.Class("rs2"u8); h.Class("ses-sample"u8);
        h.Open(Tag.Header); h.Class("rs-top"u8); h.Class("pcrow"u8);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("xname"u8); ServerMark.Write(ref h, "01", "Test-Desktop", "monitor"); h.Open(Tag.B); h.Text("Test-Desktop"); h.Close(Tag.B); h.Close(Tag.Button);
        h.Open(Tag.Div); h.Class("xwds"u8);
        foreach (var (icon, word) in ((string, string)[])[("globe", "Connection"), ("monitor", "Screen"), ("folder", "Files")])
        {
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("xwd"u8); Icon.Write(ref h, icon); h.Open(Tag.Span); h.Text(word); h.Close(Tag.Span); h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("msgwrap"u8); h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("xload"u8); foreach (var part in (string[])["CPU 23 %", "RAM 52 %", "Disk 80 %"]) { h.Open(Tag.Span); h.Text(part); h.Close(Tag.Span); } h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("xst"u8); h.Text("17 ms"); h.Close(Tag.Span);
        h.Close(Tag.Header);
        h.Open(Tag.Div); h.Class("xpop"u8);
        h.Open(Tag.Div); h.Class("xmn"u8);
        foreach (var row in (string[])["Reconnect", "Second session", "Disconnect"])
        {
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("mr"u8); h.Open(Tag.Span); h.Class("grow"u8); h.Text(row); h.Close(Tag.Span); h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
