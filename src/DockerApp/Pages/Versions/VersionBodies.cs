using Base.Ui;
using DockerApp.Adopt;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Versions;

/// <summary>The bodies of the version and edit pages (slice 4, decision 72): kit classes and <c>Assets/app.css</c> only.</summary>
internal static class VersionBodies
{
    public static IComponent Who(VersionRow r) => r.AuthorKind switch
    {
        "person" => new El(Tag.Span, new Icon("user"), new Text(r.AuthorId)).Class("dk-who"),
        "ai" => new El(Tag.Span, new Icon("bot"), new T("versions.who.ai"), new Text(r.AuthorId.Length > 0 ? " " + r.AuthorId : "")).Class("dk-who"),
        "window" => new El(Tag.Span, new Icon("clock"), new T("versions.who.window")).Class("dk-who"),
        _ => new El(Tag.Span, new Icon("download"), new T("versions.who.adopt")).Class("dk-who"),
    };

    /// <summary>The note as the person wrote it, or in words for the notes the app writes itself (<c>rollback:N</c>).</summary>
    public static IComponent Note(string note) =>
        note.StartsWith("rollback:", StringComparison.Ordinal) ? new TWith("versions.note_rollback", "n", note[9..]) : note.Length == 0 ? new Text("–") : new Text(note);

    private static IComponent Tag_(VersionRow r) => r.Current ? StackTags.Of(new StackTag("ok", "versions.current", "check-circle")) : new Text("");

    public static string Address(string stack, int version, string? tail = null) => "/stacks/" + stack + "/versions/" + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + (tail ?? "");

    private static DenseRow Row(string stack, VersionRow r, bool canWrite)
    {
        var acts = new El(Tag.Span, new LinkButton(Address(stack, r.Version), "versions.see", ButtonKind.Quiet) { IconName = "right" }).Class("dk-acts");
        if (canWrite && !r.Current) acts.Add(new LinkButton(Address(stack, r.Version, "/restore"), "versions.restore", ButtonKind.Quiet) { IconName = "refresh" });
        var n = r.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new DenseRow(Address(stack, r.Version), new Text(n),
            [new AgoText(r.At), Who(r), Note(r.Note), r.Image is null ? new Text("–") : new El(Tag.Span, new Text(DenseShort(r.Image))).Class("mono")],
            acts, Tag_(r), new Sequence().Add(new AgoText(r.At)).Add(new Text(" · ")).Add(Who(r)), new Sequence().Add(new Text(n)));
    }

    private static string DenseShort(string image) => image.Length > 28 ? image[..28] : image;

    public static IComponent List(VersionList list, bool canWrite)
    {
        var head = new El(Tag.Div, new El(Tag.Span, new T("versions.title")), new El(Tag.Span).Class("grow"), new El(Tag.Span, new T("versions.hint")).Class("rm")).Class("dk-dpanel-h");
        DenseCol[] columns = [new("versions.col.when"), new("versions.col.who", PhoneHide: true), new("versions.col.note"), new("versions.col.image", PhoneHide: true)];
        return new El(Tag.Section, head, new DenseTable<VersionRow>("versions.label", "versions.col.version", columns, list.Rows, r => Row(list.Stack, r, canWrite), actions: true)).Class("panel").Class("table-panel");
    }

    /// <summary>What the check said about a new text: refusals (each with "allow as an exception" where one could), what an exception allows, warnings.</summary>
    public static IComponent Check(EditPreview p, string stack, bool canWrite)
    {
        var panel = new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("adopt.check"))).Class("dk-dpanel-h")).Class("panel");
        if (p.Refusals.Count + p.Warnings.Count + p.Allowed.Count == 0) panel.Add(KitParts.Quiet("check-circle", new T("edit.check.ok")));
        else
            panel.Add(new El(Tag.Ul, [.. p.Refusals.Select(f => AdoptBodies.Finding(f, "d", canWrite ? stack : null, "edit")), .. p.Allowed.Select(f => AdoptBodies.Finding(f, "a", null)), .. p.Warnings.Select(f => AdoptBodies.Finding(f, "w", null))]).Class("mini-list").Class("ml-find"));
        if (p.Refusals.Count > 0) panel.Add(KitParts.Quiet("alert", new T("edit.check.refused")));
        return panel;
    }

    /// <summary>What a roll-out would do: the images that change, and how it runs (under a guard or plainly).</summary>
    public static IComponent Effects(EditPreview p)
    {
        var panel = new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("edit.effects"))).Class("dk-dpanel-h")).Class("panel");
        var pad = new El(Tag.Div).Class("dk-pad");
        if (p.Changes.Count == 0) pad.Add(KitParts.Quiet("info", new T("edit.effects.no_images")));
        else pad.Add(new El(Tag.Ul, [.. p.Changes.Select(c => (IComponent)new El(Tag.Li, new El(Tag.B, new Text(c.Service)), new Text(" "), new El(Tag.Span, new Text(c.Old.Length == 0 ? "–" : c.Old + " → " + c.New)).Class("mono").Class("quiet")))]).Class("mini-list"));
        pad.Add(KitParts.Quiet(p.Guarded ? "check-circle" : "info", new T(p.Guarded ? "edit.effects.guarded" : "edit.effects.plain")));
        panel.Add(pad);
        return panel;
    }
}
