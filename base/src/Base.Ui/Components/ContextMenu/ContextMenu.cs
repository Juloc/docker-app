namespace Base.Ui;

/// <summary>A part that writes with no object of its own: for a host that is a few lines of markup (a dock's items, a window's title).</summary>
internal delegate void HtmlWrite(ref Html h);

/// <summary>A part made of one method of a part (its sheet's body, the piece it puts into the top bar).</summary>
internal sealed class Written(HtmlWrite write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}

internal sealed class Inline(HtmlWrite write) : IComponent
{
    public void Write(ref Html h) => write(ref h);
}

/// <summary>
/// The context menu of the desktop (decision 389 part 5): a <c>&lt;b-context&gt;</c> around a host (an app tile, a dock item, a window's title bar, the desktop) and the host's existing <see cref="Menu"/>. Without script the
/// "⋯" of the Menu is the way in (PAGE-01: it opens and closes with the browser's own <c>details</c>); with script (<c>ContextMenu.js</c>) the same Menu also opens at the pointer on a right click, on a long press (touch)
/// and on the Menu key or Shift+F10, and the "⋯" steps back until the item has the keyboard's focus. <paramref name="kind"/> says what the host is (<c>app</c>, <c>dock</c>, <c>window</c> or <c>desk</c>), which the stylesheet
/// and the tests read from <c>data-context</c>.
/// </summary>
public sealed class ContextMenu : IComponent
{
    private static readonly Attr DataContext = Attr.Data("context");
    private static readonly string[] Kinds = ["app", "dock", "window", "desk", "widget"];

    private readonly string _kind;
    private readonly Menu _menu;
    private readonly IComponent _host;

    public ContextMenu(string kind, Menu menu, IComponent host)
    {
        _kind = Array.IndexOf(Kinds, kind) >= 0 ? kind : throw new ArgumentException("A context menu is for an app, a dock item, a window, a widget or the desktop.", nameof(kind));
        _menu = menu;
        _menu.KeyClasses = kind == "window" ? "dot bare" : "dot chrome";     // the "..." of a tile, a dock item or a window bar: a small round key on the desk's glass
        _host = host;
    }

    /// <summary>Class names of the element (the host's own shape: a dock, a title bar, a tile of the grid).</summary>
    public string? Class { get; init; }

    /// <summary>The role of the element, when it is more than a wrapper (the dock is a <c>navigation</c>), and its name (a text key).</summary>
    public string? Role { get; init; }

    public string? LabelKey { get; init; }

    /// <summary>One more data attribute of the element, name and value (a widget tile names itself: <c>data-widget="app/id"</c>, which the script of the widgets reads); the value is encoded.</summary>
    public (string Name, string Value)? Mark { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ContextMenu.js");
        h.Open(Tag.BContext);
        if (Class is not null) h.Class(Class);
        h.Set(DataContext, _kind);
        if (Role is not null) h.Set(Attr.Role, Role);
        if (LabelKey is not null) h.AttrT(Attr.AriaLabel, LabelKey);
        if (Mark is { } mark) h.Set(Attr.Data(mark.Name), mark.Value);
        _host.Write(ref h);
        _menu.Write(ref h);
        h.Close(Tag.BContext);
    }
}
