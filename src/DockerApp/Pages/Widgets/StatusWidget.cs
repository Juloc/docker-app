using System.Globalization;
using System.Net;
using System.Text;
using Base.Service;
using Base.Ui;
using DockerApp.Events;
using DockerApp.Machine;

namespace DockerApp.Pages;

/// <summary>
/// The widget "Docker" (SHELL-04, decision 211), a part at <c>/widgets/status</c> that the desk frames at the tile's size. Every number is a tile with its icon plate, and every size fills its height.
/// 1x1: how many stacks run of those that should (stopped ones are not counted and are no warning) and a tag. 2x1: stacks, disk and last backup with a tag line. 2x2: stacks, updates, processor and memory with the graph of the last ten
/// minutes, disk and backup; with stacks down the first row is one wide red tile with their names and state tags. A larger free size (<c>?size=WxH</c>) lays the same tiles out in more columns, one field wide in one column.
/// Base parts and layout helpers only. A link (the base's list of links: a tab of its own, because a page must not load inside the tile) is a tag or a name; a number tile of the base cannot open a new tab.
/// </summary>
[Part(Address, "docker.read")]
public sealed class StatusWidget(ReadWidget read, TextCatalog texts, TimeProvider time) : Widget
{
    public const string Address = "/widgets/status";

    /// <summary>How many stacks that are not in order are named.</summary>
    public const int Named = 2;

    private WidgetData _data = new(false, 0, 0, [], null, [], WidgetLoad.None, null);
    private int _wide, _high;
    private string? _language;

    protected override async ValueTask LoadData(PageContext c)
    {
        var r = await c.Run(read, new None());
        if (!r.Ok) { c.Fail(r.Error!); return; }
        _data = r.Value;
        _language = c.Caller?.Language;
        (_wide, _high) = Fields(c.Query("size"), Size);
    }

