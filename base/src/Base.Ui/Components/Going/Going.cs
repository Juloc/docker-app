namespace Base.Ui;

/// <summary>
/// The bar that says the next page is loading (decision 1176), for a page in a window of another page (the desk of a hub) or in an installed app, where the browser shows no loading sign of its own. The frame of every
/// page writes it once (<c>PageHost</c>, <c>ErrorPages</c>); <c>Going.js</c> shows it. It changes no page (UI-32): without script and without the Navigation API there is nothing.
/// </summary>
internal static class Going
{
    public static void Write(ref Html h)
    {
        h.Use("c/Going.css"); h.Use("c/Going.js");
        h.Open(Tag.BGoing); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.BGoing);
    }
}
