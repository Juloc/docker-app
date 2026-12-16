using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// The two steps of the hand-over (decision 759): the window the frame opened asks for a code with its session (<see cref="MakeAsync"/>), the frame trades the code once for a NEW session of the same person (<see cref="RedeemAsync"/>), marked as framed, with the hub's
/// session of the window so the hub's back-channel logout ends it too. No token of the hub and nothing of the window's session is copied.
/// </summary>
public sealed class FrameHandovers(FrameHandoverStore store, SessionStore sessions, UserStore users, AuditStore audit, TimeProvider clock)
{
    private static readonly Error Gone = new(ErrorKind.Unauthorized, "frame.gone", "The hand-over ran out or was used. Sign in again in the window.");

    /// <summary>A code for the person of this session. Only the session's own person: the row of the session says who.</summary>
    public async Task<Result<string>> MakeAsync(Guid sessionId, CancellationToken ct = default) =>
        await store.IssueAsync(sessionId, clock.GetUtcNow(), ct) is { } code ? code : Error.Unauthorized();

    /// <summary>The session cookie value of a new framed session for the person the code was made for, or <c>frame.gone</c>: unknown, used, old and blocked all answer alike.</summary>
    public async Task<Result<string>> RedeemAsync(string? code, string ip, string? userAgent, CancellationToken ct = default)
    {
        if (await store.RedeemAsync(code, clock.GetUtcNow(), ct) is not { } who) return Gone;
        var user = await users.FindByIdAsync(who.UserId, ct);
        if (user is null || user.State != PersonState.Active) return Gone;
        var token = await sessions.CreateAsync(user.Id, ip, userAgent, ct, hubSid: who.HubSid, framed: true);
        try { await audit.AddAsync(user.Name, "signin.framed", ip, null, CancellationToken.None); }
        catch (Exception) { /* the history must not be the reason a sign-in fails */ }
        return token;
    }
}
