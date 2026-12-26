namespace Base.Ui;

/// <summary>
/// The bar of a session on a PC and its menus (decisions 972 and 1036): one flat row of 52 px over a remote picture or a terminal: the machine, the menus in one set-in bar (a sign and a word each), the load of the machine as
/// sizes with their bars, full screen and the end. Each menu is a popup under its word, the switch of the machine a grid of tiles with their pictures. The app's script builds the elements (it holds the session); this part is their look and the contract of
/// their class names: <c>.rs-top.pcrow</c> with <c>.xname</c>, <c>.xwds.capsule</c> of <c>.xwd.capsule-item</c> (the open one <c>aria-expanded="true"</c>), <c>.msgwrap</c>, <c>.xload</c> of <c>.xld[data-load=cpu|ram|disk]</c> (a sign, <c>.xldn</c> the name, an
/// inline <see cref="Meter"/>; <c>.ldb</c> are the three small columns of a phone, <c>.ldl</c> the rows with the sizes), <c>.xst</c> and <c>.xctl</c>; <c>.xpop</c> holding <c>.xmn</c> (rows <c>.mr</c>, choices <c>.xseg</c>, sliders <c>.msl</c>) or <c>.xsw</c>;
/// all inside a root <c>.rs2</c>. The script makes a narrow row fit with classes on the row, one after the other: <c>no-names</c>, <c>under</c> (the bar under its size), <c>no-disk</c>, <c>no-ram</c>, <c>signs</c>, <c>tight</c>, <c>no-meter</c>, <c>no-title</c>; <c>said</c> gives a message the place of the load.
/// </summary>
public sealed class SessionBar : IComponent
{
    /// <summary>Writes a standing example of the row and one menu (the catalogue); a session page leaves it out and its script fills the place.</summary>
    public bool Sample { get; init; }

    private static readonly Attr Expanded = Attr.Of("aria-expanded"), Load = Attr.Data("load");

    public void Write(ref Html h)
    {
        h.Use("c/SessionBar.css");
        h.Use("c/Meter.css");          // the load of the machine: inline meters in the row, rows of Meter with the exact sizes, built by the app's script
        h.Use("c/Meter.js");
        if (!Sample) return;
        h.Open(Tag.Div); h.Class("rs2"u8); h.Class("ses-sample"u8);
        h.Open(Tag.Header); h.Class("rs-top"u8); h.Class("pcrow"u8);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("xname"u8); ServerMark.Write(ref h, "01", "Test-Desktop", "monitor"); h.Open(Tag.B); h.Text("Test-Desktop"); h.Close(Tag.B); h.Close(Tag.Button);
        h.Open(Tag.Div); h.Class("xwds"u8); h.Class("capsule"u8);
        foreach (var (icon, word) in ((string, string)[])[("plug", "Connection"), ("monitor", "Screen"), ("folder", "Files")])
        {
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("xwd"u8); h.Class("capsule-item"u8); if (word == "Screen") h.Set(Expanded, "true"); Icon.Write(ref h, icon, "xi"); h.Open(Tag.Span); h.Text(word); h.Close(Tag.Span); h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("msgwrap"u8); h.Close(Tag.Div);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("xload"u8);
        foreach (var (id, icon, name, text, share) in ((string, string, string, string, int)[])[("cpu", "cpu", "CPU", "23 %", 23), ("ram", "memory", "RAM", "9.5 / 21 GB", 45), ("disk", "disk", "Disk", "118 / 147 GB", 81)])
        {
            h.Open(Tag.Span); h.Class("xld"u8); h.Set(Load, id); Icon.Write(ref h, icon, "xi"); h.Open(Tag.Span); h.Class("xldn"u8); h.Text(name); h.Close(Tag.Span);
            new Meter(share, 100) { Inline = true, LabelText = name, Text = text, WarnAt = 75, DangerAt = 90 }.Write(ref h);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Button);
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
