using Base.Ui;
using DockerApp.Machine;

namespace DockerApp.Updates;

/// <summary>
/// Updates and backups (V1 only shows): which images have a newer version in the catalog of this machine, and a word that backups come in version 2. It changes nothing and offers no button that does; updating and backing up are V2 (DESIGN 6, 7).
/// </summary>
[Page("/updates", "docker.read")]
public sealed class UpdatesPage(ReadUpdates read) : Page
{
    private UpdatesView _view = UpdatesView.NotRead;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("upd.title").Sub("upd.sub");
        if (_view.Error is { } error) page.Add(new Notice(_view.Total == 0 ? "danger" : "warn", new T(Display.ErrorKey(error))));
        if (_view.Catalog != CatalogState.Ok)
            page.Add(new Notice(_view.Catalog == CatalogState.Refused ? "warn" : "info", new T(_view.Catalog == CatalogState.Refused ? "machine.catalog_refused" : "machine.catalog_missing")));
        page.Add(KitParts.Hero(new T("upd.stand"), new NumberStrip("upd.numbers", new NumberBox("refresh", _view.Newer.Count, "upd.n.newer"), new NumberBox(Ic.CheckCircle, _view.Total - _view.Newer.Count - _view.Unknown, "upd.n.newest"), new NumberBox(Ic.Alert, _view.Unknown, "upd.n.unknown"))));
        var rows = _view.Newer.Select(Row).ToList();
        if (_view.Newest.Count > 0)
            rows.Add(KitParts.Row(Ic.CheckCircle, "c", new Text(string.Join(", ", _view.Newest)), new T("upd.all_newest"), null, false, null, [new Badge("catalog.newest", "ok")]));
        page.Add(new Card(null, KitParts.Title(new T("upd.newer")),
            rows.Count > 0 ? KitParts.List(rows) : new El(Tag.P, new T(_view.Catalog == CatalogState.Ok ? "upd.none" : "upd.no_catalog")).Class("muted")));
        page.Add(new Card(null, KitParts.Title(new T("upd.backups")), new El(Tag.P, new T("upd.backups_v2")).Class("muted")));
        page.Add(KitParts.Quiet(Ic.Info, new T("upd.v2_note")));
    }

    private static El Row(UpdateRow u)
    {
        IComponent sub = new Say("upd.from_to", ("from", u.From ?? "?"), ("to", u.To ?? "?"));
        if (!u.MayRun && u.MayRunFrom is { } from) sub = new El(Tag.Span, sub, new Text(" · "), new SayAt("upd.from_date", "when", from));
        return KitParts.Row("refresh", u.MayRun ? "" : "f", new Text(u.Container), sub, "/containers/" + u.Container, false, null,
            [new Badge(u.MayRun ? "upd.may_run" : "catalog.newer_tag", u.MayRun ? "ok" : "wait")]);
    }
}
