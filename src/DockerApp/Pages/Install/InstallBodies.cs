using System.Globalization;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Install;

/// <summary>The bodies of the install pages (slice 5): kit classes and the app's dense table only, every text a key, names and codes as data (encoded).</summary>
internal static class InstallBodies
{
    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The state of an app of the catalog as one tag: runs here, blocked by something, or ready.</summary>
    public static StackTag StateOf(CatalogApp a) =>
        a.Installed ? new("ok", "install.state.installed", "check-circle")
        : a.Blocked is { } why ? new("warn", "install.state.blocked." + why, "alert")
        : a.Leftover == true ? new("off", "install.state.leftover", "check-circle")
        : new("off", "install.state.available", "check-circle");

    /// <summary>The version of a catalog app; a pre-release (<c>X.Y.Z-dev.N</c>) says so.</summary>
    public static IComponent Version(CatalogApp a) => a.Installed && a.RunningVersion is { Length: > 0 } run ? Running(a, run) : Store(a);

    /// <summary>An installed app shows the version that runs ("läuft x"), and the catalog's newest only as "Store: y" when it differs (decision 189); a running version newer than the catalog's says nothing more.</summary>
    private static IComponent Running(CatalogApp a, string run)
    {
        var seq = new Sequence().Add(new Say("install.running", ("version", run)));
        if (a.Version is { Length: > 0 } v && v != run) seq.Add(new Text(" · ")).Add(new Say("install.store_version", ("version", v)));
        return seq;
    }

    private static IComponent Store(CatalogApp a) => CatalogFile.IsPreRelease(a.Version) ? new Sequence().Add(new Text(a.Version!)).Add(new Text(" · ")).Add(new T("install.prerelease")) : new Text(a.Version ?? "–");

    /// <summary>Whether a row leads to its install page: an app that is not there yet and may be installed (for an app of a source from elsewhere: any that is not there), for someone who may write.</summary>
    private static bool CanGo(CatalogApp a, bool canWrite, bool foreign) => canWrite && !a.Installed && (foreign || a.Blocked is null);

    /// <summary>The button of a row: "Install" for an app that is not there, "Reinstall" for one that is (and has a version, but for a source from elsewhere); nothing for the rest or for a reader.</summary>
    private static void Go(ref Html h, CatalogApp a, bool canWrite, bool foreign)
    {
        if (CanGo(a, canWrite, foreign)) RowAction.Link(ref h, "/go/", RowIds.Of("/install/" + a.Id), "/page", "install.go", "download", RowKind.Main);
        else if (canWrite && a.Installed && (foreign || a.Version is not null)) new PostButton("/install/" + a.Id + "/replace", "install.reinstall") { Kind = ButtonKind.Tonal, IconName = "download" }.Write(ref h);
    }

    private static Column<CatalogApp>[] Columns(bool canWrite) =>
    [
        new("col.name", static (ref Html h, CatalogApp a) =>
        {
            h.Text(a.Label);
            if (a.System) { h.Text(" "); new El(Tag.Span, new T("install.system")).Class("stk-tag").Class("tg-core").Write(ref h); }
        }) { Link = (ref Html h, CatalogApp a) => { if (CanGo(a, canWrite, false)) h.Set(Attr.Href, "/install/" + a.Id); } },
        new("install.col.version", static (ref Html h, CatalogApp a) => Version(a).Write(ref h)),
        new("install.col.needs", static (ref Html h, CatalogApp a) => h.T(a.Database ? "install.needs.db" : "install.needs.none")) { PhoneHide = true },
        new("install.col.reach", static (ref Html h, CatalogApp a) => h.T("install.reach." + a.Reach)),
        new("col.state", static (ref Html h, CatalogApp a) => StackTags.Write(ref h, StateOf(a))) { State = true },
    ];

    private static Column<CatalogApp>[] ForeignColumns(bool canWrite) =>
    [
        new("col.name", static (ref Html h, CatalogApp a) => h.Text(a.Label)) { Link = (ref Html h, CatalogApp a) => { if (CanGo(a, canWrite, true)) h.Set(Attr.Href, "/install/" + a.Id); } },
        new("install.src.col_source", static (ref Html h, CatalogApp a) => h.Text(a.Source ?? "")),
        new("col.state", static (ref Html h, CatalogApp a) => StackTags.Write(ref h, a.Installed ? new StackTag("ok", "install.state.installed", "check-circle") : new StackTag("off", "install.state.available", "check-circle"))) { State = true },
    ];

    public static IComponent Catalog(CatalogList list, bool canWrite)
    {
        var body = new Sequence();
        if (list.State != "ok") body.Add(new Notice("danger", new T("install.catalog." + list.State)));
        if (!list.CaddyConnected) body.Add(new Notice("info", new T("install.no_caddy")));
        var own = list.Apps.Where(a => a.Foreign != true).ToList();
        var others = list.Apps.Where(a => a.Foreign == true).ToList();
        if (own.Count == 0)
        {
            if (list.State == "ok" && others.Count == 0) body.Add(new EmptyState(Ic.Inbox, "install.none", "install.none.text"));
        }
        if (others.Count > 0) body.Add(Foreign(others, canWrite));
        if (own.Count == 0) return body;
        body.Add(new Table<CatalogApp>(own, Columns(canWrite), "install.none")
        {
            LabelKey = "install.label", Explorer = true, Key = "install-catalog",
            Head = new El(Tag.B, new Say("install.found", ("n", N(own.Count)))),
            Actions = (ref Html h, CatalogApp a) => Go(ref h, a, canWrite, false),
        });
        return body;
    }

