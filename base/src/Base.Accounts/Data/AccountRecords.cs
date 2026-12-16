using Base.Core;

namespace Base.Accounts;

// What the account and people logic takes and gives (layer Data). Moved here from the services in 1.0 step 3.

/// <summary>
/// Whether the second factor is the person's choice or the app's rule (<c>BaseAppOptions.SecondFactor</c>, AUTH-06, decision 789). <see cref="Optional"/>: a right password alone signs a person without an authenticator in, every role, administrators too (a passkey is a way in of its own);
/// <see cref="Required"/>: a password alone opens nothing, a code (or a passkey) is always part of the sign-in.
/// </summary>
public enum SecondFactorMode { Optional, Required }

/// <summary>The name of the app as an authenticator app shows it next to the code, and whether a right password alone signs a person without an authenticator in (<c>BaseAppOptions.SecondFactor</c>, AUTH-06).</summary>
public sealed record AccountOptions(string Issuer, TimeSpan? ImportValidFor = null, SecondFactorMode SecondFactor = SecondFactorMode.Optional)
{
    /// <summary>The second factor is the person's choice here (<see cref="SecondFactorMode.Optional"/>).</summary>
    public bool SecondFactorOptional => SecondFactor == SecondFactorMode.Optional;

    /// <summary>So long after its import a person can still move over with the old password (decision 757); then an invitation is needed.</summary>
    public TimeSpan ImportWindow => ImportValidFor ?? TimeSpan.FromDays(30);
}

/// <summary><c>DeviceToken</c>: the token of a device the person asked to remember (AUTH-18); it goes into its own cookie, nowhere else, and is never logged.</summary>
/// <c>AdminNotice</c>: the person holds the admin role and signed in with a password alone, without a passkey or an authenticator (<see cref="AdminHint"/>, decision 789): the first page after the sign-in says so once, as a notice and never a block.
public sealed record SignedIn(string User, string[] Roles, string Token, int RecoveryLeft, string? DeviceToken = null, bool AdminNotice = false);

/// <summary>
/// When an administrator is told that a password alone guards the account (decision 789): the person holds the admin role, has a password and has neither a passkey nor an authenticator. A notice on the account page and once on the first page after a sign-in, never a block.
/// </summary>
public static class AdminHint
{
    public static bool Applies(IEnumerable<string> roles, bool hasPassword, bool hasPasskey, bool hasAuthenticator) =>
        hasPassword && !hasPasskey && !hasAuthenticator && roles.Contains(Roles.Admin, StringComparer.Ordinal);
}

/// <summary>
/// The password was right and the person has an authenticator. Either no session yet and the code is asked for (<c>StepToken</c> goes into the cookie of the step, AUTH-06, decision 417, nowhere else, and is never logged), or the device is remembered
/// (AUTH-18, decision 419) and the session is made at once (<c>Done</c>, no step). An imported person (decision 757) gets <c>Setup</c> instead: the key and the recovery codes of the authenticator, shown once, and a step of the purpose "setup" (its token goes into the cookie as well);
/// still no session.
/// </summary>
public sealed record SignInBegun(string? StepToken, SignedIn? Done = null, SetupStart? Setup = null);

/// <summary>One device the person asked the sign-in to remember (AUTH-18): its handle, its short name, since when and until when. Never the token or its hash.</summary>
public sealed record RememberedDevice(Guid Id, string Label, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

public sealed record SetupStart(string Secret, string Uri, string[] Recovery);

public sealed record TotpStart(string Secret, string Uri);

public sealed record Invitation(string Token, DateTimeOffset ExpiresAt);

public sealed record PersonCreated(PersonRow Person, Invitation Invite);

public sealed record InviteInfo(string User, string? Role);

/// <summary>
/// One role an app knows: a key (what is stored and what the central sign-in sends), a name for people and, on 1.0, the permissions the role holds (SEC-03: a page and a
/// service name a permission, and the app maps its roles to permissions in one table). The role <c>admin</c> holds every permission and names none. The permissions are the
/// app's own business and are never sent out: they stay out of the JSON the 0.x API and <c>/api/about</c> answer with.
/// </summary>
public sealed record AppRole(string Key, Localized Name, [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? Permissions = null);
