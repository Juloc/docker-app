namespace Base.Ui;

/// <summary>
/// A file or a folder as a row of a list (<c>row</c>): a round tile (a folder, or a file with its kind in the tone), the name, a second line (the size and the time) and at the end a menu of actions (<see cref="Menu"/>: download, rename, delete).
/// The whole row is a link when it has an address and no menu (a link must not hold a menu) (open a folder). It is a <see cref="ListRow"/> made from the pieces a file has, so it sits in a <see cref="RowList"/> with the others.
/// </summary>
public sealed class FileRow(string name, string? meta, bool folder, params MenuItem[] actions) : IComponent
{
    public string? Href { get; init; }

    /// <summary>The key of the label of the menu button (for a screen reader); default <c>file.actions</c>.</summary>
    public string ActionsKey { get; init; } = "file.actions";

    private string IconName() => folder ? "folder" : "file";
    private string Tone() => folder ? "f" : "";

    public void Write(ref Html h)
    {
        IComponent[] end = actions.Length == 0 ? [] : [new Menu(ActionsKey, actions)];
        new ListRow(new Lead(IconName(), Tone()), new Text(name), meta is null ? null : new Text(meta), end) { Href = actions.Length == 0 ? Href : null }.Write(ref h);
    }
}

/// <summary>
/// A tile of a file in a grid (<c>ftile</c>): a square picture (the thumbnail of an image, a page of this server, or, without one, the ending of the name on the colour of its kind), the name and a second line. A folder shows a folder. The
/// tile is a link when it has an address. Put several in a <see cref="FileGrid"/>.
/// </summary>
public sealed class FileTile(string name, string? meta = null) : IComponent
{
    /// <summary>The address of the thumbnail (an image of this server); null for none.</summary>
    public string? Thumb { get; init; }

    /// <summary>The ending of the name (<c>PDF</c>) written on the picture of a file without a thumbnail.</summary>
    public string? Ending { get; init; }

    public bool Folder { get; init; }

    /// <summary>The colour of the kind of file (0 to 9, <see cref="Avatar"/>'s colours).</summary>
    public int Cat { get; init; }

    public string? Href { get; init; }

    /// <summary><see cref="Href"/> saves the file (the server answers with an attachment): the browser's own <c>download</c> attribute (decision 1176).</summary>
    public bool Download { get; init; }

    /// <summary>
    /// A menu of actions at the corner of the picture (open, download, share, delete). A link must not hold a menu, so a tile with a menu is a plain block whose picture, name and second line are the link and whose menu stands over the corner of
    /// the picture; without script and without style it is still a link and a menu one after the other.
    /// </summary>
    public Menu? Actions { get; init; }

    /// <summary>The second line as a part (a size and a date in the formats of the request), in place of the plain text <c>meta</c>.</summary>
    public IComponent? MetaPart { get; init; }

    /// <summary>The ending of a file name in capitals (<c>report.final.pdf</c> gives <c>PDF</c>), at most five characters; nothing when the name has none.</summary>
    public static string EndingOf(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        if (dot <= 0 || dot == fileName.Length - 1) return "";
        var end = fileName[(dot + 1)..];
        return end.Length > 5 ? "" : end.ToUpperInvariant();
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Li);
        var link = Actions is null ? Href is null ? Tag.Div : Tag.A : Href is null ? Tag.Span : Tag.A;
        if (Actions is null) h.Open(link); else h.Open(Tag.Div);
        h.Class("ftile"u8);
        if (Actions is not null) { h.Class("has-menu"u8); h.Open(link); h.Class("ft-link"u8); }
        if (Href is not null) { h.Set(Attr.Href, Href); if (Download) h.Flag(Attr.Download); }
        h.Open(Tag.Span); h.Class("ft-pic"u8); h.Class(Folder ? "folder"u8 : "file"u8); if (!Folder && Thumb is null) h.Class(PartWords.Category(Cat));
        if (Thumb is not null) { h.Open(Tag.Img); h.Set(Attr.Src, Thumb); h.Set(Attr.Alt, ""); h.Set(Attr.Height, "120"); h.Set(Attr.Width, "120"); h.Close(Tag.Img); }
        else if (Folder) Icon.Write(ref h, "folder");
        else { h.Open(Tag.B); h.Text(Ending ?? ""); h.Close(Tag.B); }
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("ft-name"u8); h.Text(name); h.Close(Tag.Span);
        if (MetaPart is not null) { h.Open(Tag.Span); h.Class("ft-meta"u8); MetaPart.Write(ref h); h.Close(Tag.Span); }
        else if (meta is not null) { h.Open(Tag.Span); h.Class("ft-meta"u8); h.Text(meta); h.Close(Tag.Span); }
        if (Actions is not null)
        {
            h.Close(link);
            h.Open(Tag.Span); h.Class("ft-menu"u8); Actions.KeyClasses = "glass"; Actions.Write(ref h); h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        else h.Close(link);
        h.Close(Tag.Li);
    }
}

