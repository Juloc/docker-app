namespace Base.Ui;

/// <summary>
/// Pages of this server open side by side in one window (decision 962): a strip of tabs at the top or the left (the person's choice on this device) over frames, each of which stays alive while another is in front, so
/// switching loads nothing (a remote session goes on, a half-written text stays). The part writes the root with <paramref name="fallback"/>, what shows without script; the app's page script starts it with
/// <c>createFrameTabs</c> of <c>c/FrameTabs.js</c> and says which addresses may be a tab. The page around needs <c>frame-src 'self'</c> and the pages inside <c>frame-ancestors 'self'</c>, set by the app's server code for
/// exactly these pages (<c>SecurityHeaders.FrameSelfKey</c>, <c>SecurityHeaders.OwnPlaceKey</c>). A page in a tab finds the page around it with <c>c/FrameTabsHost.js</c>.
/// </summary>
/// <param name="fallback">What the page shows without script: links to the pages one by one (PAGE-01).</param>
public sealed class FrameTabs(IComponent fallback) : IComponent
{
    /// <summary>The words of the script, written by the server (I18N-01).</summary>
    private static readonly (Attr Name, string Key)[] Words =
    [
        (Attr.Data("t-label"), "frametabs.label"), (Attr.Data("t-close"), "frametabs.close"), (Attr.Data("t-left"), "frametabs.to_left"), (Attr.Data("t-top"), "frametabs.to_top"),
        (Attr.Data("t-full"), "frametabs.full"), (Attr.Data("t-opening"), "frametabs.opening"), (Attr.Data("t-lost"), "frametabs.lost"),
    ];

    public void Write(ref Html h)
    {
        h.Use("c/FrameTabs.css");
        h.Open(Tag.Div); h.Class("frame-tabs"u8); h.Set(Attr.Data("icons"), h.Icons.File); if (h.Icons.Filled) h.Set(Attr.Data("pack"), "filled");
        foreach (var (name, key) in Words) h.AttrT(name, key);
        fallback.Write(ref h);
        h.Close(Tag.Div);
    }
}
