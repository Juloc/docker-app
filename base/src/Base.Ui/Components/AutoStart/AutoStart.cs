namespace Base.Ui;

/// <summary>
/// A part that holds one form and presses its button for the person once the page is there (<c>&lt;b-autostart&gt;</c>, AutoStart.js): the sign-in page of an app that is linked to the hub and has no account yet (AUTH-09), where
/// the hub is the only way in. Without script the form is just there and one press starts it (PAGE-01); the script is a file of the app (CSP, no inline script). A page that must not start again (a flow that failed) does not write the part.
/// </summary>
public sealed class AutoStart(IComponent form) : IComponent
{
    private static readonly Attr DataPaused = Attr.Data("paused");

    /// <summary>The form waits for a press even with script (the catalogue's example, a page that only shows the part).</summary>
    public bool Paused { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/AutoStart.js");
        var part = new El(Tag.BAutoStart, form);
        if (Paused) part.Set(DataPaused, "1");
        part.Write(ref h);
    }
}
