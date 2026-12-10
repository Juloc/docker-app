using System.Globalization;
using Base.Ui;
using DockerApp.History;

namespace DockerApp.Machine;

// The parts of the first page that tell how it goes (the owner's words of 9 Dec 2026: "an overview of how it runs and what runs badly and where something must be done"). Kit classes and the few of Assets/app.css only; a part without data says
// ONE short sentence instead of an empty box (UI-29, D6). STOPGAPS for the base (CODE-07): a counter row of five boxes (the base's number strip holds four) and a list of lines with one button each (docs/STATE.md).

/// <summary>The five counters over the lists, each a link to where the number comes from: what runs, what is stopped, what is broken, the restarts and the updates the check found.</summary>
public sealed class BriefCounters(BriefCounts counts) : IComponent
{
    private static void Box(ref Html h, int? value, string labelKey, string href, string tone = "")
    {
        h.Open(Tag.A); h.Set(Attr.Href, href);
        h.Open(Tag.B); if (tone.Length > 0) h.Class(tone); if (value is { } n) h.Number(n); else h.Text("–"); h.Close(Tag.B);
        h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("brief-counts"u8);
        h.Open(Tag.Div); h.Class("trio"u8); h.Class("n5"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "brief.counts");
        Box(ref h, counts.Running, "brief.count.running", "/containers?f=running");
        Box(ref h, counts.Stopped, "brief.count.stopped", "/containers?f=stopped");
        Box(ref h, counts.Broken, "brief.count.broken", "/containers?f=look", counts.Broken > 0 ? "danger" : "");
        Box(ref h, counts.Restarts, "brief.count.restarts", "/containers?sort=restarts&dir=desc");
        Box(ref h, counts.Updates, "brief.count.updates", "/updates", counts.Updates > 0 ? "warn" : "");
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>One of the two lists, "must be done" or "risky": a line has an icon, what it is about, the reason in plain words and ONE button to the page where it is dealt with. Nothing to show is one sentence with a tick.</summary>
public sealed class BriefList(string titleKey, string noneKey, IReadOnlyList<BriefLine> lines, bool canWrite) : IComponent
{
    private const int Shown = 8;

    private static void Reason(ref Html h, BriefLine l)
    {
        if (l.N == 0) h.T(l.Key);
        else if (l.Key == "brief.risk.disk") h.T(l.Key, "n", l.N.ToString(CultureInfo.InvariantCulture));          // a share in per cent, not a count
        else h.Plural(l.Key, l.N);
    }

    private static void Button(ref Html h, BriefLine l, bool canWrite)
    {
        if (l.Post)
        {
            if (canWrite) PostButton.Write(ref h, l.Href, l.ButtonKey, ButtonKind.Quiet, "check");
            return;
        }
        h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Set(Attr.Href, l.Href); h.T(l.ButtonKey); h.Close(Tag.A);
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("panel"u8); h.Class("brief-list"u8);
        h.Open(Tag.Div); h.Class("dk-dpanel-h"u8); h.Open(Tag.Span); h.T(titleKey); if (lines.Count > 0) { h.Text(" ("); h.Number(lines.Count); h.Text(")"); } h.Close(Tag.Span); h.Close(Tag.Div);
        if (lines.Count == 0)
        {
            h.Open(Tag.P); h.Class("quiet"u8); Icon.Write(ref h, "check-circle"); h.T(noneKey); h.Close(Tag.P);
            h.Close(Tag.Section);
            return;
        }
        h.Open(Tag.Ul); h.Class("mini-list"u8); h.Class("ml-brief"u8);
        foreach (var l in lines.Take(Shown))
        {
            h.Open(Tag.Li); h.Class(l.Danger ? "d" : "w");
            Icon.Write(ref h, l.Icon);
            h.Open(Tag.Div); h.Class("t"u8);
            // line one: whom it is about (a link), or the counted words when it is about several; line two: why, where, since when, and which
            if (l.Subject is { } subject) { h.Open(Tag.A); h.Set(Attr.Href, l.SubjectHref ?? l.Href); h.Class("who"u8); h.Text(subject); h.Close(Tag.A); }
            else { h.Open(Tag.B); h.Class("who"u8); Reason(ref h, l); h.Close(Tag.B); }
            h.Open(Tag.Span);
            if (l.Subject is not null) { h.T(l.Key); if (l.Word is { } w) { h.Text(" · "); h.T("history.result." + w); } if (l.N > 1) { h.Text(" · ×"); h.Number(l.N); } if (l.At is { } at) { h.Text(" · "); h.Ago(at); } }
            if (l.Stack is { } stack) { if (l.Subject is not null) h.Text(" · "); h.Text(stack); }
            if (l.Detail is { } detail) h.Text(detail);
            if (l.Bytes > 0) h.Text(Fmt.Bytes(ref h, l.Bytes));
            h.Close(Tag.Span);
            h.Close(Tag.Div);
            Button(ref h, l, canWrite);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        if (lines.Count > Shown) { h.Open(Tag.P); h.Class("quiet"u8); h.Class("brief-more"u8); h.T("brief.more", "n", (lines.Count - Shown).ToString(CultureInfo.InvariantCulture)); h.Close(Tag.P); }
        h.Close(Tag.Section);
    }
}

/// <summary>Where the disk goes by kind (images, the containers' own layers, volumes, build cache) as bars of the whole that Docker holds; before Docker has counted, one sentence.</summary>
public sealed class DiskSplitPanel(DiskSplit? split) : IComponent
{
    private static void Bar(ref Html h, string key, long bytes, long total) => new Meter(Math.Round(100.0 * bytes / total), 100) { LabelKey = key, Text = Fmt.Bytes(ref h, bytes) }.Write(ref h);

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("panel"u8);
        h.Open(Tag.Div); h.Class("dk-dpanel-h"u8); h.Open(Tag.Span); h.T("brief.disk.title"); h.Close(Tag.Span); h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span); h.Open(Tag.A); h.Set(Attr.Href, "/cleanup"); h.T("cleanup.link"); h.Close(Tag.A); h.Close(Tag.Div);
        if (split is null or { Total: <= 0 }) { h.Open(Tag.P); h.Class("quiet"u8); h.T("brief.disk.none"); h.Close(Tag.P); h.Close(Tag.Section); return; }
        h.Open(Tag.Div); h.Class("brief-meters"u8);
        Bar(ref h, "brief.disk.images", split.Images, split.Total);
        Bar(ref h, "brief.disk.containers", split.Containers, split.Total);
        Bar(ref h, "brief.disk.volumes", split.Volumes, split.Total);
        Bar(ref h, "brief.disk.cache", split.Cache, split.Total);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>The five biggest users of the CPU (per cent of the machine) or of the memory, each a link to its container; no measurement yet is one sentence.</summary>
public sealed class TopPanel(string titleKey, IReadOnlyList<TopUse> top, bool cpu) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("panel"u8);
        h.Open(Tag.Div); h.Class("dk-dpanel-h"u8); h.Open(Tag.Span); h.T(titleKey); h.Close(Tag.Span); h.Close(Tag.Div);
        if (top.Count == 0) { h.Open(Tag.P); h.Class("quiet"u8); h.T("brief.top.none"); h.Close(Tag.P); h.Close(Tag.Section); return; }
        h.Open(Tag.Ul); h.Class("mini-list"u8); h.Class("ml-top"u8);
        foreach (var t in top)
        {
            h.Open(Tag.Li);
            h.Open(Tag.A); h.SetUrl(Attr.Href, "/containers/", t.Name); h.Text(t.Name); h.Close(Tag.A);
            h.Open(Tag.B); h.Text(cpu ? Fmt.Percent(ref h, t.Value) : Fmt.Bytes(ref h, t.Value)); h.Close(Tag.B);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }
}

/// <summary>The last lines of the history in words and when, and the way to all of them; nothing yet is one sentence. It arrives after the page (<see cref="RecentPart"/>), so the first page keeps its trips to the database.</summary>
public sealed class RecentPanel(IReadOnlyList<HistoryLine> lines) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("panel"u8);
        h.Open(Tag.Div); h.Class("dk-dpanel-h"u8); h.Open(Tag.Span); h.T("brief.recent.title"); h.Close(Tag.Span); h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span); h.Open(Tag.A); h.Set(Attr.Href, "/history"); h.T("brief.recent.all"); h.Close(Tag.A); h.Close(Tag.Div);
        if (lines.Count == 0) { h.Open(Tag.P); h.Class("quiet"u8); h.T("brief.recent.none"); h.Close(Tag.P); h.Close(Tag.Section); return; }
        h.Open(Tag.Ul); h.Class("mini-list"u8); h.Class("ml-recent"u8);
        foreach (var l in lines)
        {
            h.Open(Tag.Li);
            h.Open(Tag.Span); h.Class("what"u8);
            if (HistoryRules.HasText(l.Action)) h.T("history.action." + l.Action); else h.Text(l.Action);
            if (l.Times > 1) { h.Text(" ×"); h.Num(l.Times); }
            if (l.Target is { Length: > 0 } target) { h.Text(" "); h.Open(Tag.B); h.Text(target); h.Close(Tag.B); }
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("when"u8); h.Ago(l.At); h.Close(Tag.Span);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }
}

/// <summary>The last six lines of the history as a part that arrives after the first page, in a box of a fixed height (SHELL-02).</summary>
[Part("/parts/recent", "docker.read")]
public sealed class RecentPart(ReadHistory read) : Part
{
    private IReadOnlyList<HistoryLine> _lines = [];

    public const string Address = "/parts/recent";

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new HistoryIn(Limit: 6));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _lines = result.Value.Lines;
    }

    public override IComponent Define() => new RecentPanel(_lines);
}
