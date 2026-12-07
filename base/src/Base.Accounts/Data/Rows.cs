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

public sealed record SessionListItem(Guid Id, bool Current, DateTimeOffset CreatedAt, DateTimeOffset LastSeen, string? UserAgent, string? Ip);

public sealed record InviteRow(Guid Id, Guid UserId, DateTimeOffset ExpiresAt, string? CreatedBy = null);

public static class PersonState
{
    public const string Active = "active", Blocked = "blocked", Invited = "invited";

    /// <summary>A stranger began the registration and has not finished it (decision 401): not listed, cannot sign in, gone after an hour.</summary>
    public const string Registering = "registering";

    /// <summary>The registration is finished and an administrator has to approve it (decision 401): listed, cannot sign in.</summary>
    public const string Pending = "pending";
}

public sealed record UserRow(Guid Id, string Name, string PasswordHash, string TotpSecret, bool TotpConfirmed, long TotpLastStep, string[] Roles, string State = PersonState.Active, string? HubSub = null)
{
    /// <summary>The one role of the person (SEC-03), or null.</summary>
    public string? Role => Roles.Length > 0 ? Roles[0] : null;

    /// <summary>A person who signs in with password and authenticator: set up, and not blocked.</summary>
    public bool CanSignInLocally => TotpConfirmed && State == PersonState.Active;
}

/// <summary>A row of the list of people (no secret in it).</summary>
public sealed record PersonRow(Guid Id, string Name, string? Role, string State, bool ViaHub, DateTimeOffset CreatedAt, DateTimeOffset? LastSeen);

/// <summary>Names of the roles the base itself knows. A role is a plain word in a person's list; an app may add its own (SEC-03).</summary>
public static class Roles
{
    public const string Admin = "admin";
}

/// <summary>What the central sign-in vouched for: who (<c>sub</c>, stable), for which of its sessions (<c>sid</c>), the name and the role in this app.
/// <c>AuthTime</c> is when the person last signed in at the hub (its <c>auth_time</c>), the time of their proof here (AUTH-15).</summary>
public sealed record HubIdentity(string Sub, string Sid, string? Name, string? Role, string? Hint = null, DateTimeOffset? AuthTime = null);

/// <summary>A sign-in at the hub that only confirms the person of a session (AUTH-15): whose session asked. Their new session takes the place of that one.</summary>
public sealed record HubConfirm(Guid UserId, Guid SessionId, string? Purpose);
