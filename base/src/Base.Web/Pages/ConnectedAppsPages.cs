using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The apps connected to this app (CONTRACT-03, for the administrator who holds the permission of the settings): the name each gave, its origin, the rights it holds, when it was connected and whether its key was taken back, with a link to the question
/// that takes a key back. It exists only for an app that offers connect (<c>BaseAppOptions.Connect</c>). Never a key, not even a hash; the page says nothing a person without the permission may see (a 403 before anything is read).
/// </summary>
[Page(ConnectedAppsPage.Address, BasePermissions.Settings)]
internal sealed class ConnectedAppsPage(ListConnectedApps list) : Page
{
    public const string Address = "/settings/connected-apps";

    private IReadOnlyList<ConnectedApp> _apps = [];

    private static readonly Column<ConnectedApp>[] Columns =
    [
        new("connect.col.name", static (ref Html h, ConnectedApp a) => h.Text(a.Name)),
        new("connect.col.origin", static (ref Html h, ConnectedApp a) => h.Text(a.Origin)),
        new("connect.col.scopes", static (ref Html h, ConnectedApp a) => h.Text(string.Join(", ", a.Scopes))) { PhoneHide = true },
        new("connect.col.linked", static (ref Html h, ConnectedApp a) => h.Moment(a.LinkedAt)) { PhoneHide = true },
        new("connect.col.state", static (ref Html h, ConnectedApp a) =>
        {
            if (a.RevokedAt is null) Badge.Write(ref h, "connect.state.live", "ok");
            else Badge.Write(ref h, "connect.state.revoked", "danger");
        }),
        new("connect.col.action", static (ref Html h, ConnectedApp a) =>
        {
            if (a.RevokedAt is not null) return;
            h.Open(Tag.A); h.Set(Attr.Href, $"{Address}/{a.Id}/revoke"); h.T("connect.revoke"); h.Close(Tag.A);
        }),
    ];

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(list, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _apps = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("connect.apps_title").Sub("connect.apps_intro");
        page.Add(new Table<ConnectedApp>(_apps, Columns, "connect.apps_empty") { LabelKey = "connect.apps_title", Empty = new EmptyState(Ic.Globe, "connect.apps_empty") });
    }
}

/// <summary>
/// The question before a key is taken back (DIALOG-01): the app stops at once, and its entry stays in the list as taken back; connecting again revives it. A dangerous step (AUTH-15): the proof is asked for at the post, the pipeline leads to the confirm page and
/// back here, and the call uses it up. An app that is not there (or whose key is gone) is a 404.
/// </summary>
[Page(ConnectedAppsPage.Address + "/{id:guid}/revoke", BasePermissions.Settings, MaxBody = 4096)]
internal sealed class ConnectedAppRevokePage(ListConnectedApps list, RevokeConnectedApp revoke) : Page
{
    private ConnectedApp _app = new(Guid.Empty, "", "", "", [], default, null);

    private static Guid IdOf(PageContext c) => c.RouteGuid("id") ?? Guid.Empty;

    public override async ValueTask Load(PageContext c)
    {
        var all = await c.Run(list, default);
        if (!all.Ok) { c.Fail(all.Error!); return; }
        var id = IdOf(c);
        if (all.Value.FirstOrDefault(a => a.Id == id && a.RevokedAt is null) is not { } found) { c.Fail(Error.NotFound("connect.app_unknown", "This app is not connected (anymore).")); return; }
        _app = found;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var done = await c.Run(revoke, IdOf(c));
        return done.Ok ? PageResult.Redirect(ConnectedAppsPage.Address, "connect.revoked") : done.Error!.Kind == ErrorKind.NotFound ? PageResult.Redirect(ConnectedAppsPage.Address) : PageResult.Again(done.Error);
    }

    public override void Define(PageBody page) =>
        page.Title("connect.revoke_title").AddDialog(new ConfirmDialog("connect.revoke_title",
            [new Muted(new El(Tag.Strong, new Text(_app.Name))), new Muted(new Text(_app.Origin)), new Muted("connect.revoke_text")],
            "connect.revoke", $"{ConnectedAppsPage.Address}/{_app.Id}/revoke", ConnectedAppsPage.Address, problem: Form.Problem) { Confirms = "connect.revoke" });
}
