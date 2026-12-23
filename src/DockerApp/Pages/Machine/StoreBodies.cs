using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The explorer tables of the images and of the volumes (decision 424): the actions of a row are in its "⋯" (an image: fetch again, remove; a volume: make a copy, delete), each leading to its question (slices 3a, 3b); the state is a word. Words from the texts, values encoded.</summary>
public static class StoreBodies
{
    // ------------------------------------------------------------------ images

    private static string PanelHref(string list, string path) => list + "?" + TablePanel<ImageLine>.Query + "=" + RowIds.Of(path);

    private static void ImageName(ref Html h, ImageLine l)
    {
        if (l.Dangling) { h.T("images.dangling_name"); return; }
        h.Text(l.Image.Tags[0]);
        if (l.Image.Tags.Count > 1) { h.Open(Tag.Span); h.Class("rm"u8); h.Text(" +"); h.Num(l.Image.Tags.Count - 1); h.Close(Tag.Span); }
    }

    // the columns of the images (UI-17, UI-18): the state is a word (in use, unused, dangling); a click on the name opens the panel (an image has no page of its own)
    private static readonly Column<ImageLine>[] ImageColumns =
    [
        new("col.repository", static (ref Html h, ImageLine l) => ImageName(ref h, l)) { Link = static (ref Html h, ImageLine l) => h.Set(Attr.Href, PanelHref("/images", ListPanels.ImagePath(Explorer.Hex(l.Image.Id)))), SortKey = "name", Width = ColumnWidth.Medium },
        new("col.state", static (ref Html h, ImageLine l) =>
        {
            if (l.Dangling) StateTag.Write(ref h, "warn", "images.dangling");
            else if (l.UsedBy.Count > 0) StateTag.Write(ref h, "ok", "store.in_use");
            else StateTag.Write(ref h, "hidden", "store.unused", null, "pause");
        }),
        new("col.digest", static (ref Html h, ImageLine l) => { var d = Explorer.Hex(l.Image.Fingerprints.Count > 0 ? l.Image.Fingerprints[0] : l.Image.Id); new MonoText(d[..Math.Min(12, d.Length)]).Write(ref h); }) { From = ColumnFrom.L, PhoneHide = true },
        new("col.size", static (ref Html h, ImageLine l) => h.Text(Fmt.Bytes(ref h, l.Image.Size))) { End = true, SortKey = "size" },
        new("col.age", static (ref Html h, ImageLine l) => h.Ago(MachineBuild.Time(l.Image.Created) ?? default)) { From = ColumnFrom.M, PhoneHide = true, SortKey = "age" },
        new("col.created", static (ref Html h, ImageLine l) => { if (MachineBuild.Time(l.Image.Created) is { } at) h.At(at); else h.Text("–"); }) { From = ColumnFrom.L, PhoneHide = true, Wrap = true },
        new("col.used_by", static (ref Html h, ImageLine l) => UsersText(ref h, l.UsedBy)) { From = ColumnFrom.L, PhoneHide = true, Wrap = true },
    ];

    private static void UsersText(ref Html h, IReadOnlyList<UserOf> users)
    {
        if (users.Count == 0) { h.T("store.unused"); return; }
        h.Text(string.Join(", ", users.Take(3).Select(u => u.Container)));
        if (users.Count > 3) { h.Text(" +"); h.Num(users.Count - 3); }
    }

    public static readonly IReadOnlyDictionary<string, Func<ImageLine, IComparable>> ImageSorts = new Dictionary<string, Func<ImageLine, IComparable>>
    {
        ["name"] = l => l.Dangling ? "" : l.Image.Tags[0], ["size"] = l => l.Image.Size, ["age"] = l => l.Image.Created ?? "",
    };

    public static readonly IReadOnlyDictionary<string, string> ImageSortKeys = ImageSorts.Keys.ToDictionary(k => k, k => k);

    private static readonly TableMenu<ImageLine> ImageMenu = new(static l => RowIds.Of(ListPanels.ImagePath(Explorer.Hex(l.Image.Id))),
        MenuItem.Post("act.pull", "/go/" + TableMenu<ImageLine>.IdMark + "/pull", "download"),
        MenuItem.Separator(),
        MenuItem.Post("act.remove", "/go/" + TableMenu<ImageLine>.IdMark + "/remove", Ic.Trash, danger: true));

    public static TableSelection<ImageLine> ImageSelection() => new("/bulk/images/ask", "t", static (ref Html h, ImageLine l) => h.Set(Attr.Value, Explorer.Hex(l.Image.Id)),
        new BulkAction("act.remove", "remove", Ic.Trash, ButtonKind.QuietDanger), new BulkAction("act.pull", "pull", "download"));

