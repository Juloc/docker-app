namespace Base.Ui;

/// <summary>
/// Asks once whether the app shall be installed (decision 970): its own window without tabs and address bar, in which a browser also leaves keys like Ctrl+W to the page. Only where the browser offers it (<c>beforeinstallprompt</c>:
/// Chrome and Edge, not installed yet), never in a frame, in the installed window or on a phone. It never comes into a page that is shown (decision 878): the script notes the offer in the cookie <see cref="Cookie"/> and the server writes the card from the
/// next page on. "Not now" and an installation are remembered on this device, it is never asked again. Without script it is not seen. The desk shows it with <c>DeskFrame.AskInstall</c>.
/// </summary>
public sealed class InstallAsk(string name) : IComponent
{
    /// <summary>The app's own picture beside the question (a path of this server); without it the card has none.</summary>
    public string? Image { get; init; }

    /// <summary>The card in place, seen at once and without its script: for the catalogue.</summary>
    public bool Still { get; init; }

    /// <summary>The cookie <c>InstallAsk.js</c> writes: <c>offered</c> once the browser offered the installation, <c>done</c> once the person answered.</summary>
    internal const string Cookie = "b_install";

    /// <summary>This browser offered the installation on an earlier page and the person has not answered: the card is written seen.</summary>
    internal bool Offered { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/InstallAsk.css");
        if (Still) { Card(ref h); return; }
        h.Use("c/InstallAsk.js");
        h.Open(Tag.BInstall); if (!Offered) h.Flag(Attr.Hidden);
        Card(ref h);
        h.Close(Tag.BInstall);
    }

    private void Card(ref Html h)
    {
        h.Open(Tag.Div); h.Class("install-ask"u8); h.Set(Attr.Role, "status");
        if (Base.Service.RequestChecks.IsOwnImagePath(Image)) new AppIcon("/icon.svg", name, Ic.Grid, Image).Write(ref h);
        h.Open(Tag.Div); h.Class("install-t"u8);
        h.Open(Tag.B); h.T("install.ask", ("name", name)); h.Close(Tag.B);
        h.Open(Tag.Span); h.T("install.sub"); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("install-b"u8);
        Button(ref h, "no", "ghost", "install.no");
        Button(ref h, "yes", "go", "install.yes");
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Button(ref Html h, string act, string kind, string words)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class(kind); h.Class("sm"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("act"), act); h.T(words); h.Close(Tag.Button);
    }
}