/// <summary>Tiles of files in a grid (<c>fgrid</c>): as many columns as the width allows, two on a phone.</summary>
public sealed class FileGrid(string labelKey, IReadOnlyList<FileTile> tiles) : IComponent
{
    public FileGrid(string labelKey, params FileTile[] tiles) : this(labelKey, (IReadOnlyList<FileTile>)tiles) { }

    public void Write(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("fgrid"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var t in tiles) t.Write(ref h);
        h.Close(Tag.Ul);
    }
}

/// <summary>One line of a <see cref="LogView"/>: the level (<c>debug</c>, <c>info</c>, <c>warn</c>, <c>error</c>), the text and, perhaps, the time as it is written in the log.</summary>
public readonly record struct LogLine(string Level, string Text, string? Time = null);

/// <summary>
/// A log (<c>logv</c>): lines in a fixed-width face on a dark ground, the level of each in its colour and in its word, so colour is not the only signal; long lines wrap. It is a <c>log</c> region that does not announce itself (a screen reader
/// reads it when asked). The lines are written by the server: the first lines of a page, or the answer of a call that fetches more. (A log that follows a stream and appends its lines is the <see cref="LiveLog"/>, decision 447.)
/// </summary>
public sealed class LogView(string labelKey, IReadOnlyList<LogLine> lines) : IComponent
{
    private static readonly string[] Levels = ["debug", "info", "warn", "error"], LevelClasses = ["ll-debug", "ll-info", "ll-warn", "ll-error"], LevelKeys = ["log.level.debug", "log.level.info", "log.level.warn", "log.level.error"];

    /// <summary>The level of a line, made sane: an unknown word is <c>info</c>.</summary>
    public static string LevelOf(string level) => Array.IndexOf(Levels, level) >= 0 ? level : "info";

    public void Write(ref Html h)
    {
        h.Open(Tag.Pre); h.Class("logv"u8); h.Set(Attr.Role, "log"); h.Set(Attr.AriaLive, "off"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.Tabindex, "0");
        foreach (var line in lines)
        {
            var level = LevelOf(line.Level);
            h.Open(Tag.Span); h.Class("ll"u8); h.Class(LevelClasses[Array.IndexOf(Levels, level)]);
            if (line.Time is not null) { h.Open(Tag.Span); h.Class("ll-t"u8); h.Text(line.Time); h.Close(Tag.Span); }
            h.Open(Tag.Span); h.Class("ll-l"u8); h.T(LevelKeys[Array.IndexOf(Levels, level)]); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ll-x"u8); h.Text(line.Text); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Pre);
    }
}

/// <summary>The state of the connection of a <see cref="TerminalScreen"/> or a <see cref="RemoteScreen"/>.</summary>
public enum ConnectionState { Connecting, Connected, Lost }

/// <summary>
/// The frame of a terminal (<c>term</c>): a title bar with the state of the connection in words (a dot that is amber, green or red), the screen with the lines as they stand and, under it, the bar of the extra keys a phone's keyboard lacks (Esc, Tab, Ctrl,
/// the arrows). The frame is markup and style; the keys are buttons with <c>data-key</c> for the script of the app that talks to the machine (nothing is sent from here). The words of the screen are data and are encoded.
/// </summary>
public sealed class TerminalScreen(string titleText, ConnectionState state, IReadOnlyList<string> lines) : IComponent
{
    /// <summary>The extra keys, by their name for the script (<c>Escape</c>, <c>Tab</c>, <c>Control</c>, <c>ArrowUp</c> ...) and what the key shows; empty for no bar.</summary>
    public IReadOnlyList<(string Key, string Label)> Keys { get; init; } = DefaultKeys;

    public static readonly (string Key, string Label)[] DefaultKeys = [("Escape", "Esc"), ("Tab", "Tab"), ("Control", "Ctrl"), ("Alt", "Alt"), ("ArrowUp", "↑"), ("ArrowDown", "↓"), ("ArrowLeft", "←"), ("ArrowRight", "→"), ("|", "|"), ("~", "~")];

