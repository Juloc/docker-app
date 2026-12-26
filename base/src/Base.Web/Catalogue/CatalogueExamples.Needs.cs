using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>"Braucht dich" (NeedsList), in its two forms. All data is made up.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "What needs you, in two columns", "NeedsList with Lanes: what presses now and what comes soon side by side from 900 px of its own width, now first below that. A column alone takes the whole width and its keys stand at the end of the row. Now always shows all (closer from six); soon shows three alone and one more than now beside it, the rest behind \"Show all\" (a link). What is only good to know is a quiet line without keys under the shorter column. Each thing (Need) has a stable id, a sign, a title, a second line and up to two keys of the app's own, each with an icon: a Button in a Form, a LinkButton or a JobKey. With script an answered row fades and the others glide, also after a swapped part or in a LiveRegion.", typeof(NeedsList), typeof(Need), typeof(NeedStep), Wide = true, Id = "needs-columns")]
    private static IComponent NeedsColumnsExample()
    {
        // show
        IComponent View(ButtonKind kind) => new LinkButton("/base/catalog", "catalog.need.view", kind) { IconName = Ic.Eye };
        IComponent Later(string id) => new Form("/base/catalog", new HiddenField("later", id), Button.Outline("catalog.need.later", Ic.Clock)) { Layout = "" };
        Need Now(string id, string icon, string title, string line, IComponent? key = null) => new(id, icon, title, line) { Step = NeedStep.Now, First = key ?? View(ButtonKind.Primary), Second = Later(id) };
        Need Soon(string id, string icon, string title, string line, IComponent? key = null) => new(id, icon, title, line) { Step = NeedStep.Soon, First = key ?? View(ButtonKind.Outline), Second = Later(id) };
        Need[] now =
        [
            Now("backup", Ic.Disk, "/backup is almost full", "Home server · 97 %, 2 days left"),
            Now("security", Ic.Shield, "3 security updates", "Home server · 14 packages in all", new JobKey("/base/catalog", "catalog.need.update") { Id = "need-update", Kind = ButtonKind.Primary }),
            Now("dev", "wifi-off", "Development does not answer", "Development · for 12 min"),
            Now("copy", "archive", "The backup failed", "Home server · today 03:00"),
            Now("heat", "thermometer", "Proxmox is too hot", "Proxmox · 91 °C"),
            Now("syslog", Ic.Bolt, "Service rsyslog has stopped", "Home server · writes no logs"),
        ];
        Need[] soon =
        [
            Soon("restart", "restart", "Restart needed", "Home server · new kernel", new Form("/base/catalog", new Button("catalog.need.restart", ButtonKind.Outline) { IconName = "restart" }) { Layout = "" }),
            Soon("cpu", Ic.Cpu, "Processor at 94 % for 40 min", "Proxmox · mostly “kvm 104”"),
            Soon("ram", Ic.Memory, "Memory is often short", "Workshop · 6 times in a week"),
            Soon("sdb", Ic.Disk, "A disk reports faults", "Home server · 3 sectors moved"),
        ];
        Need off = new("office", Ic.Monitor, "The office PC is off", "for 2 days") { Step = NeedStep.Note };
        // the address says whether all show: the page reads it and hands it to the list
        var all = Catalogue.Pick("hint") == "needsall";
        NeedsList Case(string id, int n, int s) => new([.. now.Take(n), .. soon.Take(s), off]) { Id = id, Lanes = true, All = all, MoreHref = all ? Catalogue.Here() : Catalogue.Here("hint=needsall") };
        return new El(Tag.Div,
            Case("needs-1-4", 1, 4),
            Case("needs-0-3", 0, 3),
            Case("needs-5-0", 5, 0),
            Case("needs-6-2", 6, 2),
            Case("needs-note", 0, 0)).Class("stack");
        // in an app: new NeedsList(needs) { Lanes = true, All = page read it, MoreHref = ... }, wrapped in a SwapPart that the keys' forms name (SwapParts) or in a LiveRegion
        // end
    }

    [Example("Records and totals", "What needs you, as a list", "NeedsList as a list: a heading with the count of what is open, the first two rows (Rows) and \"Show all\", which is a link. The words of all keys of a list stand in one column. A finished row (Done) keeps its place for a moment with a green sign and no longer counts. Headless is for one row that stands alone. An empty list says that all is done.", typeof(NeedsList), typeof(Need), Wide = true, Id = "needs-list")]
    private static IComponent NeedsAsListExample()
    {
        // show
        IComponent Answer(string id, string labelKey, string icon) => new Form("/base/catalog", new HiddenField("answer", id), Button.Outline(labelKey, icon)) { Layout = "" };
        Need Two(string id, string icon, string title, string line, (string Key, string Icon) yes, (string Key, string Icon) no) =>
            new(id, icon, title, line) { First = Answer(id, yes.Key, yes.Icon), Second = Answer(id, no.Key, no.Icon) };
        Need[] needs =
        [
            Two("gym", Ic.Calendar, "Cancel the gym?", "12 days left, else until March 2028", ("catalog.need.cancelled", Ic.Check), ("catalog.need.keeps", Ic.Refresh)),
            Two("stream", Ic.Up, "Streaming costs more now", "11.99 € instead of 9.99 €, since October", ("catalog.need.right", Ic.Check), ("catalog.need.wrong", Ic.X)),
            Two("power", Ic.Clock, "A payment for power is missing", "84.00 €, else always on the 3rd", ("catalog.need.ended", Ic.Check), ("catalog.need.comes", Ic.Clock)),
            Two("cloud", "tag", "Cloud storage", "Newly seen: 2.99 € monthly", ("catalog.need.create", Ic.Plus), ("catalog.need.none", Ic.X)),
        ];
        var all = Catalogue.Pick("hint") == "needslistall";
        return new El(Tag.Div,
            new NeedsList(needs) { Id = "needs-money", All = all, MoreHref = all ? Catalogue.Here() : Catalogue.Here("hint=needslistall") },
            new NeedsList([needs[0] with { Done = true, First = new JobKey("/base/catalog", "catalog.need.cancelled") { IconName = Ic.Check, State = JobKeyState.Done() }, Second = null }, needs[1]]) { Id = "needs-answered" },
            new NeedsList([needs[2]]) { Id = "needs-single", Headless = true },
            new NeedsList([]) { Id = "needs-empty" }).Class("stack");
        // end
    }
}
