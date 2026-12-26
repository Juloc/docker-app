namespace Base.Ui;

/// <summary>The mark of a link that a page in a window of the desk opens as a window of the desk (decision 1049): the data attribute and the one small script that reads it, so a page without such a link loads nothing.</summary>
internal static class DeskLink
{
    private static readonly Attr InDesk = Attr.Data("in-desk"), InDeskAt = Attr.UrlOf("data-in-desk");

    public static void Mark(ref Html h)
    {
        h.Use("c/OpenInDesk.js");
        h.Flag(InDesk);
    }

    /// <summary>The same for a link that leads to the app over a path of this server: <paramref name="address"/> is the app's own address, the one the desk is asked for.</summary>
    public static void Mark(ref Html h, string address)
    {
        h.Use("c/OpenInDesk.js");
        h.Set(InDeskAt, address);
    }
}