    private static readonly Attr DataKey = Attr.Data("key");
    internal static readonly string[] StateKeys = ["screen.connecting", "screen.connected", "screen.lost"], StateClasses = ["wait", "ok", "fail"];

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("term"u8); h.Class(StateClasses[(int)state]);
        Bar(ref h, titleText, state);
        h.Open(Tag.Pre); h.Class("term-screen"u8); h.Set(Attr.Tabindex, "0");
        foreach (var line in lines) { h.Text(line); h.Text("\n"); }
        h.Open(Tag.Span); h.Class("term-cursor"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Close(Tag.Pre);
        if (Keys.Count > 0)
        {
            h.Open(Tag.Div); h.Class("term-keys"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "screen.keys");
            foreach (var (key, label) in Keys)
            {
                h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("screen"u8); h.Set(Attr.Type, "button"); h.Set(DataKey, key); h.Text(label); h.Close(Tag.Button);
            }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    internal static void Bar(ref Html h, string titleText, ConnectionState state)
    {
        h.Open(Tag.Div); h.Class("term-bar"u8);
        h.Open(Tag.Span); h.Class("term-title"u8); h.Text(titleText); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("term-state"u8); h.Set(Attr.Role, "status"); Icon.WriteSmall(ref h, Ic.Refresh, "ts-wait"); Icon.WriteSmall(ref h, Ic.CheckCircle, "ts-ok"); Icon.WriteSmall(ref h, Ic.XCircle, "ts-fail"); h.T(StateKeys[(int)state]); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The frame of a remote desktop (<c>term desk</c>): the same title bar and connection state, and a screen of the shape of a desktop whose picture is the page's (<paramref name="picture"/>: an image of this server, or the canvas the app's script draws on).
/// While it connects or is lost, a line says so in the middle.
/// </summary>
public sealed class RemoteScreen(string titleText, ConnectionState state, IComponent? picture = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("term"u8); h.Class("desk"u8); h.Class(TerminalScreen.StateClasses[(int)state]);
        TerminalScreen.Bar(ref h, titleText, state);
        h.Open(Tag.Div); h.Class("desk-screen"u8);
        if (state == ConnectionState.Connected && picture is not null) picture.Write(ref h);
        else { h.Open(Tag.P); h.Class("desk-note"u8); h.T(TerminalScreen.StateKeys[(int)state]); h.Close(Tag.P); }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>One country of a <see cref="CountryList"/>: its two-letter code (ISO 3166), its name in the person's language (the page's text) and whether it starts chosen.</summary>
public readonly record struct Country(string Code, string Name, bool On = false);

/// <summary>
/// A list of countries to choose from (<c>clist</c>), each a row with its flag, its name and its code and a check box; the boxes share one name, so the post carries the codes of the ticked rows (read them with <see cref="Read"/>, which takes only
/// codes the list offered). Real check boxes in a group, no script. The flag is made of the two letters of the code (<see cref="Flag"/>); a system without flag fonts shows the letters.
/// </summary>
public sealed class CountryList(string name, string labelKey, IReadOnlyList<Country> countries) : IComponent
{
    /// <summary>The flag of a country: the two letters of its code as the two regional indicator symbols (<c>DE</c> gives the flag of Germany); an empty text for a code that is not two letters A to Z.</summary>
    public static string Flag(string code)
    {
        if (code.Length != 2 || !char.IsAsciiLetter(code[0]) || !char.IsAsciiLetter(code[1])) return "";
        return char.ConvertFromUtf32(0x1F1E6 + char.ToUpperInvariant(code[0]) - 'A') + char.ConvertFromUtf32(0x1F1E6 + char.ToUpperInvariant(code[1]) - 'A');
    }

    /// <summary>The codes ticked in a post, of the countries offered only.</summary>
    public static IReadOnlyList<string> Read(FormData form, string name, IReadOnlyList<Country> offered) =>
        CheckList.Read(form, name, [.. offered.Select(c => new CheckRow(c.Code, null))]);

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("clist"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var c in countries)
        {
            h.Open(Tag.Label); h.Class("crow"u8); h.Class("check"u8);      // the one check box of the kit (.check)
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, c.Code); if (c.On) h.Flag(Attr.Checked); h.Close(Tag.Input);
            h.Open(Tag.Span); h.Class("c-flag"u8); h.Set(Attr.AriaHidden, "true"); new Base.Ui.Flag(c.Code) { Label = "" }.Write(ref h); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("c-name"u8); h.Text(c.Name); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("c-code"u8); h.Text(c.Code); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
    }
}
