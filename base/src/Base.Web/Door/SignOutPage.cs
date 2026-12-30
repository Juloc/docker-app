using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// Ends the session: only a post (a link must never sign anybody out), only with the session and its form token (SEC-04). The row is deleted on the server, the cookie is cleared and
/// the person is led to the sign-in. A person who came through the hub goes on to the hub's sign-out instead (and one who came through the outside provider to its end-session, AUTH-19), with the ID token of the session as the hint and this app's own address to come back to (AUTH-14, the same logic as 0.x); the hub ends its
/// own session and tells the other apps. It has no page of its own, so a get answers 405.
/// </summary>
// Budget: ending the session, the audit line and a waiting sign-in of the hub are Execute logic on its own connections (4 trips with the caller), PERF-02.
// several accounts (decision 1156): leaving (the hook) and the look for the others on top
[Budget(Calls = 5, Trips = 16)]
[Page("/sign-out", Permissions.Session, PostOnly = true, MaxBody = DoorPage.MaxBody)]
internal sealed class SignOutPage(SignOut signOut, ReadHubSignOut hubSignOut, ReadOidcSignOut oidcSignOut, DropHubJoin dropJoin, HubJoinCookies joinCookies, BaseAppOptions options, LeaveForSignOut leave, ReadKeptAccounts readKept, AppId app) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // the hub's address and the hint are asked first: the hint lives on the session, which the sign-out deletes. Only a person of the hub asks at all
        var away = c.Caller!.ViaHub && await c.Run(hubSignOut, c.Origin) is { Ok: true } found ? found.Value
            : c.Caller.ViaOidc && await c.Run(oidcSignOut, c.Origin) is { Ok: true } outside ? outside.Value : "";          // a person of the outside provider goes on to its end-session (AUTH-19)
        // several accounts (decision 1156): this one answers nothing from here on and the app's hook runs, as for a switch; the others stay
        if (options.SeveralAccounts && await c.Run(leave, DeviceMark.Read(c.Request, app) ?? "") is { Ok: false } stuck) return PageResult.Fail(stuck.Error!);
        var result = await c.Run(signOut, default);
        if (!result.Ok) return PageResult.Fail(result.Error!);
        // whoever uses this browser next must not find a sign-in through the hub that still waits for a press
        if (joinCookies.Read(c.Request) is { } waiting) await c.Run(dropJoin, waiting);
        joinCookies.Clear(c.Request.HttpContext);
        if (away.Length > 0)
        {
            try { return PageResult.SignedOutAway(away); }
            catch (ArgumentException) { /* an address the hub gave that is not one to follow: the plain sign-out */ }
        }
        if (!options.SeveralAccounts) return PageResult.SignedOut("/sign-in");
        AccountCookies.ForgetPerson(c.Request.HttpContext, app);
        var others = await c.Run(readKept, Cookies.ReadKept(app, c.Request));
        return PageResult.SignedOut(others is { Ok: true } && others.Value.Accounts.Count > 0 ? AccountSwitchPage.Path : "/sign-in");          // never a silent switch
    }
}
