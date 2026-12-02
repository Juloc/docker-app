using Base.Data;

namespace Base.Service;

/// <summary>
/// Who asks: the person behind the session, with what the page frame and the guard need. A person has exactly one role (SEC-03). Language, theme and
/// colour are the person's own settings (<c>lang</c>, <c>scheme</c>, <c>accent</c>), with their defaults when none is stored. <see cref="FormToken"/> is the
/// session's token for plain forms (SEC-04); it is a secret of the session and is never written anywhere but into the hidden field of a form.
/// <see cref="Zone"/> is the person's choice of time zone (an IANA name, or <c>device</c>, the default) and <see cref="DeviceZone"/> the zone their device told the server; <see cref="Zones"/> makes the zone of them.
/// <see cref="ConfirmedAt"/> is when the person last proved who they are in this session (AUTH-15), the one fact a service with a step-up asks of the caller.
/// </summary>
public sealed record Caller(
    Guid UserId, string Role, string Name, string Language, string Theme, string? Accent, Guid SessionId, string FormToken, bool ViaHub, DateTimeOffset? ConfirmedAt = null, string Zone = Zones.Device, string? DeviceZone = null)
{
    public const string DefaultLanguage = "system", DefaultTheme = "auto";
}

/// <summary>What <see cref="ICallerReader"/> found: the caller (null: no such session) and, when the session was renewed, the new value of the cookie to send back.</summary>
public readonly record struct CallerRead(Caller? Caller, string? NewToken);

/// <summary>
/// Finds the caller from the session token of the cookie. The one statement also brings what the page frame needs, so it is the first and
/// the only trip for the person; a rare renewal (a new cookie value, a fresh <c>last_seen</c>) is the implementation's own business.
/// </summary>
public interface ICallerReader
{
    ValueTask<CallerRead> ReadAsync(SqlScope sql, string sessionToken, CancellationToken ct);
}

/// <summary>
/// The check inside a write's transaction (AUTH-12): the session still holds and the person still has the role the request started with. It runs
/// before the service's own statements; a person who was blocked, deleted or demoted after the page's read changes nothing.
/// </summary>
public interface ISessionGate
{
    ValueTask<bool> HoldsAsync(SqlTx tx, Caller caller, CancellationToken ct);

    /// <summary>
    /// Uses up the session's proof of "confirm it is you" inside the write's transaction (<see cref="ServiceInfo.SpendsProof"/>): true when there was one and it is cleared now, false when there was none (another call used it first).
    /// </summary>
    ValueTask<bool> SpendProofAsync(SqlTx tx, Caller caller, CancellationToken ct);
}
