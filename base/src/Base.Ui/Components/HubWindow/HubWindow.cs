namespace Base.Ui;

/// <summary>
/// The sign-in through the hub in a window of its own, for an INSTALLED app (decision 749): a part around the hub's form (<c>&lt;b-hubwindow&gt;</c>, HubWindow.js). An installed app that leaves its own
/// address for the hub is shown by Android in a browser frame, and the frame stayed after the way back; so in an installed app the script opens the hub's flow in a window of its own, the way back lands on
/// <see cref="DonePath"/> there, which tells this window and closes, and this window goes on to the next stop. In a browser tab, in a frame of a desk and without script the form posts here as before (PAGE-01).
/// </summary>
public sealed class HubWindow(IComponent form) : IComponent
{
    private static readonly Attr DataFramed = Attr.Data("framed");

    /// <summary>The page stands in a frame of a desk and its session is the frame's own of the SAME site (a window has it): the press opens the window there too (decision 1145).</summary>
    public bool Framed { get; init; }

    /// <summary>The page the window's flow ends on: it tells the app's window and closes (<see cref="HubWindowDone"/>).</summary>
    public const string DonePath = "/sign-in/window";

    public void Write(ref Html h)
    {
        h.Use("c/HubWindow.js");
        var part = new El(Tag.BHubWindow, form);
        if (Framed) part.Set(DataFramed, "1");
        part.Write(ref h);
    }
}

/// <summary>
/// The sign-in through the hub for an app in a frame of ANOTHER site's desk (decision 759, <c>&lt;b-hubframe&gt;</c>, HubWindow.js). A frame cannot be sent to the hub (the hub is never framed), and a window needs a tap, so the part is the hub's button: the tap opens a
/// window that runs the normal flow at top level and ends on <see cref="HubWindow.DonePath"/> with <c>frame=1</c>; that page posts a one-time code to this frame (only to its own origin), and the second form (<see cref="HandoverPath"/>) trades the code for the frame's own
/// session. Without script, or when the browser blocks the window, the first form posts in place as before.
/// </summary>
public sealed class HubFrame(IComponent beginForm, string? next) : IComponent
{
    /// <summary>The door that trades the code (a page of the app's sign-in): a post of the frame itself.</summary>
    public const string HandoverPath = "/sign-in/frame";

    /// <summary>The marker of a window that was opened for a frame: the page it ends on makes a code (decision 759).</summary>
    public const string FrameMark = "frame=1";

    public void Write(ref Html h)
    {
        h.Use("c/HubWindow.js");
        new El(Tag.BHubFrame, beginForm, new Form(HandoverPath, new HiddenField("code", ""), new HiddenField("next", next ?? "")) { Layout = "" }).Write(ref h);
    }
}

/// <summary>
/// The part of the page the window's flow ends on (<c>&lt;b-hubdone&gt;</c>): with script it tells the app's window that the sign-in is done and closes the window; the page around it says so and links on. For a frame's window (decision 759) it holds the one-time
/// <paramref name="code"/> and posts it to the window that opened this one, to its own origin only; if there is no such window any more it says so (<c>auth.frame_lost</c>): there is no other way to deliver the code.
/// </summary>
public sealed class HubWindowDone(string next, bool frame = false, string? code = null) : IComponent
{
    private static readonly Attr DataNext = Attr.Data("next"), DataFrame = Attr.Data("frame"), DataCode = Attr.Data("code");

    public void Write(ref Html h)
    {
        h.Use("c/HubWindow.js");
        h.Open(Tag.BHubDone); h.Set(DataNext, next);
        if (frame) { h.Set(DataFrame, "1"); if (code is not null) h.Set(DataCode, code); }
        if (frame) new El(Tag.P, new T("auth.frame_lost")).Set(Attr.Hidden, "").Write(ref h);
        h.Close(Tag.BHubDone);
    }
}
