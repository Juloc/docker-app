using System.Globalization;
using Base.Service;
using Base.Ui;
using DockerApp.Events;
using DockerApp.Machine;

namespace DockerApp.Pages;

/// <summary>
/// The widget "Docker" (SHELL-04, decision 207), a part at <c>/widgets/status</c> that the desk frames at the tile's size. The number is how many stacks run of those that should (stopped ones are not counted and are no warning).
/// 1x1: the number and a tag, the whole tile leads to the stacks. 2x1: stacks, updates waiting and the disk, and the names of up to three that are not in order. 2x2: stacks, updates and the disk (a meter while all is well), up to three of
/// the stacks that are not in order with their state, how many are stopped and the last good backup. Base parts and classes only. A link opens the app in a tab of its own: the tile is a frame, and a page must not load inside it.
/// </summary>
[Part(Address, "docker.read")]
public sealed class StatusWidget(ReadWidget read) : Widget
{
    public const string Address = "/widgets/status";

    /// <summary>How many stacks that are not in order are named.</summary>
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

    /// <summary>Links of the tile, as the base's list of links writes them (no underline): each opens in a tab of its own.</summary>
    private static WorkspaceLinks Links(params (string Href, IComponent Label)[] links) => new([.. links.Select(l => new WorkspaceLink(l.Href, l.Label, NewTab: true))]);

    private sealed class Tile(WidgetData data, string size, bool backup) : IComponent
    {
        public void Write(ref Html h)
        {
            var active = data.Running + data.Down.Count;
            if (!data.Read || active + data.Off == 0)
            {
                Links(("/stacks", new WidgetNumber(new Text("–"), new T(data.Read ? "widget.no_stacks" : "widget.not_read")))).Write(ref h);
                return;
            }
            var ratio = N(data.Running) + "/" + N(active);
            var well = data.Down.Count == 0 && data.Running > 0;
            if (size == WidgetSize.Small)
            {
                // number and tag are one link; when all is well the tag says it, so the words under the number are left out
                Links(("/stacks", new Markup((ref Html w) =>
                {
                    new WidgetNumber(new Text(ratio), well ? new Text("") : new T("widget.stacks")).Write(ref w);
                    Summary(ref w);
                }))).Write(ref h);
                return;
            }
            var updates = data.Updates is { } u ? N(u) : "–";
            var stacks = new NumberBox(Ic.List, ratio, "widget.stacks");
            var waiting = new NumberBox("upload", updates, "widget.updates");
            var disk = new NumberBox("disk", data.DiskPercent is { } share ? N(share) + " %" : "–", "widget.disk");
            if (size == WidgetSize.Wide)
            {
                new NumberStrip("widget.numbers", stacks, waiting, disk).Write(ref h);
                if (data.Down.Count == 0) Summary(ref h); else Names(ref h);
                return;
            }
            // 2x2: with stacks down their rows take the room, so the disk is a number; else it is the meter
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
                foreach (var d in data.Down.Take(Named))
                    new El(Tag.Div, Links((StackPath(d.Name), new Text(d.Name))), StackTags.Of(d.Tag)).Class("line between").Write(ref h);
            }
            // one line of quiet words for the rest: how many more, how many are stopped, the last backup
            var more = data.Down.Count - Named;
            var off = data.Off;
            var last = data.LastBackup;
            var line = new Markup((ref Html w) =>
            {
                if (more > 0) { w.Plural("widget.more", more); w.Text(" · "); }
                if (off > 0) { w.Plural("widget.off", off); w.Text(" · "); }
            });
            var saved = new Markup((ref Html w) =>
            {
                if (last is { } at) { w.T("widget.backup"); w.Text(" "); w.Ago(at); } else w.T("widget.backup_none");
            });
            new El(Tag.Div, new Muted(line) { Inline = true }, backup ? Links(("/backup", saved)) : new Muted(saved) { Inline = true }).Class("line").Write(ref h);
        }

        /// <summary>All that should run do, or how many do not: a tag with an icon and words. Nothing runs and nothing is wrong: no tag.</summary>
        private void Summary(ref Html h)
        {
            var n = data.Down.Count;
            if (n == 0 && data.Running == 0) return;
            h.Open(Tag.Div);                       // the tile is a column: the tag keeps its own width
            if (n == 0) StateTag.Write(ref h, "ok", "widget.all_run", even: false);
            else Badge.Of(new Markup((ref Html w) => w.Plural("widget.down", n)), BadgeKind.Gone).Write(ref h);
            h.Close(Tag.Div);
        }

        /// <summary>The names that are not in order, in one line.</summary>
        private void Names(ref Html h)
        {
            var down = data.Down;
            var more = down.Count - Named;
            new El(Tag.Div, new Muted("widget.not_running") { Inline = true },
                Links([.. down.Take(Named).Select(d => (StackPath(d.Name), (IComponent)new Text(d.Name)))]),
                new Muted(new Markup((ref Html w) => { if (more > 0) w.Plural("widget.more", more); })) { Inline = true }).Class("line").Write(ref h);
        }
    }
}
