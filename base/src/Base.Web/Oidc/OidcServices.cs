using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>
/// Where a person who came through the outside provider goes after signing out here: the provider's end-session address with this session's ID token as the hint and this app's own address to come back to (AUTH-19). An empty text when the person did not come through the
/// provider, or it has no end-session address. It must be asked BEFORE the session ends (the hint lives on the session). The input is the address of this server as the client reached it (<c>scheme://host</c>). Execute: it calls another server, which is exempt from the time budget (PERF-01).
/// </summary>
[NoTool("part of the sign-out flow of the outside sign-in")]
public sealed class ReadOidcSignOut(SessionStore sessions, OidcSignIn oidc) : Service<string, string>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<string>> Run(Call<string> c)
    {
        if (!c.Caller.ViaOidc) return "";
        var hint = await sessions.OidcHintAsync(c.Caller.SessionId, c.Ct);
        return await oidc.EndSessionUrlAsync(c.In, hint, c.Ct) ?? "";
    }
}
