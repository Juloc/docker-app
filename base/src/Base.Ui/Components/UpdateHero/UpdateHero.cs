using Base.Service;

namespace Base.Ui;

/// <summary>What the head of the updates list says: updates are <c>Ready</c>, are <c>Running</c>, all are <c>Done</c> (current), or the run ended with some <c>Failed</c> (put back).</summary>
public enum UpdateHeroState { Ready, Running, Done, Failed }

/// <summary>
/// The head of an updates page (the owner's design of 22 December): one 3D picture with the count of waiting updates as a badge, the state in words, one line of why ("3 with a security fix, 1 restart needed, last looked today 01:30")
/// and, only while something runs, the meter of the whole run with its percent and the words of what is being done. Server-written from the state; a page that follows a running update writes it again (inside a
/// <see cref="LiveRegion"/> or with <see cref="NoScriptRefresh"/>). Texts: <c>updatehero.*</c>; <see cref="Why"/>, <see cref="Now"/> are the app's words.
/// </summary>
/// <param name="state">The state of the list.</param>
/// <param name="count">The updates waiting (Ready, Running: how many are left), or, for Failed, how many were put back; ignored for Done.</param>
public sealed class UpdateHero(UpdateHeroState state, int count) : IComponent
{
    private string? _image;

    /// <summary>The picture (the family's 3D image of the Rechner app, a path of this server, <c>IsOwnImagePath</c>); null draws the symbol of <see cref="Symbol"/> in a tile.</summary>
    public string? ImageHref { get => _image; init => _image = value is null || RequestChecks.IsOwnImagePath(value) ? value : throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(ImageHref)); }

    /// <summary>The symbol of the tile when there is no picture; default the update sign.</summary>
    public string Symbol { get; init; } = Ic.Refresh;

    /// <summary>The one line of why, as words of the app (encoded); null writes an empty line of the same height.</summary>
    public string? Why { get; init; }

    /// <summary>The whole run, 0 to 100, while the state is Running.</summary>
    public int Percent { get; init; }

    /// <summary>What is being done now ("Finanzen: Herunterladen · 40 von 72 MB"), as words of the app (encoded), while Running.</summary>
    public string? Now { get; init; }

    public void Write(ref Html h)
    {
        var n = Math.Max(0, count);
        var running = state == UpdateHeroState.Running;
        h.Use("c/UpdateHero.css");
        h.Open(Tag.Section); h.Class("card"u8); h.Class("ur-hero"u8); if (state == UpdateHeroState.Done) h.Class("done"u8);
        h.Open(Tag.Span); h.Class("ur-hero-ico"u8);
        if (_image is not null)
        {
            h.Open(Tag.Img); h.Class("ur-hero-img"u8); h.Set(Attr.Src, _image); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "128"); h.Set(Attr.Height, "128"); h.Close(Tag.Img);
        }
        else
        {
            h.Open(Tag.Span); h.Class("ur-hero-sym"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, IconSprite.Has(Symbol) ? Symbol : Ic.Refresh); h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("ur-hero-n"u8); h.Set(Attr.AriaHidden, "true");
        if (state == UpdateHeroState.Done) Icon.WriteSmall(ref h, Ic.Check); else h.Text(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("ur-hero-text"u8);
        h.Open(Tag.Div); h.Class("ur-hero-state"u8); h.Set(Attr.Role, "status");
        switch (state)
        {
            case UpdateHeroState.Ready: if (n == 1) h.T("updatehero.ready_one"); else h.T("updatehero.ready", ("n", n)); break;
            case UpdateHeroState.Running: h.T(n == 1 ? "updatehero.running_one" : "updatehero.running"); break;
            case UpdateHeroState.Done: h.T("updatehero.done"); break;
            default: h.T("updatehero.failed", ("n", n)); break;
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("ur-hero-why"u8); if (Why is null) h.Text("\u00a0"); else h.Text(Why); h.Close(Tag.Div);
        h.Close(Tag.Div);
        // the meter of the whole run: written always (the head keeps its size), shown only while something runs
        h.Open(Tag.Div); h.Class("ur-hero-meter"u8); if (!running) h.Flag(Attr.Hidden);
        var pct = Math.Clamp(Percent, 0, 100);
        h.Open(Tag.Span); h.Class("ur-hero-pct"u8); h.Text(PartWords.PercentText[pct]); h.Close(Tag.Span);
        new Meter(pct, 100) { Bare = true, LabelKey = "updatehero.progress" }.Write(ref h);
        h.Open(Tag.Span); h.Class("ur-hero-now"u8); h.Class("muted"u8); h.Text(Now ?? ""); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}
