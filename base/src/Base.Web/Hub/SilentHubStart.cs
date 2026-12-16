using Base.Service;
using Base.Ui;

namespace Base.Web;

/// <summary>
/// The silent sign-in through the hub (decision 758, the owner: always forward to the hub when the person is already signed in there, also in the installed app). The sign-in page asks <see cref="TryAsync"/> before it shows anything: for a top-level document or a
/// frame of the SAME site, the hub on, no failed flow, no sign-out of this browser (<see cref="Cookies.SignedOutName"/>) and no silent try in the last <see cref="Cookies.SilentMinutes"/> minutes, the answer is the hub's authorization address with <c>prompt=none</c> (state, PKCE, nonce and the cookie of the flow as for any flow), and the guard cookie
/// is set. The hub answers at once: with a code (the person is signed in here and goes on to where they wanted) or with an error that says the person has to be asked (<see cref="HubSignIn.NoSession"/>: the sign-in page, no error text).
/// Never for a post, a prefetch, a frame of another site or a confirmation (AUTH-15: that asks the hub again by its own door).
/// </summary>
public sealed class SilentHubStart(HubSignIn hub, AppId app)
{
    /// <summary>The address of the hub to send the browser to, or null: the page is shown as it is. Sets the guard cookie only when it answers an address.</summary>
    public async Task<string?> TryAsync(HttpContext ctx, string? next)
    {
        var request = ctx.Request;
        if (!RequestChecks.IsSilentCandidate(request)) return null;
        if (request.Cookies.TryGetValue(Cookies.SilentName(app, request.IsHttps), out var guard) && guard.Length > 0) return null;
        // a person who signed out here on purpose is not sent to the hub again until they sign in on purpose (the marker of the sign-out)
        if (request.Cookies.ContainsKey(Cookies.SignedOutName(app, request.IsHttps))) return null;
        var begun = await hub.BeginAsync(ctx, HubSignIn.SafePath(next), silent: true);
        if (!begun.Ok || !PageContext.CanSendAway(begun.Value)) return null;
        ctx.Response.Cookies.Append(Cookies.SilentName(app, request.IsHttps), "1", Cookies.SilentOptions(request));
        return begun.Value;
    }
}
