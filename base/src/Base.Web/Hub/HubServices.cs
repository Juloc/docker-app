using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>
/// The name of the hub for the button of the sign-in page and of the confirm page, while a hub is switched on and complete (what 0.x showed as <c>me.hub.name</c>): an empty text when there is none. It needs no session (the sign-in page has
/// none), so it is a public service, and it gives the page nothing but a name the hub chose for itself (never the address, the client id or the secret). The store keeps the name in memory while the hub is on (as it keeps the origin the security
/// headers name), so the sign-in page costs no read for it. Execute: it has no statement of the request to count.
/// </summary>
public sealed class ReadHubOffer(HubSettingsStore settings) : Service<None, string>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override ValueTask<Result<string>> Run(Call<None> c) => ValueTask.FromResult<Result<string>>(settings.ActiveName ?? "");
}

/// <summary>
/// Where a person who came through the hub goes after signing out here: the hub's sign-out with this session's ID token as the hint and this app's own address to come back to (AUTH-14, the same logic as 0.x). An empty text when the person did not
/// come through the hub, or the hub has no sign-out. It must be asked BEFORE the session ends (the hint lives on the session). The input is the address of this server as the client reached it (<c>scheme://host</c>). Execute: it calls another
/// server, which is exempt from the time budget (PERF-01).
/// </summary>
[NoTool("part of the sign-out flow of the hub")]
public sealed class ReadHubSignOut(AccountService accounts, HubSignIn hub) : Service<string, string>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<string>> Run(Call<string> c)
    {
        if (!c.Caller.ViaHub || await accounts.IsFramedSessionAsync(c.Caller.SessionId, c.Ct)) return "";       // a framed session (decision 759) ends here only: the hub's desk around the frame stays
        var who = new SessionIdentity(c.UserId, c.Caller.Name, [c.Caller.Role], "", null, c.Caller.SessionId, "hub");
        var hint = await accounts.HubHintAsync(who, c.Ct);
        return await hub.EndSessionUrlAsync(c.In, hint, c.Ct) ?? "";
    }
}
