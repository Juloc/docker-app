using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The paths of the rows of the lists (their ids are made of them, <see cref="RowIds"/>) and the facts a row of the images or the volumes folds open to.</summary>
public static class ListPanels
{
    public static string StackPath(string name) => "/stacks/" + name;

    public static string ContainerPath(string name) => "/containers/" + name;

    public static string ImagePath(string hex) => "/images/" + hex;

    public static string VolumePath(string name) => "/volumes/" + name;

    private static IComponent Stack(string stack) => new El(Tag.A, stack == StackMath.Apps ? new T("stack.apps") : new Text(stack)).Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(stack));

    private static IComponent StackList(IReadOnlyList<string> stacks)
    {
        if (stacks.Count == 0) return new T("store.unused");
        var all = new Sequence();
        for (var i = 0; i < stacks.Count; i++) { if (i > 0) all.Add(new Text(", ")); all.Add(Stack(stacks[i])); }
        return all;
    }

    public static IComponent Image(ImageLine l, bool canWrite)
    {
        var i = l.Image;
        var digest = Explorer.Hex(i.Fingerprints.Count > 0 ? i.Fingerprints[0] : i.Id);
        var at = digest.IndexOf('@');
        digest = at < 0 ? digest : Explorer.Hex(digest[(at + 1)..]);
        var facts = new FactList(
        [
            ("images.full_name", i.Tags.Count > 0 ? new Text(string.Join(", ", i.Tags)) : new T("images.dangling_name")),
            ("col.digest", new MonoText(digest[..Math.Min(12, digest.Length)])),
            ("col.stack", StackList(ImagesTable.Stacks(l))),
            ("col.source", ImagesTable.Registry(l) is { } registry ? new Text("Registry " + registry) : new T("images.built_here")),
            ("col.created", MachineBuild.Time(i.Created) is { } made ? new Moment(made) : new Text("–")),
        ]);
        if (!canWrite) return facts;
        // the acts of the row also stand in its facts, as plain forms: the way without script (the keys of a row are the script's)
        var path = ImagePath(Explorer.Hex(i.Id));
        List<IComponent> keys = [];
        if (!ImagesTable.Own(l) && !l.Dangling) keys.Add(new PostButton(path + "/pull", "act.pull") { Kind = ButtonKind.Quiet, Mini = false, IconName = Signs.Pull });
        keys.Add(new PostButton(path + "/remove", "act.remove") { Kind = ButtonKind.QuietDanger, Mini = false, IconName = Signs.Remove });
        return new Sequence().Add(facts).Add(Explorer.PanelFoot([.. keys]));
    }

    public static IComponent Volume(VolumeLine l, bool canWrite)
    {
        var v = l.Volume;
        List<(string, IComponent)> facts =
        [
            ("volumes.full_name", new Text(v.Name)),
            ("col.used_by", l.UsedBy.Count == 0 ? new T("store.unused") : new Text(string.Join(", ", l.UsedBy.Select(u => u.Container)))),
            ("col.stack", l.Stack is { } s ? Stack(s) : new Text("–")),
            ("col.last_copy", l.LastCopy is { } copy ? new Moment(copy) : new Text("–")),
        ];
        if (v.Driver is { } d) facts.Add(("col.driver", new Text(d)));
        if (v.Mountpoint is { } m) facts.Add(("col.mountpoint", new MonoText(m)));
        var list = new FactList(facts);
        if (!canWrite) return list;
        List<IComponent> keys = [new PostButton(VolumePath(v.Name) + "/copy", "act.copy") { Kind = ButtonKind.Quiet, Mini = false, IconName = Signs.Copy }];
        if (l.CanDelete) keys.Add(new LinkButton(VolumePath(v.Name) + "/confirm/delete", "act.delete", ButtonKind.QuietDanger) { IconName = Signs.Remove, Dialog = true });
        return new Sequence().Add(list).Add(Explorer.PanelFoot([.. keys]));
    }
}
