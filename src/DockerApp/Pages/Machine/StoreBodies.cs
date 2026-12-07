using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>The bodies of the lists of the images and of the volumes: dense on a wide screen, the kit's two-line rows on a phone. An image has a button to fetch it again (a form) and one to remove it (the question first, slice 3b); a volume has one to make a copy and, when nothing uses it, one to delete it, each leading to its question (slices 3a, 3b). Words from the texts, values encoded.</summary>
public static class StoreBodies
{
    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static IComponent Mono(string text) => new El(Tag.Span, new Text(text)).Class("mono");

    /// <summary>The containers (links) that use something, with the first few and a count of the rest; "not used" for none.</summary>
    private static IComponent Users(IReadOnlyList<UserOf> users, int show = 3)
    {
        if (users.Count == 0) return new El(Tag.Span, new T("store.unused")).Class("rm");
        var all = new Sequence();
        for (var i = 0; i < users.Count && i < show; i++)
        {
            if (i > 0) all.Add(new Text(", "));
            all.Add(new El(Tag.A, new Text(users[i].Container)).Set(Attr.Href, "/containers/" + users[i].Container));
        }
        if (users.Count > show) all.Add(new El(Tag.Span, new Text(" +" + N(users.Count - show))).Class("rm"));
        return all;
    }

    private static IComponent StackLinks(IEnumerable<string> stacks)
    {
        var all = new Sequence();
        var first = true;
        foreach (var s in stacks.Distinct().Order(StringComparer.Ordinal))
        {
            if (!first) all.Add(new Text(", "));
            first = false;
            all.Add(new El(Tag.A, s == StackMath.Apps ? new T("stack.apps") : new Text(s)).Set(Attr.Href, "/stacks/" + s));
        }
        return all;
    }

    private static IComponent Counted(DateTimeOffset? at) =>
        at is { } when ? new El(Tag.P, new T("store.counted"), new Text(" "), new AgoText(when)).Class("muted") : new Text("");

    private static IComponent SizeOf(long bytes) => new Written((ref Html h) => bytes >= 0 ? Fmt.Bytes(ref h, bytes) : "–");

    // ------------------------------------------------------------------ images

    public static IComponent Images(ImagesView v, bool canWrite)
    {
        var body = new Sequence();
        foreach (var p in OverviewBodies.Problems(v.Error, v.Lines.Count > 0, CatalogState.Ok)) body.Add(p);
        if (v.Lines.Count == 0)
        {
            if (v.Error is null) body.Add(new EmptyState(Ic.Search, "images.none", "images.none.text"));
            return body;
        }
        DenseCol[] columns =
        [
            new("col.digest", PhoneHide: true), new("col.size", Num: true), new("col.age", PhoneHide: true), new("col.created", PhoneHide: true, Wide: true), new("col.used_by", PhoneHide: true), new("col.flag", PhoneHide: true),
        ];
        body.Add(new DenseTable<ImageLine>("images.label", "col.repository", columns, v.Lines, l => ImageRow(l, canWrite), actions: canWrite, tickForm: canWrite ? BulkBar.FormId("images") : null));
        body.Add(Counted(v.CountedAt));
        return body;
    }

    private static DenseRow ImageRow(ImageLine l, bool canWrite)
    {
        var i = l.Image;
        IComponent name = l.Dangling ? new T("images.dangling_name") : new Text(i.Tags[0]);
        if (!l.Dangling && i.Tags.Count > 1) name = new Sequence().Add(name).Add(new El(Tag.Span, new Text(" +" + N(i.Tags.Count - 1))).Class("rm"));
        var hex = i.Id.Replace("sha256:", "");
        var digest = (i.Fingerprints.Count > 0 ? i.Fingerprints[0] : i.Id).Replace("sha256:", "");
        var created = MachineBuild.Time(i.Created);
        var flag = l.Dangling ? StackTags.Of(new StackTag("warn", "images.dangling", "alert")) : (IComponent)new Text("");
        var phoneTag = l.Dangling ? flag : l.UsedBy.Count > 0 ? StackTags.Of(new StackTag("ok", "store.in_use", "check-circle")) : StackTags.Of(new StackTag("off", "store.unused", "pause"));
        return new DenseRow(null, name, [Mono(digest[..Math.Min(12, digest.Length)]), SizeOf(i.Size), new AgoText(created), created is { } at ? new Moment(at) : new Text("–"), Users(l.UsedBy), flag], canWrite ? new ImageActions(hex, !l.Dangling) : null, phoneTag,
            new Written((ref Html h) => Fmt.Bytes(ref h, i.Size) + " · " + digest[..Math.Min(8, digest.Length)]), Tick: canWrite ? hex : null);
    }