    /// <summary>The fields of a free size (<c>4x2</c>, each 1 to 12); anything else is the size the base settled on.</summary>
    public static (int Wide, int High) Fields(string? asked, string size)
    {
        var parts = (asked ?? "").Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var w) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var h) && w is >= 1 and <= 12 && h is >= 1 and <= 12) return (w, h);
        return (size[0] - '0', size[2] - '0');
    }

    protected override IComponent Content(string size) => new Tile(_data, _wide, _high, Say, time.GetUtcNow());

    private string Say(string key, params (string Name, string Value)[] values)
    {
        var set = texts.For(_language);
        var text = set.TryGet(key, out var bytes) ? WebUtility.HtmlDecode(Encoding.UTF8.GetString(bytes)) : key;
        foreach (var (name, value) in values) text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return text;
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static WorkspaceLinks Links(string href, IComponent label) => new([new WorkspaceLink(href, label, NewTab: true)]);

    private sealed class Tile(WidgetData data, int wide, int high, Func<string, (string, string)[], string> say, DateTimeOffset now) : IComponent
    {
        private string Say(string key, params (string, string)[] values) => say(key, values);

        private int Active => data.Running + data.Down.Count;

        private string Ratio => data.Read && Active + data.Off > 0 ? N(data.Running) + "/" + N(Active) : "–";

        /// <summary>The state of the stacks as a tag that leads to them.</summary>
        private IComponent StacksTag() => Links("/stacks",
            !data.Read ? new StateTag("waiting") { TextKey = "widget.not_read" }
            : Active + data.Off == 0 ? new StateTag("hidden") { TextKey = "widget.no_stacks" }
            : data.Down.Count > 0 ? Badge.Of(new Markup((ref Html w) => w.Plural("widget.problems", data.Down.Count)), BadgeKind.Gone)
            : new StateTag("ok") { TextKey = "widget.all_run" });

        private string StacksTone => data.Down.Count > 0 ? "d" : data.Running > 0 ? "c" : "";

        private bool BackupGood => data.LastBackup is { } at && now - at < TimeSpan.FromHours(36);

        private IComponent BackupTag() => Links("/backup", BackupGood ? new StateTag("ok") { TextKey = "widget.good" }
            : new StateTag("warn") { TextKey = data.LastBackup is null ? "widget.missing" : "widget.old" });

        /// <summary>How long ago the last good backup was, short: hours up to two days, then days.</summary>
        private string Age
        {
            get
            {
                if (data.LastBackup is not { } at) return "–";
                var hours = Math.Max(0, (int)(now - at).TotalHours);
                return hours < 48 ? Say("widget.hours", ("n", N(hours))) : Say("widget.days", ("n", N(hours / 24)));
            }
        }

        private static string Percent(int? p) => p is { } v ? N(v) + " %" : "–";

        public void Write(ref Html h)
        {
            if (wide == 1 && high == 1) { Small(ref h); return; }
            if (high == 1) { Row(ref h); return; }
            var free = data.Load.Disk is not null ? Fmt.Bytes(ref h, data.Load.DiskFree) : "–";
            var stacks = new NumberBox(Ic.List, Ratio, "widget.stacks_short") { ShowIcon = true, Sub = data.Off > 0 ? Say("widget.off." + (data.Off == 1 ? "one" : "other"), ("n", N(data.Off))) : Say("widget.none_off") };
            var updates = new NumberBox("upload", data.Updates is { } u ? N(u) : "–", "widget.updates")
            {
                ShowIcon = true,
                Sub = data.Updates is null ? Say("widget.not_checked") : data.Waiting.Count == 0 ? Say("widget.current") : string.Join(", ", data.Waiting.Take(2)),
            };
            var cpu = new NumberBox("cpu", Percent(data.Load.Cpu), "widget.cpu") { ShowIcon = true, Spark = data.Load.CpuLine, SparkLabel = Say("widget.cpu_line") };
            var mem = new NumberBox("memory", Percent(data.Load.Mem), "widget.memory") { ShowIcon = true, Spark = data.Load.MemLine, SparkLabel = Say("widget.memory_line") };
            var quiet = data.Down.Count > 0 || wide == 2;           // two columns: the height goes to the graphs, the red tile needs it too
            var disk = new NumberBox("disk", Percent(data.Load.Disk), "widget.disk") { ShowIcon = true, Sub = quiet ? null : Say("widget.free", ("free", free)) };
            var backup = new NumberBox(Ic.Clock, Age, "widget.backup") { ShowIcon = true, Sub = quiet ? null : Say(BackupGood ? "widget.good" : data.LastBackup is null ? "widget.missing" : "widget.old") };

            if (wide == 1)
            {
                NumberBox[] all = [stacks, disk, backup, cpu, mem, updates];
                Column(ref h, [.. all.Take(high >= 3 ? 6 : 3).Select(b => (IComponent)new NumberStrip("widget.numbers", b))]);
                return;
            }
            // one strip holds two columns; a second strip would add the strip's own margin and the tile would not hold them
            if (wide == 2) Column(ref h, [data.Down.Count > 0 ? Problems() : Strip(stacks, updates, cpu, mem, disk, backup), .. data.Down.Count > 0 ? new IComponent[] { Strip(cpu, mem, disk, backup) } : []]);
            else if (data.Down.Count > 0) Column(ref h, [Problems(), Strip(cpu, mem), Strip(disk, backup)]);
            else Column(ref h, [Strip(stacks, updates, disk, backup), Strip(cpu, mem), Waiting()]);
        }

        /// <summary>The room a wide tile has left when all is well: the first stacks with an update, else that all run.</summary>
        private IComponent Waiting() => data.Waiting.Count == 0
            ? new El(Tag.Div, StacksTag()).Class("line")
            : new El(Tag.Div, [.. data.Waiting.Take(2).Select(n => (IComponent)new El(Tag.Div, Links("/updates", new Text(n)), Badge.Of(new T("widget.update"), BadgeKind.Info)).Class("line between"))]).Class("stack s");

        /// <summary>Number tiles: a strip whose columns close up to its boxes, so it has no hole.</summary>
        private static NumberStrip Strip(params NumberBox[] boxes) => new("widget.numbers", boxes) { Many = true };

        /// <summary>The parts over the whole height of the tile.</summary>
        private static void Column(ref Html h, IComponent[] parts) => new El(Tag.Div, parts).Class("stack s between grow").Write(ref h);

        private void Small(ref Html h) => Column(ref h,
        [
            new El(Tag.Div, new Lead(Ic.List, StacksTone), new WidgetNumber(new Text(Ratio), new T("widget.stacks"))).Class("line"),
            StacksTag(),
        ]);

        /// <summary>One field high: three tiles side by side (icon plate, number, name) and their state under them.</summary>
        private void Row(ref Html h)
        {
            var free = data.Load.Disk is not null ? Fmt.Bytes(ref h, data.Load.DiskFree) : "–";
            var boxes = new NumberStrip("widget.numbers",
                new NumberBox(Ic.List, Ratio, "widget.stacks_short") { Badge = new Lead(Ic.List, StacksTone) },
                new NumberBox("disk", Percent(data.Load.Disk), "widget.disk") { Badge = new Lead("disk", "f") },
                new NumberBox(Ic.Clock, Age, "widget.backup") { Badge = new Lead(Ic.Clock, BackupGood ? "c" : "d") });
            Column(ref h, [boxes, new El(Tag.Div, StacksTag(), new Muted(new Text(Say("widget.free", ("free", free)))) { Inline = true }, BackupTag()).Class("line between")]);
        }

        /// <summary>The wide red tile: how many stacks have a problem, and the first of them by name with their state.</summary>
        private RowList Problems()
        {
            var lines = data.Down.Take(Named).Select(d => (IComponent)new El(Tag.Div,
                Links("/stacks/" + Uri.EscapeDataString(d.Name), new Text(d.Name)), StackTags.Of(d.Tag)).Class("line between")).ToList();
            var more = data.Down.Count - Named;
            var title = new Markup((ref Html w) =>
            {
                w.Plural("widget.problems", data.Down.Count);
                w.Text(" · " + Ratio + " ");
                w.T("widget.run");
                if (more > 0) { w.Text(" · "); w.Plural("widget.more", more); }
            });
            return new RowList(new ListRow(new Lead(Ic.Alert, "d"), title, null) { Danger = true, Extra = lines });
        }
    }
}
