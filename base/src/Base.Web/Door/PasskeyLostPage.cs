using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// The way back for a person who has no password and lost the passkey (AUTH-07, AUTH-17): the name and one recovery code of the invitation, in a plain form that works without script. Only a person without a password gets in this way; for everyone else
/// (a password, an unknown name, a wrong code) the words are those of any failed sign-in (AUTH-08), and every try counts toward the lockout (AUTH-05). A right code is spent; the session has the fresh window open and the person lands on the account page,
/// told to add a new passkey or a password. The link to this page stands on <see cref="SignInPage"/> where the app has an address for passkeys.
/// </summary>
// Budget: like the sign-in, the dummy hash, the person, the code, the session, the audit line and the count of the recovery codes are an Execute service whose logic owns its connections, PERF-02.
[Budget(Calls = 3, Trips = 6)]
[Page(Path, PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class PasskeyLostPage(SignInLost lost, DoorBrand brand) : Page
{
    public const string Path = "/sign-in/lost";

    public override ValueTask Load(PageContext c)
    {
        if (c.Caller is not null) c.Redirect("/");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(lost, new LostPasskeyInput(form.Get("user"), form.Get("code")));
        if (!result.Ok) return PageResult.Again(result.Error!);
        return PageResult.SignedIn("/account", result.Value.Token, "account.lost_passkey_notice");
    }

    public override void Define(PageBody page)
    {
        var fields = new List<IComponent>
        {
            new Muted("auth.lost_line"),
            new FormControl("user", "auth.user", Form, maxLength: 100).LabelHidden().Hints("username").Raw().Required().Autofocus(),
            new FormControl("code", "auth.recovery_code", Form, maxLength: 40).LabelHidden("auth.recovery_placeholder").InputClass("code").Hints("one-time-code").Raw().Required().NoEcho(),
            new Button("auth.sign_in", ButtonKind.Primary) { Wide = true },
            new El(Tag.Div, new QuietLink("/sign-in", "auth.start_again") { IconName = Ic.Left }).Class("auth-aside"),
        };
        var card = new AuthCard(brand.Mark, "auth.lost_title", new LocalizedText(brand.Line), Form.Problem, 0, 0, new Form(Path, [.. fields]) { Layout = "auth-form" });
        page.Door().Title("auth.lost_title").Add(card);
    }
}
