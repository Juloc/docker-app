using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The question before one remembered device is forgotten (AUTH-18, decision 419): the next sign-in from it asks for the code again. Only the person's own devices exist for this page: another person's id is a 404, the same as an id that does not exist.
/// </summary>
[Page("/account/remembered/{id:guid}/forget", Permissions.Session, MaxBody = 4096)]
internal sealed class RememberedForgetPage(ReadAccount read, ForgetRememberedDevice forget) : Page
{
    private RememberedDevice? _device;

    public override async ValueTask Load(PageContext c)
    {
        var account = await c.Run(read, 1);
        if (!account.Ok) { c.Fail(account.Error!); return; }
        var id = c.RouteGuid("id");
        _device = account.Value.Remembered.FirstOrDefault(d => d.Id == id);
        if (_device is null) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(forget, c.RouteGuid("id") ?? Guid.Empty);
        return result.Ok ? PageResult.Redirect("/account", "remembered.forgotten") : PageResult.Fail(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("remembered.forget_title").AddDialog(new ConfirmDialog("remembered.forget_title",
            [new Muted(new El(Tag.Strong, new RememberedName(_device?.Label ?? ""))), new Muted("remembered.forget_text")], "remembered.forget", $"/account/remembered/{_device?.Id}/forget", "/account"));
}

/// <summary>The question before every remembered device is forgotten (AUTH-18): each asks for the code again at its next sign-in.</summary>
[Page("/account/remembered/forget-all", Permissions.Session, MaxBody = 4096)]
internal sealed class RememberedForgetAllPage(ForgetRememberedDevices forgetAll) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(forgetAll, default);
        return result.Ok ? PageResult.Redirect("/account", "remembered.forgotten_all") : PageResult.Fail(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("remembered.forget_all").AddDialog(new ConfirmDialog("remembered.forget_all", [new Muted("remembered.forget_all_text")], "remembered.forget_all", "/account/remembered/forget-all", "/account"));
}
