using Base.Ui;
using DockerApp.Events;
using DockerApp.History;
using DockerApp.Machine;

namespace DockerApp;

// STOPGAPS for the base (CODE-07): the parts of a dense admin page that the catalogue does not have yet: a dense table with a two-line row on a phone, the state tag, the row actions, the status strip, the day's load panel and the
// "needs a look" list. Each writes classes of the kit and of Assets/app.css only (no style, no script, COLOR-01); the base chief has been told (docs/V1-BUILD.md). When the base has them, these go and the base's parts take their place.

/// <summary>Numbers and sizes in the person's language: "9,4 GB", "180 MB", "3,1 MB/s", "18 %".</summary>
public static class Fmt
{
    private const double Mb = 1024 * 1024, Gb = 1024 * Mb;

    public static string Number(ref Html h, double value, int decimals)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Number(b, value, decimals, h.Texts.Format)]);
    }

    public static string Percent(ref Html h, double value) => Number(ref h, value, 0) + " %";

    /// <summary>A size: gigabytes from one gigabyte on, else megabytes; one decimal below ten.</summary>
    public static string Bytes(ref Html h, double bytes) =>
        bytes >= Gb ? Number(ref h, bytes / Gb, bytes < 10 * Gb ? 1 : 0) + " GB" : Number(ref h, bytes / Mb, bytes < 10 * Mb ? 1 : 0) + " MB";

    /// <summary>A size in gigabytes whatever its size (two numbers of a pair stand in the same unit: "9,4 / 16 GB").</summary>
    public static string InGb(ref Html h, double bytes) => Number(ref h, bytes / Gb, bytes < 10 * Gb ? 1 : 0);

    public static string Rate(ref Html h, double bytesPerSecond) => Number(ref h, bytesPerSecond / Mb, bytesPerSecond < 10 * Mb ? 1 : 0) + " MB/s";
}

/// <summary>Text with a number made at write time (the person's language and decimals): a size, a percent.</summary>
public delegate string Make(ref Html h);

public sealed class Written(Make make) : IComponent
{
    public void Write(ref Html h) => h.Text(make(ref h));
}

/// <summary>
/// The state of a stack as a tag: the base's <c>StateTag</c> (KIT-05, decision 397) with the page's words and icon. The base's tag takes a key without a number, so a tag with a count
/// ("restarted 3 times") writes the same markup itself (a badge with its icon) until the base's tag takes words with a number.
/// </summary>
public static class StackTags
{
    public static IComponent Of(StackTag tag)
    {
        var state = tag.Kind switch { "ok" => "ok", "warn" => "warn", "danger" => "blocked", _ => "hidden" };
        return tag.Count > 0 ? new CountedTag(state, tag) : new Base.Ui.StateTag(state) { TextKey = tag.TextKey, Icon = tag.Icon };
    }

    private sealed class CountedTag(string state, StackTag tag) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Span); h.Class("badge"u8); h.Class(state == "ok" ? "ok"u8 : state == "warn" ? "warn"u8 : state == "blocked" ? "danger"u8 : "tertiary"u8);
            Icon.Write(ref h, tag.Icon);
            h.T(tag.TextKey, "n", tag.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.Close(Tag.Span);
        }
    }
}

/// <summary>The newer version of an image the catalog knows: an arrow and the version, or "current" when there is none.</summary>
public sealed class UpdateHint(string? latest) : IComponent
{
    public void Write(ref Html h)
    {
        if (latest is null) { h.Open(Tag.Span); h.Class("rm"u8); h.T("table.current"); h.Close(Tag.Span); return; }
        h.Open(Tag.Span); h.Class("dk-up"u8); Icon.Write(ref h, "up"); h.Text(latest); h.Close(Tag.Span);
    }
}

