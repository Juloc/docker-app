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
        (string Path, string Key, string Icon)[] places =
        [
            ("/images", "nav.images", "file"), ("/volumes", "nav.volumes", "disk"), ("/history", "nav.history", "clock"), ("/databases", "nav.databases", "database"),
            ("/adopt", "adopt.title", "download"), ("/settings", "settings.title", "sliders"),
        ];
        page.Add(new Card(null, KitParts.List([.. places.Select(p => KitParts.Row(p.Icon, "", new T(p.Key), null, p.Path, false))])));
    }
}