    public static IComponent ImageExplorer(IReadOnlyList<ImageLine> lines, bool canWrite, IComponent empty, Guid? open, IComponent head, IComponent foot, TableSort sort, TableSelection<ImageLine>? selection) =>
        new Table<ImageLine>(lines, ImageColumns, "images.none")
        {
            LabelKey = "images.label", Explorer = true, Key = "images", Head = head, Foot = foot, Sort = sort, Selection = selection, Empty = empty,
            Panel = new TablePanel<ImageLine>("/panels/images/", "", static l => RowIds.Of(ListPanels.ImagePath(Explorer.Hex(l.Image.Id)))) { IsOpen = l => RowIds.Of(ListPanels.ImagePath(Explorer.Hex(l.Image.Id))) == open },
            RowMenu = canWrite ? ImageMenu : null,
        };

    // ------------------------------------------------------------------ volumes

    /// <summary>A page of the volumes list: a long list is cut after this many rows and goes on with "Next" (a cursor: the name of the last row shown).</summary>
    public const int VolumePage = 80;

    private static readonly Column<VolumeLine>[] VolumeColumns =
    [
        new("col.name", static (ref Html h, VolumeLine l) => h.Text(l.Volume.Name)) { Link = static (ref Html h, VolumeLine l) => h.Set(Attr.Href, PanelHref("/volumes", ListPanels.VolumePath(l.Volume.Name))), SortKey = "name", Width = ColumnWidth.Medium },
        new("col.state", static (ref Html h, VolumeLine l) =>
        {
            if (l.UsedBy.Count == 0) StateTag.Write(ref h, "hidden", "store.unused", null, "pause"); else StateTag.Write(ref h, "ok", "store.in_use");
        }),
        new("col.size", static (ref Html h, VolumeLine l) => { if (l.Volume.Size >= 0) h.Text(Fmt.Bytes(ref h, l.Volume.Size)); else h.Text("–"); }) { End = true, SortKey = "size" },
        new("col.stack", static (ref Html h, VolumeLine l) => { if (l.Stack is { } s) { if (s == StackMath.Apps) h.T("stack.apps"); else h.Text(s); } else h.Text("–"); }) { From = ColumnFrom.M, PhoneHide = true },
        new("col.used_by", static (ref Html h, VolumeLine l) => UsersText(ref h, l.UsedBy)) { From = ColumnFrom.L, PhoneHide = true, Wrap = true },
        new("col.last_copy", static (ref Html h, VolumeLine l) => { if (l.LastCopy is { } at) h.Ago(at); else h.Text("–"); }) { From = ColumnFrom.L, PhoneHide = true },
        new("col.driver", static (ref Html h, VolumeLine l) => h.Text(l.Volume.Driver ?? "–")) { From = ColumnFrom.Xl, PhoneHide = true },
        new("col.mountpoint", static (ref Html h, VolumeLine l) => { if (l.Volume.Mountpoint is { } m) { new MonoText(m).Write(ref h); } else h.Text("–"); }) { From = ColumnFrom.Xl, PhoneHide = true },
    ];

    public static readonly IReadOnlyDictionary<string, Func<VolumeLine, IComparable>> VolumeSorts = new Dictionary<string, Func<VolumeLine, IComparable>>
    {
        ["name"] = l => l.Volume.Name, ["size"] = l => l.Volume.Size,
    };

    public static readonly IReadOnlyDictionary<string, string> VolumeSortKeys = VolumeSorts.Keys.ToDictionary(k => k, k => k);

    private static readonly TableMenu<VolumeLine> VolumeMenu = new(static l => RowIds.Of(ListPanels.VolumePath(l.Volume.Name)),
        MenuItem.Post("act.copy", "/go/" + TableMenu<VolumeLine>.IdMark + "/copy", "copy"),
        MenuItem.Separator(),
        MenuItem.Link("act.delete", "/go/" + TableMenu<VolumeLine>.IdMark + "/delete", Ic.Trash, danger: true, dialog: true));

    public static TableSelection<VolumeLine> VolumeSelection() => new("/bulk/volumes/ask", "t", static (ref Html h, VolumeLine l) => h.Set(Attr.Value, l.Volume.Name), new BulkAction("act.copy", "copy", "copy"));

    public static IComponent VolumeExplorer(IReadOnlyList<VolumeLine> lines, bool canWrite, IComponent empty, Guid? open, IComponent head, IComponent foot, TableSort sort, TableSelection<VolumeLine>? selection) =>
        new Table<VolumeLine>(lines, VolumeColumns, "volumes.none")
        {
            LabelKey = "volumes.label", Explorer = true, Key = "volumes", Head = head, Foot = foot, Sort = sort, Selection = selection, Empty = empty,
            Panel = new TablePanel<VolumeLine>("/panels/volumes/", "", static l => RowIds.Of(ListPanels.VolumePath(l.Volume.Name))) { IsOpen = l => RowIds.Of(ListPanels.VolumePath(l.Volume.Name)) == open },
            RowMenu = canWrite ? VolumeMenu : null,
        };

    /// <summary>The line of the foot: when the images or the volumes were last counted.</summary>
    public static IComponent Counted(DateTimeOffset? at) =>
        at is { } when ? new Muted(new Sequence().Add(new T("store.counted")).Add(new Text(" ")).Add(new AgoText(when))) : new Text("");
}
