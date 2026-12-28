using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// The notifications page's content (owner, 21 Dec): ONE set-in tray with raised white cards, 3D icon tiles and a tag with an icon at the right ("Läuft", "Neu", "Fertig", "Fehler"), never a dot. First what runs (a card with a thin flat bar:
/// known = one fill, unknown = Material's linear motion), then what ended and was not seen (red before green), then the notifications by day; nothing at all is the existing empty state. A card is at least 64 px high and its title is two lines at most.
/// Titles, labels and bodies are text of other people: they are written encoded only. <c>b-notify</c> swaps the tray (<c>data-np</c>, <see cref="NotifyHost.TrayAt"/>) when the live channel says something changed.
/// </summary>
public sealed class NoticeTray(IReadOnlyList<ActivityView> running, IReadOnlyList<ActivityResult> results, IReadOnlyList<NoticeEntry> entries) : IComponent, IMarksFrame
{
    PageMarks IMarksFrame.Marks => PageMarks.Tray;

    /// <summary>The part the live swap asks for instead of the notifications' tray (the page of all actions, which shows jobs only); null: the notifications page.</summary>
    public string? Source { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/NoticeTray.css"); if (running.Count > 0) h.Use("c/ActivityRing.css");
        h.Open(Tag.Div); h.Class("np-tray"u8); h.Set(Attr.Data("np"), "tray"); if (Source is not null) h.Set(Attr.Data("src"), Source);
        if (running.Count == 0 && results.Count == 0 && entries.Count == 0)
        {
            new EmptyState(Source is null ? Ic.Bell : Ic.Activity, Source is null ? "notif.none" : "activities.none") { Compact = true }.Write(ref h);
            h.Close(Tag.Div);
            return;
        }
        if (running.Count > 0)
        {
            Group(ref h, "profile.group_running");
            foreach (var a in running) Job(ref h, a);
            h.Close(Tag.Section);
        }
        if (results.Count > 0)
        {
            Group(ref h, "profile.group_ended");
            foreach (var r in results) Result(ref h, r);
            h.Close(Tag.Section);
        }
        var zone = h.Context.Zone;
        var today = Format.DayNumber(h.Context.Now, zone);
        for (var day = 0; day < 3; day++)
        {
            var any = false;
            foreach (var e in entries.OrderByDescending(x => x.At))        // the newest first inside a day, whatever order the list came in
            {
                var age = today - Format.DayNumber(e.At, zone);
                if (Math.Min(Math.Max(age, 0), 2) != day) continue;
                if (!any) { Group(ref h, day == 0 ? "profile.group_today" : day == 1 ? "profile.group_yesterday" : "profile.group_older"); any = true; }
                Note(ref h, e);
            }
            if (any) h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
    }

    private static void Group(ref Html h, string titleKey)
    {
        h.Open(Tag.Section); h.Class("np-grp"u8); h.AttrT(Attr.AriaLabel, titleKey);
        h.Open(Tag.H3); h.Class("grp-title"u8); h.T(titleKey); h.Close(Tag.H3);
    }

    private static void Tile(ref Html h, string tone, string icon)
    {
        h.Open(Tag.Span); h.Class("dot"u8); h.Class("tone"u8); h.Class(tone); Icon.WriteSmall(ref h, icon); h.Close(Tag.Span);
    }

    private static void Tag_(ref Html h, string kind, string icon, string textKey, bool turn = false)
    {
        h.Open(Tag.Span); h.Class("badge"u8); h.Class(kind); Icon.WriteSmall(ref h, icon, turn ? "turn" : null); h.T(textKey); h.Close(Tag.Span);
    }

    private static void Job(ref Html h, ActivityView a)
    {
        h.Open(Tag.Div); h.Class("np-card"u8); h.Class("job"u8);
        Tile(ref h, "k-job", Ic.Refresh);
        h.Open(Tag.Span); h.Class("rn"u8); h.Text(a.Label); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("np-end"u8); Tag_(ref h, "wait", Ic.Refresh, "profile.tag_running", turn: true); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("rm"u8);
        if (a.Done is { } done && a.Total is { } total) h.T("profile.items", ("done", done.ToString(CultureInfo.InvariantCulture)), ("total", total.ToString(CultureInfo.InvariantCulture)));
        else if (a.Percent is { } p) h.T("profile.percent_done", ("pct", p.ToString(CultureInfo.InvariantCulture)));
        else h.T("profile.length_open");
        h.Close(Tag.Span);
        Bar(ref h, a.Percent);
        h.Close(Tag.Div);
    }

    /// <summary>The bar of a job is the Meter's bar (one definition, Meter.css): known = a fill of that percent (a width class, no style, SEC-02), unknown = the two moving segments (ActivityRing.css).</summary>
    internal static void Bar(ref Html h, int? percent)
    {
        h.Use("c/Meter.css"); if (percent is null) h.Use("c/ActivityRing.css");
        var formB = percent is not null && PartForms.Of(PartForm.App, h.Forms.Meter) == PartForm.B;
        h.Open(Tag.Span); h.Class("meter"u8); if (formB) h.Class("f-b"u8);
        if (percent is { } p)
        {
            h.Set(Attr.Role, "progressbar"); h.Set(PartWords.AriaValueMin, "0"); h.Set(PartWords.AriaValueMax, "100"); h.Set(PartWords.AriaValueNow, p.ToString(CultureInfo.InvariantCulture));
            Meter.Fill(ref h, Math.Clamp(Math.Max(p, p > 0 ? 2 : 0), 0, 100), formB);
        }
        else
        {
            h.Class("ind"u8);
            h.Open(Tag.B); h.Open(Tag.I); h.Close(Tag.I); h.Close(Tag.B);
            h.Open(Tag.B); h.Class("s"u8); h.Open(Tag.I); h.Close(Tag.I); h.Close(Tag.B);
        }
        h.Close(Tag.Span);
    }

    private static void Result(ref Html h, ActivityResult r)
    {
        h.Open(Tag.Div); h.Class("np-card"u8); h.Class("note"u8); h.Class("end"u8);
        Tile(ref h, r.Failed ? "k-err" : "k-ok", r.Failed ? Ic.Alert : Ic.CheckCircle);
        h.Open(Tag.Span); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8); h.Text(r.Label); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("rm"u8); h.Text(h.NoticeText(r.At)); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("np-end"u8);
        if (r.Failed) Tag_(ref h, "danger", Ic.Alert, "profile.tag_failed"); else Tag_(ref h, "ok", Ic.Check, "profile.tag_done");
        h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    private static void Note(ref Html h, NoticeEntry e)
    {
        var linked = e.Link is { } l && (RequestChecks.IsLocalPath(l) || l.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        // a card with buttons cannot be a link as a whole (a form stands in no link): its title is the link then
        var answers = NoticeButtons.Any(e);
        var whole = linked && !answers;
        h.Open(whole ? Tag.A : Tag.Div); h.Class("np-card"u8); h.Class("note"u8); if (!e.Read) h.Class("unread"u8); if (answers) h.Class("answers"u8);
        if (whole) { h.Set(Attr.Href, e.Link!); if (!RequestChecks.IsLocalPath(e.Link!)) h.NewTab(); }
        if (!e.Read) h.Set(Attr.Data("id"), e.Id.ToString(CultureInfo.InvariantCulture));
        // about another app: that app's icon and name; the app's own messages keep the tile that says how grave it is
        if (!e.Other || !NoticePicture.Write(ref h, e)) Tile(ref h, e.Level == "danger" ? "k-err" : e.Level == "ok" ? "k-ok" : e.Level == "warn" ? "k-budget" : "k-job", e.Level == "danger" || e.Level == "warn" ? Ic.Alert : e.Level == "ok" ? Ic.CheckCircle : Ic.Bell);
        h.Open(Tag.Span); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8);
        if (linked && answers) { h.Open(Tag.A); h.Set(Attr.Href, e.Link!); if (!RequestChecks.IsLocalPath(e.Link!)) h.NewTab(); h.Text(e.Title); h.Close(Tag.A); }
        else h.Text(e.Title);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("rm"u8);
        h.Open(Tag.Span); h.Class("rt"u8); if (e.Other) { h.Text(e.App); h.Text(" \u00b7 "); } h.Text(h.NoticeText(e.At)); h.Close(Tag.Span);
        if (e.Body.Length > 0) { h.Open(Tag.Span); h.Class("rb"u8); h.Text(e.Body.ReplaceLineEndings(" ")); h.Close(Tag.Span); }      // a phone: under the time, two lines; wide: after it with a dot (NoticeTray.css)
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        if (!e.Read) { h.Open(Tag.Span); h.Class("np-end"u8); Tag_(ref h, "accent", Ic.Bell, "profile.tag_new"); h.Close(Tag.Span); }
        NoticeButtons.Write(ref h, e, Bell.Address);
        h.Close(whole ? Tag.A : Tag.Div);
    }
}
