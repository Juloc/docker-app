using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The explorer table of the volumes (decision 424; the images have their own, decision 208): the actions of a row are in its "⋯" (make a copy, delete), each leading to its question (slices 3a, 3b); the state is a word. Words from the texts, values encoded.</summary>
public static class StoreBodies
{
    // ------------------------------------------------------------------ volumes

    /// <summary>A page of the volumes list: a long list is cut after this many rows and goes on with "Next" (a cursor: the name of the last row shown).</summary>
    public const int VolumePage = 80;

    private static readonly Column<VolumeLine>[] VolumeColumns =
    [
        new("col.name", static (ref Html h, VolumeLine l) => h.Text(l.Volume.Name)) { Link = static (ref Html h, VolumeLine l) => h.Set(Attr.Href, PanelHref("/volumes", ListPanels.VolumePath(l.Volume.Name))), SortKey = "name" },
        new("col.state", static (ref Html h, VolumeLine l) =>
        {
            if (l.UsedBy.Count == 0) StateTag.Write(ref h, "hidden", "store.unused", null, "pause"); else StateTag.Write(ref h, "ok", "store.in_use");
        }),
        new("col.size", static (ref Html h, VolumeLine l) => { if (l.Volume.Size >= 0) h.Text(Fmt.Bytes(ref h, l.Volume.Size)); else h.Text("–"); }) { End = true, SortKey = "size" },
        new("col.stack", static (ref Html h, VolumeLine l) => { if (l.Stack is { } s) { if (s == StackMath.Apps) h.T("stack.apps"); else h.Text(s); } else h.Text("–"); }) { From = ColumnFrom.M, PhoneHide = true },
        new("col.used_by", static (ref Html h, VolumeLine l) => UsersText(ref h, l.UsedBy)) { From = ColumnFrom.L, PhoneHide = true },
        new("col.last_copy", static (ref Html h, VolumeLine l) => { if (l.LastCopy is { } at) h.Ago(at); else h.Text("–"); }) { From = ColumnFrom.L, PhoneHide = true },
        new("col.driver", static (ref Html h, VolumeLine l) => h.Text(l.Volume.Driver ?? "–")) { From = ColumnFrom.Xl, PhoneHide = true },
        new("col.mountpoint", static (ref Html h, VolumeLine l) => { if (l.Volume.Mountpoint is { } m) { h.Open(Tag.Span); h.Class("mono"u8); h.Text(m); h.Close(Tag.Span); } else h.Text("–"); }) { From = ColumnFrom.Xl, PhoneHide = true },
    ];

    public static readonly IReadOnlyDictionary<string, Func<VolumeLine, IComparable>> VolumeSorts = new Dictionary<string, Func<VolumeLine, IComparable>>
    {
        ["name"] = l => l.Volume.Name, ["size"] = l => l.Volume.Size,
    };

    public static readonly IReadOnlyDictionary<string, string> VolumeSortKeys = VolumeSorts.Keys.ToDictionary(k => k, k => k);

    private static string PanelHref(string list, string path) => list + "?" + TablePanel<VolumeLine>.Query + "=" + RowIds.Of(path);

    private static void UsersText(ref Html h, IReadOnlyList<UserOf> users)
    {
        if (users.Count == 0) { h.T("store.unused"); return; }
        h.Text(string.Join(", ", users.Take(3).Select(u => u.Container)));
        if (users.Count > 3) { h.Text(" +"); h.Num(users.Count - 3); }
    }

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
        at is { } when ? new El(Tag.P, new T("store.counted"), new Text(" "), new AgoText(when)).Class("muted") : new Text("");
}
