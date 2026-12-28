using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The images as the approved draft has them: image, origin (own: built on this machine, so it has no digest of a registry; else pulled), state, size, the stacks that use it, date and source. A row folds open to its facts
/// (<see cref="ListPanels.Image"/>); the keys pull it again and remove it. Ticks remove or pull several at once.
/// </summary>
public static class ImagesTable
{
    public static bool Own(ImageLine l) => l.Image.Fingerprints.Count == 0;

    public static IReadOnlyList<string> Stacks(ImageLine l) => [.. l.UsedBy.Select(u => u.Stack).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>Where a pulled image comes from: the registry of its name (<c>docker.io</c> when the name has none).</summary>
    public static string? Registry(ImageLine l)
    {
        if (Own(l)) return null;
        var reference = l.Image.Tags.Count > 0 ? l.Image.Tags[0] : l.Image.Fingerprints[0];
        var slash = reference.IndexOf('/');
        if (slash < 0) return "docker.io";
        var first = reference[..slash];
        return first.Contains('.') || first.Contains(':') || first == "localhost" ? first : "docker.io";
    }

    private static string Path(ImageLine l) => ListPanels.ImagePath(Explorer.Hex(l.Image.Id));

    private static Guid Id(ImageLine l) => RowIds.Of(Path(l));

    private static string Name(ImageLine l) => l.Dangling ? "~" : l.Image.Tags[0];

    public static readonly IReadOnlyDictionary<string, Func<ImageLine, IComparable>> Sorts = new Dictionary<string, Func<ImageLine, IComparable>>
    {
        ["name"] = l => Name(l), ["origin"] = l => Own(l) ? 0 : 1, ["state"] = l => l.UsedBy.Count > 0 ? 1 : 0, ["size"] = l => l.Image.Size,
        ["used"] = l => string.Join(',', Stacks(l)), ["date"] = l => l.Image.Created ?? "", ["source"] = l => Registry(l) ?? "",
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static void UsedBy(ref Html h, ImageLine l)
    {
        var stacks = Stacks(l);
        if (stacks.Count == 0) return;
        for (var i = 0; i < stacks.Count && i < 2; i++) { if (i > 0) h.Text(", "); if (stacks[i] == StackMath.Apps) h.T("stack.apps"); else h.Text(stacks[i]); }
        if (stacks.Count > 2) h.Text(" +" + (stacks.Count - 2).ToString(CultureInfo.InvariantCulture));
    }

    private static Column<ImageLine>[] Columns(string here) =>
    [
        new("col.repository", static (ref Html h, ImageLine l) =>
        {
            if (l.Dangling) { h.T("images.dangling_name"); return; }
            Lists.Name(ref h, l.Image.Tags[0] + (l.Image.Tags.Count > 1 ? " +" + (l.Image.Tags.Count - 1).ToString(CultureInfo.InvariantCulture) : ""));
        }) { Link = (ref Html h, ImageLine l) => h.Set(Attr.Href, Explorer.Address(here, (TablePanel<ImageLine>.Query, Id(l).ToString()))), SortKey = "name" },
        new("col.origin", static (ref Html h, ImageLine l) => h.T(Own(l) ? "images.origin.own" : "images.origin.pulled")) { SortKey = "origin", Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
        new("col.stand", static (ref Html h, ImageLine l) =>
        {
            if (l.UsedBy.Count > 0) StateTag.Write(ref h, "ok", "store.in_use"); else StateTag.Write(ref h, "hidden", "store.unused", null, Ic.Minus);
        }) { SortKey = "state", Width = ColumnWidth.Narrow },
        new("col.size", static (ref Html h, ImageLine l) => h.Text(Fmt.Bytes(ref h, l.Image.Size))) { End = true, SortKey = "size", Width = ColumnWidth.Small },
        new("col.used_by", static (ref Html h, ImageLine l) => UsedBy(ref h, l)) { PhoneHide = true, SortKey = "used", Wrap = true, Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
        new("col.date", static (ref Html h, ImageLine l) => { if (MachineBuild.Time(l.Image.Created) is { } at) h.On(at); }) { PhoneHide = true, SortKey = "date", Width = ColumnWidth.Narrow, Priority = ColumnPriority.Medium },
        new("col.source", static (ref Html h, ImageLine l) => { if (Registry(l) is { } registry) h.Text(registry); else h.T("images.built_here"); }) { PhoneHide = true, SortKey = "source", Wrap = true, Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
    ];

    private static string Go(string what) => "/go/" + TableMenu<ImageLine>.IdMark + "/" + what;

    private static readonly TableMenu<ImageLine> Menu = new(Id,
        MenuItem.Post("act.pull", Go("pull"), Signs.Pull, false, ("next", TableMenu<ImageLine>.HereMark)).Only("pull"),
        MenuItem.Post("act.remove", Go("remove"), Signs.Remove, true, ("next", TableMenu<ImageLine>.HereMark)))
    { PhoneOnly = true, Flags = l => Own(l) || l.Dangling ? "" : "pull" };

    public static TableSelection<ImageLine> Selection() => new("/bulk/images/ask", "t", static (ref Html h, ImageLine l) => h.Set(Attr.Value, Explorer.Hex(l.Image.Id)),
        new BulkAction("act.remove", "remove", Signs.Remove, ButtonKind.QuietDanger), new BulkAction("act.pull", "pull", Signs.Pull));

    public static Table<ImageLine> Build(IReadOnlyList<ImageLine> lines, bool canWrite, string here, Guid? open, IComponent empty, IComponent head, IComponent foot, TableSort sort, TableSelection<ImageLine>? selection) =>
        new(lines, Columns(here), "images.none")
        {
            LabelKey = "images.label", Explorer = true, Key = "images", Head = head, Foot = foot, Sort = sort, Empty = empty,
            Panel = new TablePanel<ImageLine>("", "", Id) { IsOpen = l => Id(l) == open, Under = new TableUnder<ImageLine>(here, (ref Html h, ImageLine l) => ListPanels.Image(l, canWrite).Write(ref h)) },
            RowMenu = canWrite ? Menu : null, Selection = selection,
            Actions = canWrite ? (ref Html h, ImageLine l) =>
            {
                if (!Own(l) && !l.Dangling) RowKeys.Post(ref h, Id(l), "pull", "act.pull", Signs.Pull); else RowAction.Gap(ref h);
                RowKeys.Post(ref h, Id(l), "remove", "act.remove", Signs.Remove, RowKind.Danger);
            } : null,
        };
}

/// <summary>The volumes: name, state, size, stack, who uses it and the newest copy. A row folds open to its facts; the keys copy it and, when nothing uses it, delete it (after the question).</summary>
public static class VolumesTable
{
    public static readonly IReadOnlyDictionary<string, Func<VolumeLine, IComparable>> Sorts = new Dictionary<string, Func<VolumeLine, IComparable>>
    {
        ["name"] = l => l.Volume.Name, ["state"] = l => l.UsedBy.Count > 0 ? 1 : 0, ["size"] = l => l.Volume.Size, ["stack"] = l => l.Stack ?? "", ["copy"] = l => l.LastCopy ?? DateTimeOffset.MinValue,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static Guid Id(VolumeLine l) => RowIds.Of(ListPanels.VolumePath(l.Volume.Name));

    private static Column<VolumeLine>[] Columns(string here) =>
    [
        new("col.name", static (ref Html h, VolumeLine l) => Lists.Name(ref h, l.Volume.Name))
        { Link = (ref Html h, VolumeLine l) => h.Set(Attr.Href, Explorer.Address(here, (TablePanel<VolumeLine>.Query, Id(l).ToString()))), SortKey = "name" },
        new("col.stand", static (ref Html h, VolumeLine l) =>
        {
            if (l.UsedBy.Count > 0) StateTag.Write(ref h, "ok", "store.in_use"); else StateTag.Write(ref h, "hidden", "store.unused", null, Ic.Minus);
        }) { State = true, SortKey = "state" },
        new("col.size", static (ref Html h, VolumeLine l) => { if (l.Volume.Size >= 0) h.Text(Fmt.Bytes(ref h, l.Volume.Size)); }) { End = true, SortKey = "size", Width = ColumnWidth.Small },
        new("col.stack", static (ref Html h, VolumeLine l) => { if (l.Stack is not { } s) return; if (s == StackMath.Apps) h.T("stack.apps"); else h.Text(s); }) { PhoneHide = true, SortKey = "stack", Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
        new("col.used_by", static (ref Html h, VolumeLine l) =>
        {
            if (l.UsedBy.Count == 0) return;
            h.Text(string.Join(", ", l.UsedBy.Take(2).Select(u => u.Container)));
            if (l.UsedBy.Count > 2) h.Text(" +" + (l.UsedBy.Count - 2).ToString(CultureInfo.InvariantCulture));
        }) { PhoneHide = true, Wrap = true, Width = ColumnWidth.Narrow, Priority = ColumnPriority.Medium },
        new("col.last_copy", static (ref Html h, VolumeLine l) => { if (l.LastCopy is { } at) h.On(at); }) { PhoneHide = true, SortKey = "copy", Width = ColumnWidth.Narrow, Priority = ColumnPriority.Medium },
    ];

    private static string Go(string what) => "/go/" + TableMenu<VolumeLine>.IdMark + "/" + what;

    private static readonly TableMenu<VolumeLine> Menu = new(Id,
        MenuItem.Post("act.copy", Go("copy"), Signs.Copy, false, ("next", TableMenu<VolumeLine>.HereMark)),
        MenuItem.Link("act.delete", Go("delete"), Signs.Remove, danger: true, dialog: true).Only("delete"))
    { PhoneOnly = true, Flags = l => l.CanDelete ? "delete" : "" };

    public static TableSelection<VolumeLine> Selection() => new("/bulk/volumes/ask", "t", static (ref Html h, VolumeLine l) => h.Set(Attr.Value, l.Volume.Name), new BulkAction("act.copy", "copy", Signs.Copy));

    public static Table<VolumeLine> Build(IReadOnlyList<VolumeLine> lines, bool canWrite, string here, Guid? open, IComponent empty, IComponent head, IComponent foot, TableSort sort, TableSelection<VolumeLine>? selection) =>
        new(lines, Columns(here), "volumes.none")
        {
            LabelKey = "volumes.label", Explorer = true, Key = "volumes", Head = head, Foot = foot, Sort = sort, Selection = selection, Empty = empty,
            Panel = new TablePanel<VolumeLine>("", "", Id) { IsOpen = l => Id(l) == open, Under = new TableUnder<VolumeLine>(here, (ref Html h, VolumeLine l) => ListPanels.Volume(l, canWrite).Write(ref h)) },
            RowMenu = canWrite ? Menu : null,
            Actions = canWrite ? (ref Html h, VolumeLine l) =>
            {
                RowKeys.Post(ref h, Id(l), "copy", "act.copy", Signs.Copy);
                if (l.CanDelete) RowAction.Link(ref h, "/go/", Id(l), "/delete", "act.delete", Signs.Remove, RowKind.Danger, dialog: true); else RowAction.Gap(ref h);
            } : null,
        };
}
