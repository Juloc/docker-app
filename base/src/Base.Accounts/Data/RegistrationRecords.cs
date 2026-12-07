using Base.Core;

namespace Base.Accounts;

/// <summary>
/// How a person comes into an app whose accounts are local (decision 401, AUTH-11): 1 an administrator invites (the default), 2 members may invite too, 3 anybody may ask and an administrator approves, 4 anybody may register. Each mode includes the ones before it.
/// </summary>
public enum RegistrationMode { Invite, Members, Approval, Open }

/// <summary>The four words a mode is stored as (the setting <see cref="RegistrationPolicy.SettingKey"/>) and shown as.</summary>
public static class RegistrationWords
{
    public static readonly IReadOnlyList<string> All = ["invite", "members", "approval", "open"];

    public static string Of(RegistrationMode mode) => All[(int)mode];

    public static RegistrationMode? Parse(string? word) => word is null ? null : Array.IndexOf(All.ToArray(), word) is var i and >= 0 ? (RegistrationMode)i : null;
}

/// <summary>
/// An app says it takes people in by itself (<c>BaseAppOptions.Registration</c>, decision 401): without it there is no setting, no <c>/register</c>, no invitation by a member and no approval, and an app with a hub keeps the hub's flow. <see cref="Role"/> is the role of a person
/// who registers or is invited by a member (never the administrator, and a role the app knows); an administrator who invites chooses the role.
/// </summary>
public sealed record RegistrationOptions
{
    public string Role { get; init; } = "member";

    /// <summary>Stops the start when the role is not one the app knows or is the administrator's.</summary>
    public void Check(IReadOnlyList<AppRole> roles)
    {
        if (Role == Roles.Admin) throw new InvalidOperationException("Registration: the role of a person who comes in by themselves is never the administrator.");
        if (!roles.Any(r => r.Key == Role)) throw new InvalidOperationException($"Registration: the role '{Role}' is not a role of the app.");
    }
}

/// <summary>What a finished registration gives: the session token when the person is signed in (mode 4), none when they wait for approval (mode 3).</summary>
public sealed record Registered(string User, string? Token, bool Pending);

/// <summary>What a page asks of the logic first: is a stranger's registration open now (<see cref="Open"/>: modes 3 and 4), may a member invite (<see cref="MembersInvite"/>: modes 2 to 4), and the mode as set.</summary>
public sealed record RegistrationState(bool Open, RegistrationMode Mode, bool MembersInvite);
