namespace Base.Ui;

/// <summary>A part of a page. It writes itself into the writer; it awaits nothing and reads no data (the page loaded it before).</summary>
public interface IComponent
{
    void Write(ref Html h);
}

/// <summary>A text, encoded.</summary>
public sealed class Text(string value) : IComponent
{
    public void Write(ref Html h) => h.Text(value);
}

/// <summary>A text of the page by key, in the language of the request.</summary>
public sealed class T(string key) : IComponent
{
    public void Write(ref Html h) => h.T(key);
}

/// <summary>A text of the page by key with words of the page itself in it (<c>{name}</c> in the text), each encoded: <c>new Say("people.link_text", ("name", p.Name), ("date", when))</c>.</summary>
public sealed class Say(string key, params (string Name, string Value)[] values) : IComponent
{
    private static readonly Attr DataShown = Attr.Data("shown");

    public void Write(ref Html h)
    {
        if (key != "table.shown") { h.T(key, values); return; }
        // "50 shown" in a list's foot follows the rows the pager adds (Pager.js)
        h.Open(Tag.Span); h.AttrT(DataShown, key); h.T(key, values); h.Close(Tag.Span);
    }
}

/// <summary>
/// A text with words of the data and one moment in it (<c>{when}</c>), written in the person's zone and the language's date pattern. For a page's frame, where the writer (and so the zone) is not yet known: <c>new SayAt("people.link_text", "date", expires, ("name", name))</c>.
/// </summary>
public sealed class SayAt(string key, string momentName, DateTimeOffset moment, params (string Name, string Value)[] values) : IComponent
{
    public void Write(ref Html h)
    {
        var all = new (string Name, string Value)[values.Length + 1];
        values.CopyTo(all, 0);
        all[^1] = (momentName, h.StampText(moment));
        h.T(key, all);
    }
}

/// <summary>
/// An element with attributes and children, for the frame of a page (a tree of a few dozen objects). What repeats, such as the rows of a list,
/// does not become a tree: it is written by a component over rows (see <see cref="Table{TRow}"/>).
/// </summary>
public sealed class El(Tag tag, params IComponent[] children) : IComponent
{
    private readonly List<string> _classes = [];
    private (Attr Attr, string? Value)[] _attrs = [];
    private IComponent[] _children = children;

    public El Class(string name)
    {
        _classes.Add(name);
        return this;
    }

    public El Set(Attr attr, string value)
    {
        _attrs = [.. _attrs, (attr, value)];
        return this;
    }

    /// <summary>An attribute without a value (<c>required</c>).</summary>
    public El Flag(Attr attr)
    {
        _attrs = [.. _attrs, (attr, null)];
        return this;
    }

    public El Add(params IComponent[] more)
    {
        _children = [.. _children, .. more];
        return this;
    }

    public void Write(ref Html h)
    {
        h.Open(tag);
        for (var i = 0; i < _classes.Count; i++) h.Class(_classes[i]);
        foreach (var (attr, value) in _attrs)
        {
            if (value is null) h.Flag(attr);
            else h.Set(attr, value);
        }
        if (tag.IsVoid) { h.Close(tag); return; }
        foreach (var child in _children) child.Write(ref h);
        h.Close(tag);
    }
}

/// <summary>
/// A drawn icon from the parts of a glyph (the format of the icon file of 0.x: <c>path</c>, <c>circle</c>, <c>ellipse</c> and <c>rect</c> elements on a 24 px grid, drawn with the
/// current colour). The markup is read once, in the constructor, into elements with attributes of a fixed set; anything else in it is an error of the code. The icon sprite of the
/// base (step 4) replaces the few uses so far.
/// </summary>
public sealed partial class Glyph : IComponent
{
    private static readonly Dictionary<string, Attr> Allowed = new[] { "d", "cx", "cy", "r", "rx", "ry", "x", "y", "width", "height", "stroke-width", "opacity" }.ToDictionary(n => n, Attr.Of, StringComparer.Ordinal);

