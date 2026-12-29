using Base.Data;

namespace Base.Service;

/// <summary>
/// Through what a caller came (SEC-07, TOOL-02). <see cref="Browser"/>: the session cookie of a page. <see cref="Token"/>: an access token a person was given (the tool door's own token). <see cref="Hub"/>: the hub's signed statement, through the <c>ai</c> app.
/// <see cref="Rule"/>: a rule of the hub. <see cref="Platform"/>: the platform's own door (decision 782), a system caller with the role admin and no person, made only by the base after the platform's API key was checked. In every other case the caller is exactly one person with that person's role.
/// </summary>
public enum Via { Browser, Token, Hub, Rule, Platform }

/// <summary>
/// Who asks: the person behind the session, with what the page frame and the guard need. A person has exactly one role (SEC-03). Language, theme and
/// colour are the person's own settings (<c>lang</c>, <c>scheme</c>, <c>accent</c>), with their defaults when none is stored. <see cref="FormToken"/> is the
/// session's token for plain forms (SEC-04); it is a secret of the session and is never written anywhere but into the hidden field of a form.
/// <see cref="Zone"/> is the person's choice of time zone (an IANA name, or <c>device</c>, the default) and <see cref="DeviceZone"/> the zone their device told the server; <see cref="Zones"/> makes the zone of them.
/// <see cref="ConfirmedAt"/> is when the person last proved who they are in this session (AUTH-15), the one fact a service with a step-up asks of the caller.
/// <para>
/// <see cref="Via"/>, <see cref="Client"/>, <see cref="Approved"/> and <see cref="ReadOnly"/> say HOW the caller came (1.3, F1 of the system plan). A session caller is always <see cref="Via.Browser"/> with no client, not approved and not read only
/// (the defaults); only the tool door makes another. No service asks "is this an AI": the framework decides from these, the danger of the service and the approval (the tool door, the next slice).
/// For a caller that came with an access token <see cref="SessionId"/> is the id of the TOKEN (the gate checks it in its own table, never in the sessions), <see cref="FormToken"/> is empty (there is no form) and <see cref="ConfirmedAt"/> is always null (a token never confirms who a person is).
/// <see cref="Unread"/> is how many notifications the person has not read (decision 399), counted in the statement that finds the session, so the bell of every page costs no trip; a caller that did not come with a session has 0.
/// <see cref="PressedFor"/> is set by the framework for ONE call only, when the button of a page's form was the confirmation of that step (decision 465, AUTH-15): the purpose it stood for. Never read from a session; only the request scope can set it (internal init).
/// <see cref="ViaHub"/> is something else: the person's session was made by signing in through the hub.
/// </para>
/// </summary>
public sealed record Caller(
    Guid UserId, string Role, string Name, string Language, string Theme, string? Accent, Guid SessionId, string FormToken, bool ViaHub, DateTimeOffset? ConfirmedAt = null, string Zone = Zones.Device, string? DeviceZone = null,
    Via Via = Via.Browser, string? Client = null, bool Approved = false, bool ReadOnly = false, string? Density = null, int Unread = 0)
{
    public const string DefaultLanguage = "system", DefaultTheme = "auto";

    /// <summary>The purpose the button of this call's form confirmed (decision 465); set only by the <see cref="RequestScope"/> (the setter is internal), for one call, never read from a session.</summary>
    public string? PressedFor { get; internal init; }

    /// <summary>The person's setting <c>ai.tools</c> (<c>on</c> or <c>off</c>, null when none is stored) for a caller that came with a token or the hub; the tool door reads it from the statement that found the caller, so the switch costs no trip of its own (decision 557).</summary>
    public string? AiTools { get; init; }

    /// <summary>The person's session was made by signing in through an outside OpenID Connect provider (AUTH-19): no password and no authenticator here, and the sign-out goes on to the provider. Never true for a call that came with a token or a statement.</summary>
    public bool ViaOidc { get; init; }

    /// <summary>For a caller of an app's own door with a scoped key (decision 1088): the scope of the key; the check inside a write asks for the same. Null for every other caller (a tool token's scope is <c>tools</c>).</summary>
    public string? TokenScope { get; init; }

    /// <summary>Only for a person who came through the hub, on a session: what the hub sent and what the person set here, so the appearance page can offer "as at the hub" (decision 1138). Null for everybody else.</summary>
    public HubChoices? Hub { get; init; }

    /// <summary>The person turned single-key shortcuts off (decision 950, the setting <c>page_keys</c>).</summary>
    public bool KeysOff { get; init; }

    /// <summary>What the outside provider said the person has the right to (the claim <c>entitlements</c>, a list of words), as of the last sign-in; empty for everybody else. The base gives it no effect: an app reads it (AUTH-19).</summary>
    public IReadOnlyList<string> Entitlements { get; init; } = [];

    /// <summary>The quotas the outside provider gave the person (a map of names to numbers), as of the last sign-in; empty for everybody else. The base gives it no effect: an app reads it (AUTH-19).</summary>
    public IReadOnlyDictionary<string, double> Quotas { get; init; } = EmptyQuotas;

    private static readonly IReadOnlyDictionary<string, double> EmptyQuotas = new Dictionary<string, double>();

    /// <summary>For a call that came with the hub's statement alone (no key): the address of the hub whose statement it was, so the check inside a write can see that hub is still the one this app is linked to. Null otherwise.</summary>
    public string? HubIssuer { get; init; }
}

/// <summary>The settings a person who came through the hub has two sources for: <see cref="Sent"/> by the hub and <see cref="Own"/> set here (key to the value as plain text), and the hub's name.</summary>
public sealed record HubChoices(string Name, IReadOnlyDictionary<string, string> Sent, IReadOnlyDictionary<string, string> Own);

/// <summary>What <see cref="ICallerReader"/> found: the caller (null: no such session) and, when the session was renewed, the new value of the cookie to send back.</summary>
public readonly record struct CallerRead(Caller? Caller, string? NewToken);

/// <summary>
/// Finds the caller from the session token of the cookie. The one statement also brings what the page frame needs, so it is the first and
/// the only trip for the person; a rare renewal (a new cookie value, a fresh <c>last_seen</c>) is the implementation's own business.
/// </summary>
public interface ICallerReader
{
    /// <param name="renew">True only on a request whose answer surely carries a new session cookie to the browser (a top-level page load, decision 750); every other request leaves the cookie as it is.</param>
    ValueTask<CallerRead> ReadAsync(SqlScope sql, string sessionToken, bool renew, CancellationToken ct);
}

/// <summary>
/// The check inside a write's transaction (AUTH-12): the session still holds and the person still has the role the request started with. It runs
/// before the service's own statements; a person who was blocked, deleted or demoted after the page's read changes nothing.
/// </summary>
public interface ISessionGate
{
    ValueTask<bool> HoldsAsync(SqlTx tx, Caller caller, CancellationToken ct);

    /// <summary>
    /// Writes the history line of a step whose button was its confirmation (<c>stepup.confirmed</c> with <see cref="Caller.PressedFor"/>, decision 465): inside the write's transaction when there is one (it commits or rolls back with the step), else on its own.
    /// </summary>
    ValueTask RecordPressAsync(SqlTx? tx, Caller caller, string? ip, CancellationToken ct);
}
