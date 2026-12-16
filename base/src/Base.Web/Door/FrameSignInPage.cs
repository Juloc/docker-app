using Base.Accounts;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// The frame trades its hand-over code (decision 759, AUTH-02): the form of the sign-in page in a frame of another site's desk posts the code the window sent it. The code works once and for 60 seconds, and only for the person whose session made it; the answer is a NEW session
/// of that person, marked framed (it is in the person's devices and ended like any other), whose cookie is the framed one (<c>SameSite=None</c>, <c>Partitioned</c>), then 303 to the local next path. A wrong, used or old code goes back to the sign-in page, which shows the button again.
/// A post of the own origin only (SEC-04, as every post); there is nothing to get.
/// </summary>
// Budget: the trade and the new session are Execute logic on its own connections (the code, the person, the session, the history line), PERF-02.
[Budget(Calls = 3, Trips = 6)]
[Page("/sign-in/frame", PageAttribute.Public, PostOnly = true, MaxBody = DoorPage.MaxBody)]
internal sealed class FrameSignInPage(RedeemFrameHandover redeem) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var next = RequestChecks.LocalOrNull(form.Get("next"));
        var made = await c.Run(redeem, new FrameCodeInput(form.Get("code")));
        return made.Ok ? PageResult.SignedInFramed(next ?? "/", made.Value) : PageResult.Redirect("/sign-in" + (next is null ? "" : "?next=" + Uri.EscapeDataString(next)));
    }

    public override void Define(PageBody page) { }
}
