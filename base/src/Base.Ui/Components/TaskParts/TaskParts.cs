namespace Base.Ui;

/// <summary>
/// The small round close button of the desktop (decision 817): an X in a circle, only an icon, with a clear accessible name and a hit area of 44 px around the 28 px circle (a thumb or a mouse). It is a plain button: it carries no
/// action of its own; the script that owns the row (the window list, a tab, a chip) listens for it by <c>data-act="close"</c>. <see cref="Name"/> (words from data, such as a window title) makes the name "Close Session 2".
/// </summary>
public sealed class RoundClose : IComponent
{
    /// <summary>The window or thing this closes; written into the accessible name. None: the plain word "Close".</summary>
    public string? Name { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TaskParts.css");
        h.Open(Tag.Button); h.Class("rx"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("act"), "close");
        if (Name is { Length: > 0 } name) h.AttrT(Attr.AriaLabel, "desk.close_named", ("name", name)); else h.AttrT(Attr.AriaLabel, "common.close");
        Icon.WriteSmall(ref h, Ic.X);
        h.Close(Tag.Button);
    }
}

/// <summary>Where a <see cref="AnchoredPopover"/> stands against its button.</summary>
public enum PopoverAlign { Start, Center, End }

/// <summary>
/// A popover that opens at its button (decision 817): the browser's own <c>popover</c> (it opens by <c>popovertarget</c> without script), placed above or below the button that opened it and kept inside the window, aligned to the button's
/// start, centre or end. <c>Anchored.js</c> sets the place through the style object when the popover opens (the policy allows that); without script the popover stands where its class puts it (a corner above the taskbar). Used for the clock
/// of the taskbar (the notices above the calendar), and for any button that shows a small panel.
/// </summary>
public sealed class AnchoredPopover(string id, IComponent body) : IComponent
{
    public PopoverAlign Align { get; init; } = PopoverAlign.End;

    /// <summary>The panel opens under the button (a button at the top); else above it (a taskbar).</summary>
    public bool Below { get; init; }

    public string? LabelKey { get; init; }