    [System.Text.RegularExpressions.GeneratedRegex("""<(?<tag>path|circle|ellipse|rect)\b(?<attrs>[^>]*?)/?>""")]
    private static partial System.Text.RegularExpressions.Regex Element();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<name>[a-z-]+)=""(?<value>[^""]*)""")]
    private static partial System.Text.RegularExpressions.Regex Attribute();

    private readonly (Tag Tag, string? Class, (Attr Attr, string Value)[] Attrs)[] _parts;

    public Glyph(string markup)
    {
        var parts = new List<(Tag, string?, (Attr, string)[])>();
        foreach (System.Text.RegularExpressions.Match m in Element().Matches(markup))
        {
            var tag = m.Groups["tag"].Value switch { "path" => Tag.Path, "circle" => Tag.Circle, "ellipse" => Tag.Ellipse, _ => Tag.Rect };
            string? cls = null;
            var attrs = new List<(Attr, string)>();
            foreach (System.Text.RegularExpressions.Match a in Attribute().Matches(m.Groups["attrs"].Value))
            {
                var name = a.Groups["name"].Value;
                if (name == "class") cls = a.Groups["value"].Value is "d" or "f" ? a.Groups["value"].Value : throw new ArgumentException("A glyph part has a class other than d or f.", nameof(markup));
                else attrs.Add((Allowed.TryGetValue(name, out var attr) ? attr : throw new ArgumentException($"A glyph part has the attribute '{name}', which is not allowed.", nameof(markup)), a.Groups["value"].Value));
            }
            parts.Add((tag, cls, [.. attrs]));
        }
        if (parts.Count == 0) throw new ArgumentException("A glyph has at least one part.", nameof(markup));
        _parts = [.. parts];
    }

    /// <summary>The app's own picture (a path of this server), shown instead of the drawing: the mark of an app that has one (decision 1173).</summary>
    public string? Picture { get; init; }

    /// <summary>The triangle with the exclamation mark: a notice that needs attention.</summary>
    public static readonly Glyph Alert = new("""<path class="f" d="M12 4 2.5 20h19z"/><path d="M12 10v4M12 17h.01"/>""");

    public void Write(ref Html h)
    {
        if (Picture is not null) { h.Open(Tag.Img); h.Set(Attr.Src, Picture); h.Set(Attr.Alt, ""); return; }
        h.Open(Tag.Svg); h.Class("icon"u8); h.Set(Attr.Viewbox, "0 0 24 24"); h.Set(Attr.AriaHidden, "true");
        foreach (var (tag, cls, attrs) in _parts)
        {
            h.Open(tag);
            if (cls is not null) h.Class(cls);
            foreach (var (attr, value) in attrs) h.Set(attr, value);
            h.Close(tag);
        }
        h.Close(Tag.Svg);
    }
}

/// <summary>The marker of a setup in steps: <c>n</c> of <c>of</c> bars are filled (SHELL-style progress of the door).</summary>
public sealed class Steps(int n, int of) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("steps"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, "steps.label", ("n", n), ("of", of));
        for (var i = 0; i < of; i++)
        {
            h.Open(Tag.I); if (i < n) h.Class("on"u8);
            h.Close(Tag.I);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>A field the person does not see: a value that travels with the form (where to go next, which step this is). Never a secret of the session, which <see cref="Form"/> writes itself.</summary>
public sealed class HiddenField(string name, string value) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }
}

/// <summary>
/// The second way under a page's main button ("Use a one-time code instead"). Two forms (decision 984, <see cref="PartForms.QuietLink"/>): A (the default) the white secondary key, as wide as the main button, with <see cref="IconName"/> before its words;
/// B a set-in row with a tile and an arrow, the <see cref="QuestionKey"/> ("No passkey at hand?") above the way. <paramref name="href"/> must be an address the writer accepts.
/// </summary>
public sealed class QuietLink(string href, string labelKey) : IComponent
{
    /// <summary>The form of this link: <see cref="PartForm.App"/> (the default) is what <see cref="Look.Forms"/> says.</summary>
    public PartForm Form { get; init; }

    /// <summary>The symbol before the words (form A) or in the tile (form B, else a lock).</summary>
    public string? IconName { get; init; }

    /// <summary>The line above the way in form B (a text key); form A does not show it.</summary>
    public string? QuestionKey { get; init; }

    public void Write(ref Html h)
    {
        if (PartForms.Of(Form, h.Forms.QuietLink) != PartForm.B)
        {
            h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Tonal, false, true); h.Set(Attr.Href, href);
            if (IconName is not null) Icon.Write(ref h, IconName);
            h.T(labelKey); h.Close(Tag.A);
            return;
        }
        h.Use("c/QuietLink.css");
        h.Open(Tag.A); h.Class("way-b"u8); h.Set(Attr.Href, href);
        h.Open(Tag.Span); h.Class("way-ic"u8); Icon.Write(ref h, IconName ?? Ic.Lock); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("way-t"u8);
        if (QuestionKey is not null) { h.Open(Tag.Span); h.T(QuestionKey); h.Close(Tag.Span); }
        h.Open(Tag.B); h.T(labelKey); h.Close(Tag.B);
        h.Close(Tag.Span);
        Icon.Write(ref h, Ic.Right);
        h.Close(Tag.A);
    }
}
