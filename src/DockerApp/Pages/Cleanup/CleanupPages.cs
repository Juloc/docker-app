using System.Globalization;
using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;
using DockerApp.Machine;

namespace DockerApp.Cleanup;

/// <summary>
/// The clean-up (slice 3b, decision 70; works without script): a preview with sizes from Docker's own disk count, and nothing is removed until "Clean up now" is pressed. The groups: the images that no container uses, the stopped containers that belong to no
/// stack the app keeps (ticked), the stopped containers of stacks it keeps (they come back from the stack's file: listed apart, NOT ticked), and the build cache. A line says that volumes are never offered. The sizes are what Docker counts; images that share
/// layers give back less than the sum, and the job says what was really freed. The page asks Docker, which takes a moment on a big machine; it reads the stacks from the table and hands their names to the service (so the service needs no database of its own).
/// </summary>
[Page("/cleanup", "docker.write", MaxBody = 4096)]
public sealed class CleanupPage(ReadOverview stacks, ReadCleanup read, StartCleanup start) : Page
{
    private CleanupView _view = CleanupView.NotRead;

    public override async ValueTask Load(PageContext c)
    {
        var known = await c.Run(stacks, new StackFilter());
        if (!known.Ok) { c.Fail(known.Error!); return; }
        var result = await c.Run(read, new CleanupIn([.. known.Value.Stacks.Where(s => s.Adopted).Select(s => s.Name)]));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(start, new CleanupStart([.. form.GetAll("g").Distinct()]));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The first names of a group and a count of the rest: <c>a, b, c +4</c>.</summary>
    private static string Names(IEnumerable<string> names, int show = 3)
    {
        var all = names.ToList();
        return string.Join(", ", all.Take(show)) + (all.Count > show ? " +" + N(all.Count - show) : "");
    }

    private static IComponent Size(long bytes) => new El(Tag.B, new Written((ref Html h) => Fmt.Bytes(ref h, bytes)));

    private static El Group(string value, string titleKey, IComponent hint, long bytes, bool on, bool empty)
    {
        var box = new El(Tag.Input).Class("t-check").Set(Attr.Type, "checkbox").Set(Attr.NameOf, "g").Set(Attr.Value, value).Set(Attr.AriaLabel, titleKey);
        if (empty) box.Flag(Attr.Disabled); else if (on) box.Flag(Attr.Checked);
        return new El(Tag.Label, box, new El(Tag.Span, new El(Tag.Span, new T(titleKey)).Class("rn"), new El(Tag.Span, hint).Class("rm")).Class("g"), Size(bytes)).Class("row");
    }

    public override void Define(PageBody page)
    {
        page.Title("cleanup.title").Sub("cleanup.sub");
        var v = _view;
        var problems = OverviewBodies.Problems(v.Error, false, CatalogState.Ok).ToList();
        if (problems.Count > 0)
        {
            foreach (var p in problems) page.Add(p);
            return;
        }
        if (v.Empty)
        {
            page.Add(new EmptyState(Ic.Check, "cleanup.none", "cleanup.none.text"));
            return;
        }
        var groups = new El(Tag.Ul,
            new El(Tag.Li, Group(CleanupPlan.Images, "cleanup.images", v.Images.Count == 0 ? new T("cleanup.nothing") : new Say("cleanup.images.hint", ("n", N(v.Images.Count)), ("names", Names(v.Images.Select(i => i.Name)))), v.ImageBytes, true, v.Images.Count == 0)),
            new El(Tag.Li, Group(CleanupPlan.Containers, "cleanup.containers", v.Loose.Count == 0 ? new T("cleanup.nothing") : new Say("cleanup.containers.hint", ("n", N(v.Loose.Count)), ("names", Names(v.Loose.Select(x => x.Name)))), v.LooseBytes, true, v.Loose.Count == 0)),
            new El(Tag.Li, Group(CleanupPlan.Stacked, "cleanup.stacked", v.OfStacks.Count == 0 ? new T("cleanup.nothing") : new Say("cleanup.stacked.hint", ("n", N(v.OfStacks.Count)), ("names", Names(v.OfStacks.Select(x => x.Name)))), v.StackBytes, false, v.OfStacks.Count == 0)),
            new El(Tag.Li, Group(CleanupPlan.Cache, "cleanup.cache", v.CacheBytes == 0 ? new T("cleanup.nothing") : new T("cleanup.cache.hint"), v.CacheBytes, true, v.CacheBytes == 0))).Class("list");
        var left = new El(Tag.Div,
            new El(Tag.Section, new El(Tag.Div, KitParts.Title(new T("cleanup.groups"))).Class("card-head"), groups).Class("card").Class("pad"),
            new El(Tag.Div, new El(Tag.Div, new Say("cleanup.volumes_never"), new Text(" "), new El(Tag.A, new T("cleanup.volumes_link")).Set(Attr.Href, "/volumes")).Class("notice-text")).Class("notice").Set(Attr.Role, "note")).Class("stack");
        var sum = new El(Tag.Section,
            new El(Tag.Div, KitParts.Title(new T("cleanup.sum"))).Class("card-head"),
            KitParts.Kv(new T("cleanup.sum.images"), new Written((ref Html h) => Fmt.Bytes(ref h, v.ImageBytes))),
            KitParts.Kv(new T("cleanup.sum.containers"), new Written((ref Html h) => Fmt.Bytes(ref h, v.LooseBytes))),
            KitParts.Kv(new T("cleanup.sum.cache"), new Written((ref Html h) => Fmt.Bytes(ref h, v.CacheBytes))),
            KitParts.Kv(new El(Tag.B, new T("cleanup.sum.total")), new El(Tag.B, new Written((ref Html h) => Fmt.Bytes(ref h, v.DefaultBytes)))),
            new El(Tag.P, new T("cleanup.sum.note")).Class("muted"),
            new Button("cleanup.go", ButtonKind.Primary) { IconName = Ic.Trash, Wide = true },
            new LinkButton("/images", "common.cancel", ButtonKind.Quiet) { IconName = "x", Wide = true }).Class("card").Class("pad").Class("stack").Class("s");
        page.Add(new Form("/cleanup", new El(Tag.Div, left, new El(Tag.Div, sum).Class("stack")).Class("dk-grid")) { Layout = "" });
    }
}
