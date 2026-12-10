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
        "schedule" => new El(Tag.Span, new Icon("calendar"), new T("versions.who.schedule"), new Text(": " + DockerApp.Schedules.ScheduleDesk.NameOf(r.AuthorId))).Class("dk-who"),
        _ => new El(Tag.Span, new Icon("download"), new T("versions.who.adopt")).Class("dk-who"),
    };

    /// <summary>The note as the person wrote it, or in words for the notes the app writes itself (<c>rollback:N</c>).</summary>
    public static IComponent Note(string note) =>
        note.StartsWith("rollback:", StringComparison.Ordinal) ? new TWith("versions.note_rollback", "n", note[9..]) : EnvNote(note) is { } env ? env : note.Length == 0 ? new Text("–") : new Text(note);

    // a change of the settings names the variable, never its value (decision 89)
    private static IComponent? EnvNote(string note)
    {
        if (!note.StartsWith("env:", StringComparison.Ordinal)) return null;
        var space = note.IndexOf(' ');
        var op = space < 0 ? note[4..] : note[4..space];
        return op is "add" or "set" or "remove" or "create" ? new TWith("versions.note_env_" + op, "name", space < 0 ? "" : note[(space + 1)..]) : null;
    }

    public static string Address(string stack, int version, string? tail = null) => "/stacks/" + stack + "/versions/" + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + (tail ?? "");

    private static string Short(string image) => image.Length > 28 ? image[..28] : image;

    private static void WhoText(ref Html h, VersionRow r)
    {
        switch (r.AuthorKind)
        {
            case "person": h.Text(r.AuthorId); break;
            case "ai": h.T("versions.who.ai"); if (r.AuthorId.Length > 0) h.Text(" " + r.AuthorId); break;
            case "window": h.T("versions.who.window"); break;
            case "schedule": h.T("versions.who.schedule"); h.Text(": " + DockerApp.Schedules.ScheduleDesk.NameOf(r.AuthorId)); break;
            default: h.T("versions.who.adopt"); break;
        }
    }

    private static void NoteText(ref Html h, VersionRow r)
    {
        if (r.Note.StartsWith("rollback:", StringComparison.Ordinal)) h.Text(h.Plain("versions.note_rollback").Replace("{n}", r.Note[9..], StringComparison.Ordinal));
        else if (EnvNote(r.Note) is { } env) env.Write(ref h);
        else h.Text(r.Note.Length == 0 ? "–" : r.Note);
    }

    private static string Path(string stack, VersionRow r) => Address(stack, r.Version);

    private static string Go(string what) => "/go/" + TableMenu<VersionRow>.IdMark + "/" + what;

    /// <summary>The panel of a version: when, who, the note and the image, and the way to look at it or to put it back (UI-22).</summary>
    public static SidePanel Panel(string stack, VersionRow r, bool canWrite, string closeHref)
    {
        var facts = new List<(string, IComponent)>
        {
            ("versions.col.when", new AgoText(r.At)),
            ("versions.col.who", new Written((ref Html h) => { WhoText(ref h, r); return ""; })),
            ("versions.col.note", Note(r.Note)),
            ("versions.col.image", r.Image is null ? new Text("–") : new El(Tag.Span, new Text(Short(r.Image))).Class("mono")),
        };
        var buttons = new List<IComponent> { new LinkButton(Address(stack, r.Version), "versions.see", ButtonKind.Quiet) { IconName = Ic.Eye } };
        if (canWrite && !r.Current) buttons.Insert(0, new LinkButton(Address(stack, r.Version, "/restore"), "versions.restore", ButtonKind.Primary) { IconName = "refresh" });
        return new SidePanel(closeHref, new FactList(facts)) { Title = r.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), Foot = Explorer.PanelFoot([.. buttons]) };
    }

    /// <summary>The versions of a stack as the base's explorer table (decision 424): the version leads to its page, "Runs now" is a word, "⋯" has look and put back, a click opens the panel.</summary>
    public static IComponent List(VersionList list, bool canWrite, Guid? open = null)
    {
        var stack = list.Stack;
        Column<VersionRow>[] columns =
        [
            new("versions.col.version", static (ref Html h, VersionRow r) => h.Num(r.Version)) { Link = (ref Html h, VersionRow r) => h.Set(Attr.Href, Address(stack, r.Version)) },
            new("col.state", static (ref Html h, VersionRow r) => { if (r.Current) StateTag.Write(ref h, "ok", "versions.current"); else StateTag.Write(ref h, "hidden", "versions.earlier", null, "clock"); }),
            new("versions.col.when", static (ref Html h, VersionRow r) => h.Ago(r.At)),
            new("versions.col.who", static (ref Html h, VersionRow r) => WhoText(ref h, r)) { From = ColumnFrom.M, PhoneHide = true },
            new("versions.col.note", static (ref Html h, VersionRow r) => NoteText(ref h, r)) { From = ColumnFrom.M, PhoneHide = true },
            new("versions.col.image", static (ref Html h, VersionRow r) => { if (r.Image is null) h.Text("–"); else { h.Open(Tag.Span); h.Class("mono"u8); h.Text(Short(r.Image)); h.Close(Tag.Span); } }) { From = ColumnFrom.L, PhoneHide = true },
        ];
        TableMenu<VersionRow> menu = new(r => RowIds.Of(Path(stack, r)), MenuItem.Link("versions.see", Go("page"), Ic.Eye), MenuItem.Link("versions.restore", Go("restore"), "refresh"));
        TableMenu<VersionRow> menuRead = new(r => RowIds.Of(Path(stack, r)), MenuItem.Link("versions.see", Go("page"), Ic.Eye));
        var head = new El(Tag.Div, new El(Tag.B, new T("versions.title")), new El(Tag.Span, new T("versions.hint")).Class("rm")).Class("table-bar-head");
        return new Table<VersionRow>(list.Rows, columns, "versions.title")
        {
            LabelKey = "versions.label", Explorer = true, Key = "versions", Head = head,
            Panel = new TablePanel<VersionRow>("/panels/versions/" + stack + "/", "", r => RowIds.Of(Path(stack, r))) { IsOpen = r => RowIds.Of(Path(stack, r)) == open },
            RowMenu = canWrite ? menu : menuRead,
        };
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
