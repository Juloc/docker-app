namespace Base.Ui;

/// <summary>
/// The picture at the start of a <see cref="FileLine"/>, 38 px in the look of the file tile (<c>ft-pic</c>): a <see cref="Folder"/>, a <see cref="File"/> (its thumbnail, else the ending of its name on the colour of its kind, else a
/// file icon) or an icon in the round tile of a row (<see cref="Of"/>).
/// </summary>
public sealed class LinePicture
{
    private static readonly Attr Loading = Attr.Of("loading");
    private readonly string _name;
    private readonly string? _thumb, _icon;
    private readonly bool _folder;

    private LinePicture(string name, string? thumb, string? icon, bool folder) => (_name, _thumb, _icon, _folder) = (name, thumb, icon, folder);

    public static readonly LinePicture Folder = new("", null, null, true);

    /// <summary>A file of this name (data). <paramref name="thumb"/> is the address of its thumbnail (a picture of this server), null for none.</summary>
    public static LinePicture File(string name, string? thumb = null) => new(name, thumb, null, false);

    /// <summary>An icon of the sprite in the round tile a list row starts with.</summary>
    public static LinePicture Of(string icon) => new("", null, icon, false);

    private static string ColourOf(string ending) => PartWords.Category(ending switch { "PDF" => 8, "DOC" or "DOCX" or "ODT" => 5, "XLS" or "XLSX" or "CSV" => 2, "MP4" or "MOV" or "MKV" or "MP3" => 1, _ => 4 });

    internal void Write(ref Html h)
    {
        if (_icon is not null) { new Lead(_icon).Write(ref h); return; }
        h.Open(Tag.Span); h.Class("ft-pic"u8);
        if (_folder) { h.Class("folder"u8); Icon.Write(ref h, Ic.Folder); }
        else
        {
            h.Class("file"u8);
            if (_thumb is not null) { h.Open(Tag.Img); h.Set(Attr.Src, _thumb); h.Set(Attr.Alt, ""); h.Set(Loading, "lazy"); h.Close(Tag.Img); }
            else
            {
                var ending = FileTile.EndingOf(_name);
                h.Class(ColourOf(ending));
                if (ending.Length > 0) { h.Open(Tag.B); h.Text(ending); h.Close(Tag.B); } else Icon.WriteSmall(ref h, "file");
            }
        }
        h.Close(Tag.Span);
    }
}

/// <summary>The text field in a line whose radio chooses it (a new folder): the name it posts, the text key of its label and placeholder, what stands in it.</summary>
public sealed record LineField(string Name, string LabelKey, string Value = "", int MaxLength = 150);

/// <summary>What stands at the end of a <see cref="FileLine"/>: a link (the whole line, with an arrow), a check box, or a radio, perhaps with a text field in the line. A line without one only shows.</summary>
public sealed class LineEnd
{
    internal string? Href { get; private init; }
    internal string Type { get; private init; } = "";
    internal string Name { get; private init; } = "";
    internal string Value { get; private init; } = "";
    internal bool On { get; private init; }
    internal LineField? Field { get; private init; }

    public static LineEnd Link(string href) => new() { Href = href };
    public static LineEnd Check(string name, string value, bool on = false) => new() { Type = "checkbox", Name = name, Value = value, On = on };
    public static LineEnd Radio(string name, string value, bool on = false) => new() { Type = "radio", Name = name, Value = value, On = on };

    /// <summary>A radio whose line holds a text field: a tap on the line chooses the radio, a tap in the field types.</summary>
    public static LineEnd Radio(string name, string value, bool on, LineField field) => new() { Type = "radio", Name = name, Value = value, On = on, Field = field };
}

/// <summary>
/// One line of <see cref="FileLines"/> (a list item): the picture, the name (<c>new Text(name)</c> for data, <c>new T(key)</c>, <c>new Say(key, values)</c>), a second line and one end. The second line is <see cref="Sub"/>, the
/// <see cref="Size"/> and the moment <see cref="At"/>, those that are set, with a dot between them, in the formats of the request. A line with a check box or a radio is a label, so a tap anywhere on it chooses it.
/// </summary>
public sealed class FileLine(LinePicture picture, IComponent name, LineEnd? end = null) : IComponent
{
    public IComponent? Sub { get; init; }
    public long? Size { get; init; }
    public DateTimeOffset? At { get; init; }

    public void Write(ref Html h)
    {
        var tag = end is null ? Tag.Div : end.Href is null ? Tag.Label : Tag.A;
        string? id = null;
        h.Open(Tag.Li);
        h.Open(tag); h.Class("row"u8); h.Class("wrap"u8);
        if (end?.Href is { } href) h.Set(Attr.Href, href);
        // a label with a field in it would hand a tap to the field (its first control): it names the radio instead, and the radio is named by the name of the line, not by what is typed
        if (end?.Field is not null) { id = "fline-" + (++h.RowSeq).ToString(System.Globalization.CultureInfo.InvariantCulture); h.Set(Attr.For, id); }
        picture.Write(ref h);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8); if (id is not null) h.Set(Attr.Id, id + "-n"); name.Write(ref h); h.Close(Tag.Span);
        if (Sub is not null || Size is not null || At is not null)
        {
            h.Open(Tag.Span); h.Class("rm"u8);
            Sub?.Write(ref h);
            if (Size is { } size) { if (Sub is not null) h.Text(" · "); h.Bytes(size); }
            if (At is { } at) { if (Sub is not null || Size is not null) h.Text(" · "); h.At(at); }
            h.Close(Tag.Span);
        }
        if (end?.Field is { } field)
        {
            h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "text"); h.Set(Attr.NameOf, field.Name); h.Set(Attr.Maxlength, field.MaxLength.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(Attr.Autocomplete, "off");
            h.AttrT(Attr.Placeholder, field.LabelKey); h.AttrT(Attr.AriaLabel, field.LabelKey); h.Set(Attr.Value, field.Value);
        }
        h.Close(Tag.Div);
        if (end?.Href is not null) Icon.WriteSmall(ref h, Ic.Right);
        else if (end is not null)
        {
            h.Open(Tag.Input); if (end.Type == "checkbox") h.Class("t-check"u8);
            h.Set(Attr.Type, end.Type); h.Set(Attr.NameOf, end.Name); h.Set(Attr.Value, end.Value); if (end.On) h.Flag(Attr.Checked);
            if (id is not null) { h.Set(Attr.Id, id); h.Set(Attr.AriaLabelledBy, id + "-n"); }
        }
        h.Close(tag);
        h.Close(Tag.Li);
    }
}

/// <summary>
/// Files and folders as the lines of one list, to open or to choose (a pick or save window): <see cref="FileLine"/>s in the rows look in every app, also in one whose lists are dense (<c>v-rows</c>). With
/// <see cref="LabelKey"/> the list stands under a field label (a choice of a form, "Folder").
/// </summary>
public sealed class FileLines(IReadOnlyList<FileLine> lines) : IComponent
{
    public FileLines(params FileLine[] lines) : this((IReadOnlyList<FileLine>)lines) { }

    public string? LabelKey { get; init; }

    public void Write(ref Html h)
    {
        if (LabelKey is not null) { h.Open(Tag.Div); h.Class("field"u8); h.Open(Tag.Span); h.Class("field-label"u8); h.T(LabelKey); h.Close(Tag.Span); }
        h.Open(Tag.Ul); h.Class("list"u8); h.Class("v-rows"u8); h.Class("file-lines"u8);
        foreach (var line in lines) line.Write(ref h);
        h.Close(Tag.Ul);
        if (LabelKey is not null) h.Close(Tag.Div);
    }
}
