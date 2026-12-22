using System.Globalization;
using Base.Service;
using Base.Ui;
using DockerApp.Events;
using DockerApp.Machine;

namespace DockerApp.Pages;

/// <summary>
/// The widget "Docker" (SHELL-04, decision 207), a part at <c>/widgets/status</c> that the desk frames at the tile's size. 1x1: how many stacks run of how many, and a tag for those that do not. 2x1: stacks, updates waiting and the disk, and the
/// names of up to three that do not run. 2x2: stacks, updates and the disk (a meter while nothing is down), up to three of the stacks that do not run with their state, and the last good backup. Kit parts only. A link opens the app in a tab of its own: the tile is
/// a frame, and a page must not load inside it.
/// </summary>
[Part(Address, "docker.read")]
public sealed class StatusWidget(ReadWidget read) : Widget
{
    public const string Address = "/widgets/status";

    /// <summary>How many stacks that do not run are named.</summary>
    public const int Named = 3;

    private WidgetData _data = new(false, 0, 0, [], null, null, null);
    private bool _backup;

    protected override async ValueTask LoadData(PageContext c)
    {
        var r = await c.Run(read, new None());
        if (!r.Ok) { c.Fail(r.Error!); return; }
        _data = r.Value;
        _backup = c.Allows(Base.Accounts.BasePermissions.Settings);
    }

    protected override IComponent Content(string size) => new Tile(_data, size, _backup);

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string StackPath(string name) => "/stacks/" + Uri.EscapeDataString(name);

    /// <summary>A link of the tile: it opens in a tab of its own.</summary>
    private sealed class Open(string href, IComponent inner) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.A); h.Set(Attr.Href, href); h.NewTab(); inner.Write(ref h); h.Close(Tag.A);
        }
    }

    private sealed class Tile(WidgetData data, string size, bool backup) : IComponent
    {
        public void Write(ref Html h)
        {
            if (!data.Read || data.Total == 0)
            {
                new WidgetNumber(new Text("–"), new Open("/stacks", new T(data.Read ? "widget.no_stacks" : "widget.not_read"))).Write(ref h);
                return;
            }
            if (size == WidgetSize.Small)
            {
                new WidgetNumber(new Text(N(data.Running) + "/" + N(data.Total)), new Open("/stacks", new T("widget.stacks"))).Write(ref h);
                Summary(ref h);
                return;
            }
            var updates = data.Updates is { } u ? N(u) : "–";
            var stacks = new NumberBox(Ic.List, N(data.Running) + "/" + N(data.Total), "widget.stacks");
            var waiting = new NumberBox("upload", updates, "widget.updates");
            if (size == WidgetSize.Wide)
            {
                new NumberStrip("widget.numbers", stacks, waiting, new NumberBox("disk", data.DiskPercent is { } p ? N(p) + " %" : "–", "widget.disk")).Write(ref h);
                Names(ref h);
                return;
            }
            // 2x2: with stacks down their rows take the room, so the disk is a number; else it is the meter
            var disk = new NumberBox("disk", data.DiskPercent is { } share ? N(share) + " %" : "–", "widget.disk");
            if (data.Down.Count == 0)
            {
                new NumberStrip("widget.numbers", stacks, waiting).Write(ref h);
                if (data.DiskPercent is { } used)
                    new Meter(used, 100) { LabelKey = "widget.disk", Tone = used > EventRules.DiskWarnPercent ? "danger" : used >= EventRules.DiskRearmPercent ? "warn" : "ok" }.Write(ref h);
                Summary(ref h);
            }
            else
            {
                new NumberStrip("widget.numbers", stacks, waiting, disk).Write(ref h);
                new RowList(data.Down.Take(Named).Select(d => (IComponent)new ListRow(null, new Open(StackPath(d.Name), new Text(d.Name)), null, StackTags.Of(d.Tag)))) { Variant = ListVariant.Dense }.Write(ref h);
            }
            // one line for what is left over, so the tile keeps its height
            var more = data.Down.Count - Named;
            var last = data.LastBackup;
            new Muted(new Markup((ref Html w) =>
            {
                if (more > 0) { w.Plural("widget.more", more); w.Text(" · "); }
                var line = new Markup((ref Html l) =>
                {
                    if (last is { } at) { l.T("widget.backup"); l.Text(" "); l.Ago(at); } else l.T("widget.backup_none");
                });
                (backup ? new Open("/backup", line) : (IComponent)line).Write(ref w);
            })).Write(ref h);
        }

        /// <summary>All run, or how many do not: a tag with an icon and words.</summary>
        private void Summary(ref Html h)
        {
            h.Open(Tag.Div);                       // the tile is a column: the tag keeps its own width
            var n = data.Down.Count;
            if (n == 0) StateTag.Write(ref h, "ok", "widget.all_run", even: false);
            else
            {
                h.Open(Tag.A); h.Set(Attr.Href, "/stacks"); h.NewTab();
                Badge.Of(new Markup((ref Html w) => w.Plural("widget.down", n)), BadgeKind.Gone).Write(ref h);
                h.Close(Tag.A);
            }
            h.Close(Tag.Div);
        }

        /// <summary>The names that do not run, in one line.</summary>
        private void Names(ref Html h)
        {
            if (data.Down.Count == 0) { Summary(ref h); return; }
            var down = data.Down;
            new Muted(new Markup((ref Html w) =>
            {
                w.T("widget.not_running"); w.Text(" ");
                for (var i = 0; i < down.Count && i < Named; i++)
                {
                    if (i > 0) w.Text(", ");
                    new Open(StackPath(down[i].Name), new Text(down[i].Name)).Write(ref w);
                }
                if (down.Count > Named) { w.Text(" · "); w.Plural("widget.more", down.Count - Named); }
            })).Write(ref h);
        }
    }
}