    public string? Class { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TaskParts.css"); h.Use("c/Anchored.js");
        h.Open(Tag.Div); h.Class("anchored"u8); if (Class is not null) h.Class(Class);
        h.Set(Attr.Id, id); h.Flag(Attr.Popover);
        h.Set(Attr.Data("align"), Align == PopoverAlign.Start ? "start" : Align == PopoverAlign.Center ? "center" : "end");
        if (Below) h.Flag(Attr.Data("below"));
        if (LabelKey is not null) { h.Set(Attr.Role, "dialog"); h.AttrT(Attr.AriaLabel, LabelKey); }
        body.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// One row of the window list (decision 817): the title of a window, which activates it, and at the right the small round X, which closes only that window. The row of the active window is coloured and has a tick at the right (a minimised window says so instead); there is no app head and no "⋮".
/// The list is written by <c>Desk.js</c> from windows that open and close, so it copies the row this part writes once into the page (<c>template#d-rowtpl</c>) and sets the text with <c>textContent</c> (SEC-05); a window that is
/// minimised says so (<c>.min</c>). The same row is in the list above a key and in the right-click menu of a key.
/// </summary>
public sealed class WindowRow(string title) : IComponent
{
    public bool Current { get; init; }

    public bool Minimised { get; init; }

    /// <summary>The words "Minimised" beside the title of a minimised window (a text key); written by the page, so the script makes no text.</summary>
    public const string MinKey = "desk.minimised";

    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css"); h.Use("c/TaskParts.css");
        h.Open(Tag.Div); h.Class("wrow"u8); if (Current) h.Class("cur"u8); if (Minimised) h.Class("min"u8); h.Set(Attr.Role, "none");
        h.Open(Tag.Button); h.Class("wrow-t"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Role, "menuitem"); h.Set(Attr.Data("act"), "activate"); if (Current) h.Set(Attr.AriaCurrent, "true");
        h.Open(Tag.Span); h.Text(title); h.Close(Tag.Span);
        h.Open(Tag.Em); h.T(MinKey); h.Close(Tag.Em);
        Icon.WriteSmall(ref h, Ic.Check, "wrow-ck");
        h.Close(Tag.Button);
        new RoundClose { Name = title }.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The key of an app in the taskbar (decision 817): the app's icon on a key of the same size and rounding for a local and a remote app. Under it one accent stroke for the ACTIVE app, two short ones when it has several open windows, a short grey
/// stroke for an app that is open in the background; a number only for notices. <see cref="Strokes"/>, <see cref="Background"/> and <see cref="Notices"/> are what the script writes at run time; a page may write them for a still picture
/// (the catalogue does). The key is a link of the app (a click without script opens it); with <c>data-app</c> it belongs to the desk's script.
/// </summary>
public sealed class TaskKey(AppEntry app) : IComponent
{
    public const int MaxStrokes = 2;

    /// <summary>The windows of the active app: one long accent stroke for one window, two short ones for several (at most <see cref="MaxStrokes"/>).</summary>
    public int Strokes { get; init; }

    /// <summary>The app is open in the background: one short grey stroke.</summary>
    public bool Background { get; init; }

    /// <summary>The number of notices of this app; 0 writes none (a number is never the number of windows).</summary>
    public int Notices { get; init; }

    /// <summary>The key of the app of the desk's own pins: carries <c>data-app</c> (the script's mark) even when the app has no window frame.</summary>
    public bool Dock { get; init; }

    /// <summary>The key of an app that is not pinned (<c>data-extra</c>, as the script's copy of the template): it opens in a tab of its own without script.</summary>
    internal bool Extra { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css"); h.Use("c/TaskParts.css");
        h.Open(Tag.A); h.Class("d-dk"u8); h.Set(Attr.Href, app.Href); if (!Base.Service.RequestChecks.IsLocalPath(app.Href)) h.NewTab();
        h.Set(Attr.AriaLabel, app.Name); h.Set(Attr.Title, app.Name); DeskDock.MarkFrame(ref h, app, Dock);
        if (Extra) h.Flag(Attr.Data("extra"));
        if (Strokes > 0) { h.Flag(Attr.Data("running")); h.Flag(Attr.Data("focused")); } else if (Background) h.Flag(Attr.Data("running"));
        new AppIcon(app).Write(ref h);
        Strokes_(ref h);
        if (Notices > 0) { h.Open(Tag.Span); h.Class("d-kn"u8); h.Number(Notices); h.Close(Tag.Span); }
        h.Close(Tag.A);
    }

    private void Strokes_(ref Html h)
    {
        h.Open(Tag.Span); h.Class("d-strokes"u8); h.Set(Attr.AriaHidden, "true");
        var n = Math.Min(Strokes, MaxStrokes);
        for (var i = 0; i < n; i++) { h.Open(Tag.I); h.Class("on"u8); h.Close(Tag.I); }
        if (n == 0 && Background) { h.Open(Tag.I); h.Close(Tag.I); }
        h.Close(Tag.Span);
    }
}

/// <summary>
/// One row of the list a click on a key opens (the owner's reference of 22 Dec): a picture at the left (the app's icon, or a small screen of a remote session), the title of the window in bold, under it small whether it is active, open or minimised,
/// and a tick at the right for the active one. No X and no other action: the click brings that window forward. Like <see cref="WindowRow"/> it is written once into the page (<c>template#d-choicetpl</c>) and filled by <c>Desk.js</c> with
/// <c>textContent</c> (SEC-05).
/// </summary>
public sealed class WindowChoice : IComponent
{
    /// <summary>The words of a row written by the page (the catalogue's still picture); the template of the script leaves them empty.</summary>
    public string? Title { get; init; }

    public string? State { get; init; }

    public bool Current { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css"); h.Use("c/TaskParts.css");
        h.Open(Tag.Button); h.Class("wch"u8); if (Current) h.Class("cur"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Role, "menuitem"); h.Set(Attr.Data("act"), "activate");
        h.Open(Tag.Span); h.Class("wch-i"u8); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("wch-t"u8); h.Open(Tag.B); if (Title is not null) h.Text(Title); h.Close(Tag.B); h.Open(Tag.Span); h.Class("wch-s"u8); if (State is not null) h.Text(State); h.Close(Tag.Span); h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Check, "wch-ck");
        h.Close(Tag.Button);
    }
}

/// <summary>One line of the right-click menu of a key: an icon and a word (<c>template#d-linetpl</c>, filled by <c>Desk.js</c>); what it does is the <c>data-act</c> the script sets, bound to the session and window of its key.</summary>
public sealed class TaskMenuLine : IComponent
{
    /// <summary>The icon and the words of a line written by the page (the catalogue's still picture); the template of the script leaves them empty.</summary>
    public string? Icon { get; init; }

    public string? Text { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css"); h.Use("c/TaskParts.css");
        h.Open(Tag.Button); h.Class("d-ml"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Role, "menuitem");
        h.Open(Tag.Span); h.Class("d-ml-i"u8); if (Icon is not null) Base.Ui.Icon.WriteSmall(ref h, Icon); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("d-ml-t"u8); if (Text is not null) h.Text(Text); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }
}
