using Microsoft.AspNetCore.Http;

namespace Base.Web;

/// <summary>
/// The sign-in of an app page shown in a window of a desk (decision 467): the person is already signed in at the hub, so the page starts the hub's flow by itself (the button pressed for them) instead of asking for one more press.
/// It is only for a page the browser says is in a frame (<c>Sec-Fetch-Dest: iframe</c>) and only while the hub is offered. The loop guard is a marker in the return path: the automatic start sends the person on with <c>bd_auto=1</c> in
/// the path they come back to, so when they arrive at the sign-in again without a session (the browser keeps no cookie of the frame, or the hub refused) the marker is there and the page shows the button instead of starting again.
/// At most one automatic start per visit; a page outside a frame never starts by itself.
/// </summary>
internal static class FramedSignIn
{
    public const string Marker = "bd_auto=1";

    /// <summary>The browser says this request loads a frame.</summary>
    public static bool InFrame(HttpRequest request) => request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe";

    /// <summary>The return path already carries the marker: an automatic start was made for this visit.</summary>
    public static bool Marked(string? next)
    {
        if (next is null) return false;
        var q = next.IndexOf('?', StringComparison.Ordinal);
        return q >= 0 && next[(q + 1)..].Split('&').Contains(Marker, StringComparer.Ordinal);
    }

    /// <summary>The return path with the marker added (the home page when there is none).</summary>
    public static string Mark(string? next)
    {
        var path = next ?? "/";
        return Marked(path) ? path : path + (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + Marker;
    }

    /// <summary>Whether the page starts the hub's flow by itself: in a frame, the hub offered, no failed flow, and no earlier automatic start for this visit, and a way back the hub keeps (<see cref="HubSignIn.SafePath"/>: short, plain characters), else the marker would be dropped and the guard lost.</summary>
    public static bool ShouldStart(bool inFrame, bool hubOffered, bool hubFailed, string? next) => inFrame && hubOffered && !hubFailed && !Marked(next) && HubSignIn.SafePath(Mark(next)) is not null;
}
