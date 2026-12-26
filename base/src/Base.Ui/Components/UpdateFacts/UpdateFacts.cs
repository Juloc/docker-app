namespace Base.Ui;

/// <summary>
/// The facts of an updates page under its title, as large tags: security (amber, shield), restart (blue, power), put back (amber) or, when nothing waits, one green tag "all up to date"; at the end (on a phone under them) when
/// it was looked for. Below 480 px the tags are one row that swipes sideways, with the soft edge of the chips; it never wraps. The page's title takes the size of the draft (26 px). A count of 0 writes no tag, and with nothing to say nothing is written. The title is the page's own <c>h1</c>. Texts: <c>updatefacts.*</c>; <see cref="Checked"/> is the app's words (encoded).
/// </summary>
public sealed class UpdateFacts : IComponent
{
    /// <summary>How many of the waiting updates close a security hole.</summary>
    public int Security { get; init; }

    /// <summary>How many restart what they update.</summary>
    public int Restart { get; init; }

    /// <summary>How many were put back (the old version runs again).</summary>
    public int PutBack { get; init; }

    /// <summary>Nothing waits: the green tag "all up to date".</summary>
    public bool Done { get; init; }

    /// <summary>When it was looked for, as a whole line of the app ("Last looked today 01:30"); null writes none.</summary>
    public string? Checked { get; init; }

    /// <summary>Keeps the row of the tags at its height although no tag is there, so the first tag that appears during a run moves nothing: set it while something runs and for a while after.</summary>
    public bool KeepRoom { get; init; }

    public void Write(ref Html h)
    {
        if (Security <= 0 && Restart <= 0 && PutBack <= 0 && !Done && Checked is null && !KeepRoom) return;
        h.Use("c/UpdateFacts.css");
        h.Use("c/UpdateBadge.css");
        h.Use("c/Swipe.js");
        h.Use("c/Dock.css");       // the fades of the edges
        h.Open(Tag.Div); h.Class("ur-facts"u8);
        // one row of a fixed height (a phone swipes it); none without a tag, so no empty strip stands above the line
        if (Security > 0 || Restart > 0 || PutBack > 0 || Done || KeepRoom)
        {
            h.Open(Tag.Div); h.Class("ur-tagrow"u8); h.Class("swipe"u8); if (KeepRoom) h.Class("keep"u8);
            if (Security > 0) Badge.Large(ref h, "warn", Ic.Shield, "updatefacts.security", Security);
            if (Restart > 0) Badge.Large(ref h, "info", "power", "updatefacts.restart", Restart);
            if (PutBack > 0) Badge.Large(ref h, "warn", "refund", "updatefacts.put_back", PutBack);
            if (Done) Badge.Large(ref h, "ok", Ic.CheckCircle, "updatefacts.done", null);
            h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
            h.Close(Tag.Div);
        }
        if (Checked is not null) { h.Open(Tag.Span); h.Class("ur-when"u8); h.Text(Checked); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }
}
