using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Push;
using Microsoft.AspNetCore.Hosting;

namespace Base.Web.Pages;

/// <summary>
/// Where push can work at all in this app (decision 403): the app has an address (the setting <c>site.address</c>, the VAPID identity names it), the base makes its service worker (<c>Installable</c>), and the app brings no worker of its own in its
/// <c>wwwroot</c> (a file <c>sw.js</c> there wins over the base's and would have to handle <c>push</c> itself, GUIDE "Phone push"). The card writes the switch only when all three hold.
/// </summary>
internal static class PushAvailability
{
    public static bool Of(PasskeySite site, BaseAppOptions options, IWebHostEnvironment env) =>
        site.Available && options.Installable && !env.WebRootFileProvider.GetFileInfo("sw.js").Exists;
}

/// <summary>
/// The card "Push to the phone" of the account (decision 403, SHELL-05): the person's own devices as a dense list (the label, when it was added and when a message was last delivered), the way to remove each (a page of its own: no script needed) and the
/// switch for THIS device (<see cref="PushSwitch"/>, with script). Only the person's own devices are in the list (the read names the owner); never an endpoint or a key. A card with no device and no way to add one is not drawn at all.
/// </summary>
internal sealed class PushCard(IReadOnlyList<PushDevice> devices, bool available, bool hasAddress) : IComponent
{
    private sealed class Sub(PushDevice d) : IComponent
    {
        public void Write(ref Html h)
        {
            h.T("push.created", ("date", h.StampText(d.CreatedAt)));
            h.Text(" · ");
            if (d.LastOk is { } ok) h.T("push.delivered", ("when", h.StampText(ok))); else h.T("push.never_delivered");
        }
    }

    public static bool Shown(IReadOnlyList<PushDevice> devices, bool available) => available || devices.Count > 0;

    public void Write(ref Html h)
    {
        var body = new List<IComponent>();
        if (devices.Count > 0)
            body.Add(new RowList(devices.Select(d => (IComponent)new ListRow(new Lead(Ic.Phone), new Text(d.Label), new Sub(d),
                new RowKeys(d.Label, MenuItem.Link("push.remove", $"/account/push/{d.Id}/remove", Ic.Trash, danger: true)))) ) { Variant = ListVariant.Dense });
        else body.Add(new Muted("push.none"));

        if (!hasAddress) body.Add(new Muted("push.no_address"));
        else if (available) { body.Add(new PushSwitch()); body.Add(new Muted("push.hint")); }
        new Card("push.title", [.. body]).Write(ref h);
    }
}

/// <summary>
/// The question before a device is removed: it is named, the button says what it does. Only the person's own devices exist for this page: another person's id is a 404, the same as an id that does not exist (DATA-03). It needs no fresh proof
/// (a device that gets no more messages costs the person nothing but the messages), and works without script.
/// </summary>
[Page("/account/push/{id:guid}/remove", Permissions.Session, MaxBody = 4096)]
internal sealed class PushRemovePage(ReadPushDevice read, RemovePushDevice remove) : Page
{
    private PushDevice? _device;

    public override async ValueTask Load(PageContext c)
    {
        var found = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!found.Ok) { c.Fail(found.Error!); return; }
        _device = found.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(remove, c.RouteGuid("id") ?? Guid.Empty);
        return result.Ok ? PageResult.Redirect("/account", "push.removed") : PageResult.Fail(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("push.remove_title").AddDialog(new ConfirmDialog("push.remove_title",
            [new Muted(new El(Tag.Strong, new Text(_device?.Label ?? ""))), new Muted("push.remove_text")], "push.remove", $"/account/push/{_device?.Id}/remove", "/account"));
}