    // ------------------------------------------------------------------ volumes

    /// <summary>A page of the volumes list: a long list is cut after this many rows and goes on with "Next" (a cursor: the name of the last row shown).</summary>
    private const int VolumePage = 80;

    public static IComponent Volumes(VolumesView v, bool canWrite, string? after = null, string? query = null)
    {
        var body = new Sequence();
        foreach (var p in OverviewBodies.Problems(v.Error, v.Lines.Count > 0, CatalogState.Ok)) body.Add(p);
        if (v.Space is { Warn: true } space) body.Add(new Notice("warn", new Say("copies.warn", ("percent", N(space.UsedPercent)))));
        if (v.Lines.Count == 0)
        {
            if (v.Error is null) body.Add(new EmptyState(Ic.Search, "volumes.none", "volumes.none.text"));
            return body;
        }
        DenseCol[] columns =
        [
            new("col.size", Num: true), new("col.stack", PhoneHide: true), new("col.used_by", PhoneHide: true), new("col.last_copy", PhoneHide: true), new("col.driver", PhoneHide: true, Wide: true), new("col.mountpoint", PhoneHide: true, Wide: true),
        ];
        var lines = v.Lines;
        if (after is not null && lines.ToList().FindIndex(l => l.Volume.Name == after) is >= 0 and var at) lines = [.. lines.Skip(at + 1)];
        string? next = null;
        if (lines.Count > VolumePage) { lines = [.. lines.Take(VolumePage)]; next = "/volumes?after=" + Uri.EscapeDataString(lines[^1].Volume.Name) + (string.IsNullOrWhiteSpace(query) ? "" : "&q=" + Uri.EscapeDataString(query)); }
        body.Add(new DenseTable<VolumeLine>("volumes.label", "col.name", columns, lines, l => VolumeRow(l, canWrite), actions: canWrite, tickForm: canWrite ? BulkBar.FormId("volumes") : null));
        body.Add(new Pager(next));
        body.Add(Counted(v.CountedAt));
        if (canWrite && v.Space is { Configured: false }) body.Add(new El(Tag.P, new T("copies.no_dir")).Class("muted"));
        return body;
    }

    private static DenseRow VolumeRow(VolumeLine l, bool canWrite)
    {
        var vol = l.Volume;
        var unused = l.UsedBy.Count == 0;
        var phoneTag = unused ? StackTags.Of(new StackTag("off", "store.unused", "pause")) : (IComponent)StackTags.Of(new StackTag("ok", "store.in_use", "check-circle"));
        IComponent stack = l.Stack is { } s ? StackLinks([s]) : new Text("–");
        return new DenseRow(null, new Text(vol.Name),
            [SizeOf(vol.Size), stack, Users(l.UsedBy), new AgoText(l.LastCopy), vol.Driver is { } d ? new Text(d) : new Text("–"), vol.Mountpoint is { } m ? Mono(m) : new Text("–")],
            canWrite ? new VolumeActions(vol.Name, l.CanDelete) : null, phoneTag,
            new Written((ref Html h) => (vol.Size >= 0 ? Fmt.Bytes(ref h, vol.Size) : "–") + (l.Stack is { } st ? " · " + st : "")), Tick: canWrite ? vol.Name : null);
    }
}
