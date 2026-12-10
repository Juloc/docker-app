using Base.Ui;

namespace DockerApp.More;

/// <summary>
/// The places that the phone's bottom bar does not carry. The bar is a fixed set of five on every page (Overview, Stacks, Containers, Updates and this one, see the rule in <c>Assets/app.css</c>), so it never scrolls
/// and never changes from page to page; the rest are reached here. The base has no place that only the phone shows, so this is a stopgap for it (CODE-07): on a wide screen the side list holds every place and this one stays out of it.
/// </summary>
[Page("/more", "docker.read", MaxBody = 4096)]
public sealed class MorePage : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page)
    {
        page.Title("more.title").Sub("more.sub");
        // the settings are one row: its areas are the list the settings page shows (the person button leads to it as well), so they are not repeated here
        (string Path, string Key, string Icon)[] places =
        [
            ("/logs", "nav.logs", "book"), ("/images", "nav.images", "file"), ("/volumes", "nav.volumes", "disk"), ("/networks", "nav.networks", "globe"), ("/schedules", "nav.schedules", "calendar"), ("/history", "nav.history", "clock"), ("/databases", "nav.databases", "database"),
            ("/adopt", "adopt.title", "download"), ("/settings/updates", "settings.title", "sliders"),
        ];
        // the base's compact rows of a list of areas (icon tile, name, arrow), as the phone's list of settings areas
        page.Add(new El(Tag.Nav, [.. places.Select(p => (IComponent)new El(Tag.A,
            new El(Tag.Span, new Icon(p.Icon)).Class("area-mark"), new El(Tag.Span, new El(Tag.B, new T(p.Key))).Class("area-text"), new Icon("right")).Class("area-item").Set(Attr.Href, p.Path))]).Class("area-list"));
    }
}
