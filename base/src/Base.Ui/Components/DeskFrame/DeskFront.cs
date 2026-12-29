using Base.Service;

namespace Base.Ui;

/// <summary>
/// The program that stood in front on a phone when its desk was left (decision 1132), as <c>DeskFront.js</c> keeps it in the cookie <see cref="Cookie"/>: the server draws that window full screen with the first paint (878), at the page it showed.
/// It comes from the browser, so it only chooses among what the page wrote anyway: a window the host gave, and in it a page of the SAME origin as the address the host chose (SEC-02); nothing of it adds a window or an origin.
/// </summary>
internal sealed record DeskFront(string App, string Href, string At)
{
    public const string Cookie = "b_front";

    public static DeskFront? Read(string? value) =>
        value is { Length: > 0 and <= 4096 } && value.Split('\n') is [var app, var href, var at] && app.Length > 0 ? new(app, href, at) : null;

    /// <summary>The window it names among <paramref name="windows"/> that show a program: the one of its app at its address, else the last of its app (a host may write a window at the app's own address); -1: none.</summary>
    public int Find(IReadOnlyList<DeskWin> windows, Func<DeskWin, bool> shows)
    {
        var found = -1;
        for (var i = 0; i < windows.Count; i++)
        {
            if (windows[i].App.Id != App || !shows(windows[i])) continue;
            if (windows[i].Href == Href) return i;
            found = i;
        }
        return found;
    }

    /// <summary>The page to show in a window whose address is <paramref name="window"/>: a path of this server that may be a window (<see cref="DeskPlaces.OpenPath"/>), or an address of the window's own origin; null: the window's address.</summary>
    public string? PageFor(string window, string deskPath)
    {
        if (At.Length == 0) return null;
        if (RequestChecks.IsLocalPath(window)) return DeskPlaces.OpenPath(At, deskPath);
        return Uri.TryCreate(window, UriKind.Absolute, out var home) && Uri.TryCreate(At, UriKind.Absolute, out var page) && home.Scheme is "http" or "https"
            && page.Scheme == home.Scheme && page.Host == home.Host && page.Port == home.Port && page.UserInfo.Length == 0 ? page.AbsoluteUri : null;
    }
}
