using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// Changes the password (AUTH-10): the current one is asked every time, the new one must pass the policy; the other devices are signed out and this one stays. A dialog written as a page (DIALOG-01) with its own form; a wrong
/// current password or a weak new one stands at its field, and a lockout says how long to wait. After a change the person is back on the account with a hint. A person of the hub has no password here and goes back to the account.
/// </summary>
[Page("/account/password", Permissions.Session, MaxBody = 4096)]
internal sealed class PasswordPage(ChangePassword change) : Page
{
    public override ValueTask Load(PageContext c)
    {
        if (c.Caller!.ViaHub) c.Redirect("/account");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(change, new ChangePasswordInput(form.Get("current"), form.Get("next")));
        return result.Ok ? PageResult.Redirect("/account", "account.password_done") : PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        const string id = "password-form";
        page.Title("account.password").AddDialog(new DialogCard("account.password", "/account",
            [
                new ProblemNotice(Form.Problem),
                new Form("/account/password",
                    new FormControl("current", "account.current", Form, ControlKind.Password).Hints("current-password").Reveal().Required().NoEcho().Autofocus(),
                    new FormControl("next", "account.next", Form, ControlKind.Password).Hint("setup.password_hint").Hints("new-password").Reveal().Required().NoEcho(),
                    new Notice("", new T("account.password_note"))) { Id = id },
            ],
            [], [new LinkButton("/account", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("account.password_save") { FormId = id, IconName = Ic.Check }]));
    }
}