/// <summary>
/// The buttons of a row (restart, and stop or start, and for a stopped container remove). Start is a small icon button that is a form of its own with the session's token (SEC-04) and posts <c>do=start</c> to <paramref name="action"/>, the address of the stack or the
/// container; restart and stop are links to the page of that address that asks first (<c>/confirm/restart</c>, <c>/confirm/stop</c>: decisions 52 and 53, one click and one question). Works without script. Written for a wide screen; a phone
/// reaches the actions through the page of the row.
/// </summary>
public sealed class RowActions(string action, bool running, bool removable = false) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("dk-acts"u8);
        new LinkButton(action + "/confirm/restart", "act.restart", ButtonKind.Quiet) { IconName = "refresh", IconOnly = true }.Write(ref h);
        if (running) new LinkButton(action + "/confirm/stop", "act.stop", ButtonKind.Quiet) { IconName = "power", IconOnly = true }.Write(ref h);
        else PostButton.Write(ref h, action, "act.start", ButtonKind.Quiet, "bolt", true, [("do", "start")]);
        // a stopped container of its own can be removed (slice 3a: its question names what is lost); a stack's row has no such button
        if (removable && !running) new LinkButton(action + "/confirm/remove", "act.remove", ButtonKind.Quiet) { IconName = "trash", IconOnly = true }.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>The bar over a list: a search (a form that asks, method get, so it works without script; <paramref name="keep"/> are the other words of the address that stay) and the chips. A STOPGAP (CODE-07).</summary>
public sealed class ListBar(string action, string? query, string searchKey, (string Name, string Value)[] keep, IComponent? chips) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("dk-bar"u8);
        h.Open(Tag.Form); h.Class("search"u8); h.Class("dk-search"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, action); h.Set(Attr.Role, "search");
        Icon.Write(ref h, Ic.Search);
        foreach (var (name, value) in keep) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, query ?? ""); h.AttrT(Attr.Placeholder, searchKey); h.AttrT(Attr.AriaLabel, searchKey); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Form);
        chips?.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>A moment as "2 days ago" (the person's language); a dash for none.</summary>
public sealed class AgoText(DateTimeOffset? at) : IComponent
{
    public void Write(ref Html h)
    {
        if (at is { } when) h.Ago(when); else h.Text("–");
    }
}

/// <summary>A column of a <see cref="DenseTable{T}"/>: its header text, whether it is a number (right), whether a phone leaves it out, and whether only a wide screen (1024 px and more) shows it.</summary>
public readonly record struct DenseCol(string HeaderKey, bool Num = false, bool PhoneHide = false, bool Wide = false);

/// <summary>One row of a <see cref="DenseTable{T}"/>: the link (none: the name stands plain) and name of its first cell, the other cells in the order of the columns, the actions cell, and what a phone shows instead of the cells (a tag at the right and a line of words under the name). A row whose first cell is a time says what it is on a phone in <c>PhoneTitle</c> (the history). <c>Tick</c> is the value of the row's tick box (the name it is chosen by); null leaves the cell empty (a row that no verb of the bar may act on).</summary>
public sealed record DenseRow(string? Href, IComponent Name, IComponent[] Cells, IComponent? Actions, IComponent? PhoneTag, IComponent? PhoneLine, IComponent? PhoneTitle = null, string? Tick = null);

/// <summary>
/// A dense table (no data-label on the cells: a phone shows only the two-line row, so they were weight on a long list): small rows, many columns, every second row tinted (no lines). Under 600 px a row is the kit's two-line row: the name with its tag, and one muted line. The first column is the name (a link); the columns that follow are
/// <paramref name="columns"/>; the last cell is the row's actions. <paramref name="rows"/> are made by <paramref name="make"/>. A STOPGAP (CODE-07).
/// </summary>
public sealed class DenseTable<T>(string labelKey, string nameHeaderKey, DenseCol[] columns, IReadOnlyList<T> rows, Func<T, DenseRow> make, bool actions = true, string? tickForm = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("table-wrap"u8);
        h.Open(Tag.Table); h.Class("table"u8); h.Class("dense"u8); h.Class("cards"u8); h.Class("tight"u8); h.Class("m2t"u8); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Thead); h.Open(Tag.Tr);
        if (tickForm is not null)
        {
            // the box that ticks every row is for script only: it is written hidden, and the script of the list shows it (a box that does nothing without script would only mislead)
            h.Open(Tag.Th); h.Class("c-sel"u8); h.Class("dk-x"u8); h.Set(Attr.Scope, "col");
            h.Open(Tag.Input); h.Class("dk-chk"u8); h.Set(Attr.Type, "checkbox"); h.Flag(Attr.Hidden); h.Set(DataAll, ""); h.AttrT(Attr.AriaLabel, "bulk.all");
            h.Close(Tag.Th);
        }
        h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.T(nameHeaderKey); h.Close(Tag.Th);
        foreach (var c in columns)
        {
            h.Open(Tag.Th); h.Set(Attr.Scope, "col"); Classes(ref h, c); h.T(c.HeaderKey); h.Close(Tag.Th);
        }
        if (actions) { h.Open(Tag.Th); h.Class("c-act"u8); h.Open(Tag.Span); h.Class("sr-only"u8); h.T("table.actions"); h.Close(Tag.Span); h.Close(Tag.Th); }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        foreach (var item in rows)
        {
            var row = make(item);
            h.Open(Tag.Tr);
            if (tickForm is not null)
            {
                h.Open(Tag.Td); h.Class("c-sel"u8); h.Class("dk-x"u8);
                if (row.Tick is not null) { h.Open(Tag.Input); h.Class("dk-chk"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "t"); h.Set(Attr.Value, row.Tick); h.Set(Attr.FormId, tickForm); h.AttrT(Attr.AriaLabel, "bulk.select"); }
                h.Close(Tag.Td);
            }
            h.Open(Tag.Td); h.Class("c-name"u8);
            if (row.Href is not null) { h.Open(Tag.A); h.Set(Attr.Href, row.Href); }
            if (row.PhoneTitle is not null) { h.Open(Tag.Span); h.Class("m-orig"u8); row.Name.Write(ref h); h.Close(Tag.Span); }
            else { h.Open(Tag.B); row.Name.Write(ref h); h.Close(Tag.B); }
            if (row.Href is not null) h.Close(Tag.A);
            if (row.PhoneTag is not null || row.PhoneLine is not null || row.PhoneTitle is not null)
            {
                h.Open(Tag.Span); h.Class("m2"u8);
                if (row.PhoneTitle is not null) { h.Open(Tag.B); h.Class("m2-t"u8); row.PhoneTitle.Write(ref h); h.Close(Tag.B); }
                if (row.PhoneTag is not null) { h.Open(Tag.Span); h.Class("m2-b"u8); row.PhoneTag.Write(ref h); h.Close(Tag.Span); }
                if (row.PhoneLine is not null) { h.Open(Tag.Span); h.Class("m2-x"u8); row.PhoneLine.Write(ref h); h.Close(Tag.Span); }
                h.Close(Tag.Span);
            }
            h.Close(Tag.Td);
            for (var i = 0; i < columns.Length; i++)
            {
                h.Open(Tag.Td); Classes(ref h, columns[i]);
                if (i < row.Cells.Length) row.Cells[i].Write(ref h);
                h.Close(Tag.Td);
            }
            if (actions) { h.Open(Tag.Td); h.Class("c-act"u8); row.Actions?.Write(ref h); h.Close(Tag.Td); }
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody); h.Close(Tag.Table); h.Close(Tag.Div);
    }

    private static readonly Attr DataAll = Attr.Data("all");

    private static void Classes(ref Html h, DenseCol c)
    {
        if (c.Num) h.Class("num"u8);
        if (c.PhoneHide) h.Class("m-hide"u8);
        if (c.Wide) h.Class("dk-x"u8);
    }
}