    /// <summary>The apps of sources from elsewhere (decision 182): their own group with the warning, each with its source; not installable yet.</summary>
    private static IComponent Foreign(IReadOnlyList<CatalogApp> apps, bool canWrite)
    {
        return new El(Tag.Div,
            new Notice("warn", new T("install.src.warn")),
            new Table<CatalogApp>(apps, ForeignColumns(canWrite), "install.none")
            {
                LabelKey = "install.src.group_label", Explorer = true, Key = "install-foreign",
                Head = new El(Tag.B, new Say("install.src.group", ("n", N(apps.Count)))),
                Actions = (ref Html h, CatalogApp a) => Go(ref h, a, canWrite, true),
            }).Class("stack");
    }

    private static ListRow Step(StepView s, string kind)
    {
        var icon = s.Key switch { "catalog" or "entry" => "list", "oidc" => "key", "database" => "database", "stack" => "file", "check" => "shield", "start" => "bolt", "address" => "globe", "link" => "key", "stop" => "power", "keep" => "lock", "copy" => "copy", _ => "trash" };
        var (badge, tone) = s.State switch { StepState.Done => ("act.state.done", "ok"), StepState.Skipped => ("act.state.skipped", "no"), StepState.Run => ("act.state.run", "wait"), StepState.Failed => ("act.state.failed", "danger"), _ => ("act.state.wait", "no") };
        IComponent sub = s.State == StepState.Failed && s.Detail.Length > 0 ? new T(InstallRules.ErrKey(s.Detail))
            : s.Detail.Length > 0 ? new Text(s.Detail)
            : new T("install.step." + kind + "." + s.Key + (s.State == StepState.Wait ? ".wait" : ".sub"));
        return ListRow.Of(icon, s.State == StepState.Failed ? "d" : "", new T("install.step." + kind + "." + s.Key), sub, null, s.State == StepState.Failed, null, [new Badge(badge, tone)]);
    }

    /// <summary>The body of the page of a job: its steps and bar while it runs (with the question it waits for as a link to its own page), its result and what it left when it is over.</summary>
    public static IComponent Job(InstallView v, bool canWrite)
    {
        var kind = v.Kind is "uninstall" or "take_over" or "connect" ? v.Kind : v.Foreign ? "foreign" : v.Sourced ? "source" : "catalog";
        var body = new Sequence();
        var steps = new Card(null, new RowList(v.Steps.Where(s => v.Done ? s.State != StepState.Wait : true).Select(s => Step(s, kind))));
        if (!v.Done)
        {
            body.Add(new El(Tag.H1, new Say("install.title.running." + v.Kind, ("app", v.App))).Class("page-title"));
            body.Add(new El(Tag.P, new T("install.running_note")).Class("page-sub"));
            if (v.Question is { } q)
                body.Add(new Notice("warn", new T("install.question." + q.Key), new Text(" "), canWrite ? new LinkButton("/installs/" + v.Id + "/answer", "install.answer", ButtonKind.Primary) { IconName = "right" } : new Text("")));
            body.Add(steps);
            body.Add(new Meter(v.Percent, 100) { LabelKey = "act.progress" });
            body.Add(new LinkButton("/", "act.background", ButtonKind.Tonal) { Wide = true });
            return body;
        }
        var ok = v.Succeeded;
        var seconds = N((int)Math.Round(((v.Finished ?? v.Started) - v.Started).TotalSeconds));
        body.Add(new ResultBox(ok ? "check" : "alert", ok, new Say(ok ? "install.title.done." + v.Kind : "install.title.failed." + v.Kind, ("app", v.App)),
            ok ? new Say("install.out." + (v.Kind == "take_over" ? "take_over." : "") + v.Outcome, ("seconds", seconds), ("address", v.Address ?? "")) : new T(InstallRules.ErrKey(v.Outcome))));
        body.Add(steps);
        foreach (var k in v.Kept) body.Add(new Notice("info", new T("install.kept." + k)));
        if (v.Warnings.Count > 0) { body.Add(new QuietLine("info", new Say("install.warnings", ("n", N(v.Warnings.Count))))); body.Add(new El(Tag.P, new Text(string.Join(", ", v.Warnings.Take(10)))).Class("mono").Class("quiet")); }
        if (v.Address is { } host) body.Add(new ValuesBox(new ValueLine(new T("install.address"), new Text(host)), new ValueLine(new T("install.address_state"), new T("install.addr." + Word(v.AddressState)))));
        body.Add(new QuietLine(Ic.Lock, new SayAt("act.audited", "when", v.Started, ("person", v.Person))));
        body.Add(new LinkButton(ok && v.Kind is "install" or "take_over" ? "/stacks/" + v.App : v.Kind == "uninstall" ? "/stacks" : "/install", ok && v.Kind is "install" or "take_over" ? "install.open_stack" : "install.back", ButtonKind.Primary) { Wide = true });
        return body;
    }

    private static string Word(string? state) => state switch { "active" => "active", "cert_pending" => "pending", "asked" => "pending", { } s when s.StartsWith("refused", StringComparison.Ordinal) => "refused", _ => "none" };
}
