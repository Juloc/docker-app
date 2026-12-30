using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The question before one device is signed out (AUTH-04): the device is named, the button says what it does. Only the person's own devices exist for this page: another person's id is a 404, the same as an id that does not exist. Ending
/// the device the person is using signs them out (the cookie is cleared and the sign-in follows); ending another leads back to the account with a hint.
/// </summary>
[Page("/account/devices/{id:guid}/end", Permissions.Session, MaxBody = 4096)]
internal sealed class DeviceEndPage(ReadDevices read, EndDevice end, DropHubJoin dropJoin, HubJoinCookies joinCookies) : Page
{
    private SessionListItem? _device;

    public override async ValueTask Load(PageContext c)
    {
        var devices = await c.Run(read, default);
        if (!devices.Ok) { c.Fail(devices.Error!); return; }
        var id = c.RouteGuid("id");
        _device = devices.Value.FirstOrDefault(d => d.Id == id);
        if (_device is null) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(end, id);
        if (!result.Ok) return PageResult.Fail(result.Error!);
        if (id != c.Caller!.SessionId) return PageResult.Redirect("/account", "devices.ended");
        // ending the session of this very request ends it for good: the person signs in again, and a sign-in through the hub that waits in this browser goes too, as at a sign-out
        if (joinCookies.Read(c.Request) is { } waiting) await c.Run(dropJoin, waiting);
        joinCookies.Clear(c.Request.HttpContext);
        return PageResult.SignedOut("/sign-in");
    }

    public override void Define(PageBody page) =>
        page.Title("devices.end_title").AddDialog(new ConfirmDialog("devices.end_title",
            [new Muted(new El(Tag.Strong, new DeviceLabel(_device?.UserAgent))), new Muted("devices.end_text")], "devices.end", $"/account/devices/{_device?.Id}/end", "/account"));
}

/// <summary>The question before every device except this one is signed out; the answer is a hint with how many there were.</summary>
[Page("/account/devices/end-others", Permissions.Session, MaxBody = 4096)]
internal sealed class DevicesEndOthersPage(EndOtherDevices endOthers, EndOtherDevicesAndKeys endWithKeys, ReadHasPassword readHas, TokenScopes scopes) : Page
{
    private bool _toolKeys;

    public override async ValueTask Load(PageContext c)
    {
        if (await c.Run(readHas, default) is { Ok: true } has) _toolKeys = has.Value.HasToolKeys;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = form.Get(EndAllKeys.Name) == "1" ? await c.Run(endWithKeys, default) : await c.Run(endOthers, default);
        return result.Ok ? PageResult.Redirect("/account", "devices.ended_others") : PageResult.Fail(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("devices.end_others").AddDialog(new ConfirmDialog("devices.end_others", [new Muted("devices.end_others_text"), .. scopes.Any ? [new Muted("account.keys_end")] : Array.Empty<IComponent>()], "devices.end_others", "/account/devices/end-others", "/account") { Fields = EndAllKeys.Box(_toolKeys, Form) });
}
