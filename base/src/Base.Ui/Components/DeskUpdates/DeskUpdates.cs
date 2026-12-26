namespace Base.Ui;

/// <summary>The desk's own update while it runs (decision 903): from which version to which, the step it is at (0 back up, 1 download, 2 install, 3 restart, 4 check), how far the whole is (0 to 1), and whether it is through.</summary>
public sealed record DeskSelfUpdate(string From, string To, int Step, double Fraction, bool Done = false);

/// <summary>
/// The updates on the desk (decision 903): a key in the taskbar left of the clock with the number of waiting updates (<see cref="Count"/>; none: no key) and a ring while some run (<see cref="Running"/>, 0 to 1), which opens the app that lists them
/// (<see cref="App"/>, <see cref="Href"/>); and, while the desk's own server is updated (<see cref="Self"/>), one calm sheet over the whole screen with the five steps. <see cref="Poll"/> is an address of THIS server that answers
/// <c>{ "count": n, "running": 0..1 or null, "self": { "from", "to", "step", "fraction", "done" } or null }</c>: the script asks only it, never an update agent or another app; while the server restarts it keeps asking and the sheet stays.
/// </summary>
public sealed record DeskUpdates(string App, string Href, int Count, string? Poll = null)
{
    public double? Running { get; init; }

    public DeskSelfUpdate? Self { get; init; }

    /// <summary>The picture in the middle of the sheet (a path of this server): the desk's own icon.</summary>
    public string? Image { get; init; }
}

/// <summary>The key of the taskbar (<see cref="DeskUpdates"/>).</summary>
internal sealed class DeskUpdatesKey(DeskUpdates data) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/DeskUpdates.css");
        h.Open(Tag.A); h.Class("d-tray-btn"u8); h.Class("du-key"u8); h.Set(Attr.Href, data.Href); h.Flag(Attr.Data("frame")); h.Set(Attr.Data("app"), data.App);
        if (data.Count == 0 && data.Running is null) h.Flag(Attr.Hidden);
        h.AttrT(Attr.AriaLabel, "desk.updates"); h.AttrT(Attr.Title, "desk.updates");
        Icon.WriteSmall(ref h, "upload");
        h.Open(Tag.Span); h.Class("du-n"u8); if (data.Count == 0) h.Flag(Attr.Hidden); h.Number(data.Count); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("du-ring"u8); h.Class(DeskUpdatesSheet.Share(data.Running ?? 0)); h.Set(Attr.AriaHidden, "true"); if (data.Running is null) h.Flag(Attr.Hidden); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}

/// <summary>The sheet over the whole desk while its own server is updated, and the script that keeps the key and the sheet current (<c>b-updates</c>, <c>DeskUpdates.js</c>). Written once per page, outside the taskbar, so a phone has it too.</summary>
internal sealed class DeskUpdatesSheet(DeskUpdates data) : IComponent
{
    private static readonly string[] Steps = ["desk.update_s1", "desk.update_s2", "desk.update_s3", "desk.update_s4", "desk.update_s5"];

    /// <summary>The class that says the share of a ring in whole percent (the ring part's own steps, <c>--ring-p</c>): a page may not write a style (SEC-02).</summary>
    internal static string Share(double v) => "dial-p-" + ((int)Math.Round(Math.Clamp(v, 0, 1) * 100)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public void Write(ref Html h)
    {
        h.Use("c/DeskUpdates.css"); h.Use("c/DeskUpdates.js");
        var self = data.Self;
        h.Open(Tag.BUpdates); if (data.Poll is { } poll && Base.Service.RequestChecks.IsLocalPath(poll)) h.Set(Attr.Data("poll"), poll);
        h.Open(Tag.Div); h.Class("du-sheet"u8); if (self is { Done: true }) h.Class("done"u8); h.Set(Attr.Role, "status"); h.Set(Attr.Of("aria-live"), "polite"); if (self is null) h.Flag(Attr.Hidden);
        h.Open(Tag.Div); h.Class("du-card"u8);
        h.Open(Tag.Span); h.Class("du-pic"u8); h.Class(Share(self?.Fraction ?? 0)); h.Set(Attr.AriaHidden, "true");
        if (Base.Service.RequestChecks.IsOwnImagePath(data.Image)) { h.Open(Tag.Img); h.Set(Attr.Src, data.Image!); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "84"); h.Set(Attr.Height, "84"); h.Close(Tag.Img); }
        h.Close(Tag.Span);
        h.Open(Tag.H2); h.T("desk.update_self"); h.Close(Tag.H2);
        h.Open(Tag.P); h.Class("du-v"u8);
        h.Open(Tag.Span); h.Class("du-from"u8); h.Text(self?.From ?? ""); h.Close(Tag.Span); h.Text(" \u2192 "); h.Open(Tag.B); h.Class("du-to"u8); h.Text(self?.To ?? ""); h.Close(Tag.B);
        h.Close(Tag.P);
        h.Open(Tag.Ol); h.Class("du-steps"u8);
        for (var i = 0; i < Steps.Length; i++)
        {
            h.Open(Tag.Li); if (self is not null && (self.Done || i < self.Step)) h.Class("ok"u8); else if (self is not null && i == self.Step) h.Class("run"u8);
            h.Open(Tag.Span); h.Class("du-mark"u8); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Span); h.Open(Tag.Span); h.T(Steps[i]); h.Close(Tag.Span);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
        h.Open(Tag.P); h.Class("du-hint"u8); h.T("desk.update_hint"); h.Close(Tag.P);
        h.Close(Tag.Div); h.Close(Tag.Div);
        h.Close(Tag.BUpdates);
    }
}
