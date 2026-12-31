namespace Base.Accounts;

// The rows and records of the accounts (layer Data: no behaviour except what a record says about itself). Moved here from the stores in 1.0 step 3.

public sealed record AuditEntry(long Id, DateTimeOffset At, string UserName, string Event, string? Detail, string? Ip);

/// <summary>Who a request comes from. <see cref="Id"/> is the stable id of the session (the device), <see cref="NewToken"/> a rotated cookie value to send back.</summary>
public sealed record SessionIdentity(Guid UserId, string UserName, string[] Roles, string Hash, string? NewToken, Guid Id, string? HubSid = null)
{
    public bool Has(string role) => Roles.Contains(role, StringComparer.Ordinal);

    /// <summary>The person signed in through the central sign-in (they have no password here).</summary>
    public bool ViaHub => HubSid is not null;
}

public sealed record SessionListItem(Guid Id, bool Current, DateTimeOffset CreatedAt, DateTimeOffset LastSeen, string? UserAgent, string? Ip, bool Framed = false);

public sealed record InviteRow(Guid Id, Guid UserId, DateTimeOffset ExpiresAt, string? CreatedBy = null);

public static class PersonState
{
    public const string Active = "active", Blocked = "blocked", Invited = "invited";

    /// <summary>A stranger began the registration and has not finished it (decision 401): not listed, cannot sign in, gone after an hour.</summary>
    public const string Registering = "registering";

    /// <summary>The registration is finished and an administrator has to approve it (decision 401): listed, cannot sign in.</summary>
    public const string Pending = "pending";
}

/// <param name="NoTotp">The person has set no authenticator up (<c>BaseAppOptions.SecondFactor</c>, decision 769): <c>TotpConfirmed</c> stays true (the person can sign in), the key is a placeholder nobody knows and there are no recovery codes. Such a person is let in by the right password alone when the app says so, and by nothing otherwise.</param>
public sealed record UserRow(Guid Id, string Name, string PasswordHash, string TotpSecret, bool TotpConfirmed, long TotpLastStep, string[] Roles, string State = PersonState.Active, string? HubSub = null, bool Imported = false, DateTimeOffset? ImportedAt = null, bool NoTotp = false, string? OidcSub = null, bool HubLinked = false, bool HubEnded = false)
{
    /// <summary>The person has no password and no authenticator here: they come in through the hub or through the outside provider (AUTH-13, AUTH-19). An account of the app that was joined to the hub (<paramref name="HubLinked"/>) is not such a person.</summary>
    public bool Outside => (HubSub is not null && !HubLinked) || OidcSub is not null;

    /// <summary>The one role of the person (SEC-03), or null.</summary>
    public string? Role => Roles.Length > 0 ? Roles[0] : null;

    /// <summary>The account is active and the hub has not ended the access: <see cref="PersonAccess"/> in C#.</summary>
    public bool AccessHolds => State == PersonState.Active && !HubEnded;

    /// <summary>A person who signs in with password and authenticator: set up, and not blocked.</summary>
    public bool CanSignInLocally => TotpConfirmed && AccessHolds;

    /// <summary>An imported person (decision 757) who has not finished the second factor yet: the first right password leads into its setup. Blocked, they stay out.</summary>
    public bool SetupPending => Imported && !TotpConfirmed && AccessHolds;
}

/// <summary>A row of the list of people (no secret in it). <paramref name="ViaHub"/>: a person of the hub, whose role the hub decides. <paramref name="HubLinked"/>: an account of the app that was joined to the hub and signs in through it too; its role is the app's.</summary>
public sealed record PersonRow(Guid Id, string Name, string? Role, string State, bool ViaHub, DateTimeOffset CreatedAt, DateTimeOffset? LastSeen, bool ViaOidc = false, bool HubLinked = false);

/// <summary>Names of the roles the base itself knows. A role is a plain word in a person's list; an app may add its own (SEC-03).</summary>
public static class Roles
{
    public const string Admin = "admin";
}

/// <summary>What the central sign-in vouched for: who (<c>sub</c>, stable), for which of its sessions (<c>sid</c>), the name and the role in this app.
/// <c>AuthTime</c> is when the person last signed in at the hub (its <c>auth_time</c>), the time their session was made.</summary>
public sealed record HubIdentity(string Sub, string Sid, string? Name, string? Role, string? Hint = null, DateTimeOffset? AuthTime = null,
    IReadOnlyDictionary<string, string>? Look = null);

/// <summary>
/// What an outside OpenID Connect provider vouched for (AUTH-19): who (<c>iss</c> and <c>sub</c>, stable), its session (<c>sid</c>, may be absent), the ID token (kept on the session only, for the end-session), a label, the values of its role claim as the provider wrote them (empty when it sent none),
/// and what it says about the person's rights (<c>entitlements</c>, a list of words, and a map of quotas).
/// </summary>
public sealed record OidcIdentity(string Issuer, string Sub, string? Sid, string? Name, IReadOnlyList<string> RoleClaims, string IdToken, IReadOnlyList<string> Entitlements, IReadOnlyDictionary<string, double> Quotas, DateTimeOffset? AuthTime = null);
