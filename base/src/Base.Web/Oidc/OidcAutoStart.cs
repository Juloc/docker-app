using Base.Service;
using Base.Ui;

namespace Base.Web;

/// <summary>
/// The sign-in page of an app that has an outside provider and no hub link (AUTH-19): the page asks <see cref="TryAsync"/> before it shows anything, and the answer is the provider's authorization address (state, PKCE, nonce and the cookie of the flow as for any flow), so the person is not
/// asked twice. The guard is the one of the silent sign-in through the hub (<see cref="SilentHubStart"/>): only a navigation of a top-level document or a frame of the same site (never a post, a prefetch or a fetch), no sign-out of this browser (<see cref="Cookies.SignedOutName"/>),
/// and no try in the last <see cref="Cookies.SilentMinutes"/> minutes (a cookie of its own), so a provider that sends the person straight back never makes a loop. The caller adds the cases the page knows: <c>?local=1</c> and a failed flow show the page.
/// </summary>
public sealed class OidcAutoStart(OidcSignIn oidc, AppId app)
{
    private string GuardName(bool https) => Cookies.Name(app, "oidcauto", https);

    /// <summary>The address of the provider to send the browser to, or null: the page is shown as it is. Sets the guard cookie only when it answers an address.</summary>
    public async Task<string?> TryAsync(HttpContext ctx, string? next)
    {
        if (!oidc.On) return null;
        var request = ctx.Request;
        if (!RequestChecks.IsSilentCandidate(request)) return null;
        if (request.Cookies.TryGetValue(GuardName(request.IsHttps), out var guard) && guard.Length > 0) return null;
        // a person who signed out here on purpose is not sent to the provider again until they sign in on purpose
        if (request.Cookies.ContainsKey(Cookies.SignedOutName(app, request.IsHttps))) return null;
        var begun = await oidc.BeginAsync(ctx, HubSignIn.SafePath(next));
        if (!begun.Ok || !PageContext.CanSendAway(begun.Value)) return null;
        ctx.Response.Cookies.Append(GuardName(request.IsHttps), "1", Cookies.SilentOptions(request));
        return begun.Value;
    }
}