/// <summary>The strip of the machine's numbers over the dashboard: label over value, in a row on a wide screen and two by two on a phone (the cells marked for a wide screen only are left out there). A number the app does not know is left out.</summary>
public sealed class StatusStrip(StripView v) : IComponent
{
    private delegate void Put(ref Html h);

    private static void Cell(ref Html h, string labelKey, bool phone, string? tone, Put value)
    {
        h.Open(Tag.Div); if (!phone) h.Class("dk-d"u8);
        h.Open(Tag.Span); h.Class("k"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.B); h.Class("v"u8); if (tone is not null) h.Class(tone);
        value(ref h);
        h.Close(Tag.B); h.Close(Tag.Div);
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("dk-strip"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "strip.label");
        if (v.Machine is { } name) Cell(ref h, "strip.machine", false, null, (ref Html w) => w.Text(name));
        if (v.DockerVersion is { } docker) Cell(ref h, "strip.docker", false, null, (ref Html w) => w.Text(docker));
        if (v.CpuPercent is { } cpu) Cell(ref h, "strip.cpu", true, null, (ref Html w) => w.Text(Fmt.Percent(ref w, cpu)));
        if (v.MemUsed is { } used && v.MemTotal is { } total) Cell(ref h, "strip.ram", true, null, (ref Html w) => w.Text(Fmt.InGb(ref w, used) + " / " + Fmt.Bytes(ref w, total)));
        if (v.DiskUsed is { } diskUsed && v.DiskTotal is { } diskTotal) Cell(ref h, "strip.disk", true, null, (ref Html w) => w.Text(Fmt.InGb(ref w, diskUsed) + " / " + Fmt.Bytes(ref w, diskTotal)));
        Cell(ref h, "strip.containers", true, v.Unhealthy > 0 ? "d" : null, (ref Html w) =>
        {
            w.Text(v.Running.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + v.Total.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (v.Unhealthy > 0) { w.Text(" "); w.Open(Tag.Span); w.Class("u"u8); w.T("strip.unhealthy", "n", v.Unhealthy.ToString(System.Globalization.CultureInfo.InvariantCulture)); w.Close(Tag.Span); }
        });
        if (v.Images is { } images && v.ImageBytes is { } imageBytes) Cell(ref h, "strip.images", false, null, (ref Html w) => w.Text(images.ToString(System.Globalization.CultureInfo.InvariantCulture) + " · " + Fmt.Bytes(ref w, imageBytes)));
        if (v.Volumes is { } volumes && v.VolumeBytes is { } volumeBytes) Cell(ref h, "strip.volumes", false, null, (ref Html w) => w.Text(volumes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " · " + Fmt.Bytes(ref w, volumeBytes)));
        h.Close(Tag.Div);
    }
}

/// <summary>How a <see cref="LoadPanel"/> says its numbers.</summary>
public enum LoadUnit { Percent, Size, Rate }

/// <summary>
/// One panel of the machine's last 24 hours: the title, the latest value, thin bars (one per half hour, their height a class <c>s0</c> to <c>s20</c> because a page may not write a style) and the lowest, the average and the highest of the day.
/// The history lives in memory and starts again when the app does, so the panel says "since the start" when it has less than a day. A STOPGAP (CODE-07).
/// </summary>
public sealed class LoadPanel(string titleKey, LoadUnit unit, SeriesView? series) : IComponent
{
    private string Say(ref Html h, double v) => unit switch { LoadUnit.Percent => Fmt.Percent(ref h, v), LoadUnit.Size => Fmt.Bytes(ref h, v), _ => Fmt.Rate(ref h, v) };

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("panel"u8); h.Class("dk-chart"u8);
        h.Open(Tag.Div); h.Class("big"u8);
        h.Open(Tag.B); h.T(titleKey); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("now"u8); if (series is not null) h.Text(Say(ref h, series.Last)); h.Close(Tag.Span);
        h.Close(Tag.Div);
        // no plot for fewer than two values (UI-29): the short sentence stands instead of an empty line
        if (series is null || series.Bars.Count(v => v >= 0) < 2)
        {
            h.Open(Tag.Div); h.Class("dk-mm"u8); h.Open(Tag.Span); h.T("load.no_history"); h.Close(Tag.Span); h.Close(Tag.Div);
            h.Close(Tag.Section);
            return;
        }
        h.Open(Tag.Div); h.Class("dk-sp"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, titleKey);
        // the scale is the highest value of the day, or a tenth of the machine's own scale for per cent, so a quiet machine does not look busy
        var top = Math.Max(series.Max, unit == LoadUnit.Percent ? 10 : 1);
        for (var i = 0; i < LoadHistory.BarCount; i++)
        {
            var v = series.Bars[i];
            h.Open(Tag.I); h.Class("s" + (v < 0 ? 0 : (int)Math.Clamp(Math.Round(v / top * 20), 1, 20))); h.Close(Tag.I);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("dk-mm"u8);
        h.Open(Tag.Span); h.T("load.min"); h.Text(" "); h.Open(Tag.B); h.Text(Say(ref h, series.Min)); h.Close(Tag.B); h.Close(Tag.Span);
        h.Open(Tag.Span); h.T("load.avg"); h.Text(" "); h.Open(Tag.B); h.Text(Say(ref h, series.Avg)); h.Close(Tag.B); h.Close(Tag.Span);
        h.Open(Tag.Span); h.T("load.max"); h.Text(" "); h.Open(Tag.B); h.Text(Say(ref h, series.Max)); h.Close(Tag.B); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("dk-mm"u8); h.Open(Tag.Span); h.T("load.day_ago"); h.Close(Tag.Span); h.Open(Tag.Span); h.T("load.now"); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>
/// The list of what needs a look: for each container that is not in order an icon, its name, why and in which stack, and a link to look at it; then (slice 7) what Docker told that nobody has marked as seen (a crash, an out-of-memory kill, a failing
/// health check, a restart loop, with how often) and the failed updates that the window holds back. A person who may write marks an event as seen with one button (a form, no script). Nothing to look at is a quiet line with a tick.
/// </summary>
public sealed class LookList(IReadOnlyList<LookItem> items, NeedList needs, bool canWrite) : IComponent
{
    private static string Reason(LookReason r) => r switch
    {
        LookReason.Unhealthy => "look.unhealthy", LookReason.Crashed => "look.crashed", LookReason.OutOfMemory => "look.oom", LookReason.Restarting => "look.restarting", LookReason.Paused => "look.paused", _ => "look.other",
    };

    private static string EventIcon(EventKind k) => k switch { EventKind.Oom => "memory", EventKind.RestartLoop => "refresh", _ => "alert" };

    private static void Where(ref Html h, string? stack)
    {
        h.Text(" · ");
        if (stack is null || stack == StackMath.Apps) h.T("stack.apps"); else h.Text(stack);
    }

    public void Write(ref Html h)
    {
        var count = items.Count + needs.Count;
        h.Open(Tag.Section); h.Class("panel"u8); h.Class("ov-need"u8);
        h.Open(Tag.Div); h.Class("dk-dpanel-h"u8); h.Open(Tag.Span); h.T("look.title"); if (count > 0) { h.Text(" ("); h.Number(count); h.Text(")"); } h.Close(Tag.Span); h.Close(Tag.Div);
        if (count == 0)
        {
            h.Open(Tag.P); h.Class("quiet"u8); Icon.Write(ref h, "check-circle"); h.T("look.none"); h.Close(Tag.P);
            h.Close(Tag.Section);
            return;
        }
        h.Open(Tag.Ul); h.Class("mini-list"u8); h.Class("ml-need"u8);
        foreach (var item in items.Take(12))
        {
            var danger = item.Reason is LookReason.Unhealthy or LookReason.Crashed;
            h.Open(Tag.Li); h.Class(danger ? "d" : "w");
            Icon.Write(ref h, item.Reason switch { LookReason.OutOfMemory => "memory", LookReason.Restarting => "refresh", LookReason.Paused => "pause", _ => "alert" });
            h.Open(Tag.Div); h.Class("t"u8);
            h.Open(Tag.A); h.SetUrl(Attr.Href, "/containers/", item.Container.Name); h.Text(item.Container.Name); h.Close(Tag.A);
            h.Open(Tag.Span); h.T(Reason(item.Reason)); Where(ref h, item.Stack); h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Open(Tag.A); h.Class("rm"u8); h.SetUrl(Attr.Href, "/containers/", item.Container.Name); h.T("look.see"); h.Close(Tag.A);
            h.Close(Tag.Li);
        }
        foreach (var e in needs.Events.Take(Math.Max(0, 12 - items.Count)))
        {
            h.Open(Tag.Li); h.Class(EventRules.Severity(e.Kind) == "danger" ? "d" : "w");
            Icon.Write(ref h, EventIcon(e.Kind));
            h.Open(Tag.Div); h.Class("t"u8);
            h.Open(Tag.A); h.SetUrl(Attr.Href, "/containers/", e.Container); h.Text(e.Container); h.Close(Tag.A);
            h.Open(Tag.Span); h.T("look.ev." + EventRules.Word(e.Kind)); Where(ref h, e.Stack);
            if (e.Times > 1) { h.Text(" · ×"); h.Number(e.Times); }
            h.Text(" · "); h.Ago(e.At); h.Close(Tag.Span);
            h.Close(Tag.Div);
            if (canWrite) PostButton.Write(ref h, "/events/" + e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/seen", "look.seen", ButtonKind.Quiet, "check");
            else { h.Open(Tag.A); h.Class("rm"u8); h.SetUrl(Attr.Href, "/containers/", e.Container); h.T("look.see"); h.Close(Tag.A); }
            h.Close(Tag.Li);
        }
        foreach (var u in needs.Updates.Take(Math.Max(0, 12 - items.Count - needs.Events.Count)))
        {
            h.Open(Tag.Li); h.Class("w"u8);
            Icon.Write(ref h, "upload");
            h.Open(Tag.Div); h.Class("t"u8);
            h.Open(Tag.A); h.SetUrl(Attr.Href, "/stacks/", u.Stack); h.Text(u.Stack); h.Close(Tag.A);
            h.Open(Tag.Span); h.T("look.update_failed"); h.Text(" · "); h.T("history.result." + (HistoryRules.Failures.Contains(u.Result) ? u.Result : "failed")); h.Text(" · "); h.Ago(u.At); h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Open(Tag.A); h.Class("rm"u8); h.Set(Attr.Href, "/updates"); h.T("look.see"); h.Close(Tag.A);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }
}

/// <summary>
/// The bar of the rows that are ticked (slice 3b, decision 70), over a list whose rows have a tick box: it shows on a wide screen once a box is ticked (a rule of <c>Assets/app.css</c> asks the page which boxes are ticked, so it needs no script) with the count and one
/// button for each verb. The boxes and the buttons belong to a form that only asks (method get): it takes the ticked names to the page <c>/bulk/&lt;kind&gt;</c> that lists every target and what happens before anything is done. A STOPGAP (CODE-07).
/// </summary>
public sealed class BulkBar(string kind, params (string Verb, string TextKey, string Icon)[] verbs) : IComponent
{
    public static string FormId(string kind) => "bulk-" + kind;

    /// <summary>The bar of a list: the verbs of its kind (<see cref="DockerApp.Batches.BulkRules.Verbs"/>) with their words and icons.</summary>
    public static BulkBar For(string kind) => kind switch
    {
        "images" => new BulkBar(kind, ("remove", "act.remove", "trash"), ("pull", "act.pull", "download")),
        "volumes" => new BulkBar(kind, ("copy", "act.copy", "copy")),
        "updates" => new BulkBar(kind, ("update", "upd.now", "upload")),
        _ => new BulkBar(kind, ("restart", "act.restart", "refresh"), ("stop", "act.stop", "power"), ("start", "act.start", "bolt")),
    };

    public void Write(ref Html h)
    {
        h.Use("p/Ticks.js");
        new Form(kind == "updates" ? "/updates/run" : "/bulk/" + kind) { Id = FormId(kind), Get = true, Layout = "" }.Write(ref h);
        h.Open(Tag.Div); h.Class("dk-sel"u8); h.Set(Attr.Role, "toolbar"); h.AttrT(Attr.AriaLabel, "bulk.label");
        h.Open(Tag.Span); h.Class("dk-sel-n"u8); h.Open(Tag.B); h.Close(Tag.B); h.Text(" "); h.T("bulk.selected"); h.Close(Tag.Span);
        foreach (var (verb, key, icon) in verbs)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, FormId(kind)); h.Set(Attr.NameOf, "do"); h.Set(Attr.Value, verb);
            Icon.Write(ref h, icon); h.T(key);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>The buttons of an image's row (slice 3b): fetch it again (a small form of its own, only for an image that has a tag) and remove it (a link to the question). Written for a wide screen, like <see cref="RowActions"/>.</summary>
public sealed class ImageActions(string hex, bool tagged) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("dk-acts"u8);
        if (tagged) PostButton.Write(ref h, "/images/" + hex + "/confirm/pull", "act.pull", ButtonKind.Quiet, "download", true);
        new LinkButton("/images/" + hex + "/confirm/remove", "act.remove", ButtonKind.Quiet) { IconName = "trash", IconOnly = true }.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>The buttons of a volume's row (slice 3b): make a copy (always) and delete it (only while no container uses it and it is not protected). Both lead to their question.</summary>
public sealed class VolumeActions(string name, bool deletable) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("dk-acts"u8);
        new LinkButton("/volumes/" + name + "/confirm/copy", "act.copy", ButtonKind.Quiet) { IconName = "copy", IconOnly = true }.Write(ref h);
        if (deletable) new LinkButton("/volumes/" + name + "/confirm/delete", "act.delete", ButtonKind.Quiet) { IconName = "trash", IconOnly = true }.Write(ref h);
        h.Close(Tag.Span);
    }
}
