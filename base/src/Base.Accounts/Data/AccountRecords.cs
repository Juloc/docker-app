using Base.Core;

namespace Base.Accounts;

// What the account and people logic takes and gives (layer Data). Moved here from the services in 1.0 step 3.

/// <summary>The name of the app as an authenticator app shows it next to the code.</summary>
public sealed record AccountOptions(string Issuer);

/// <summary><c>DeviceToken</c>: the token of a device the person asked to remember (AUTH-18); it goes into its own cookie, nowhere else, and is never logged.</summary>
public sealed record SignedIn(string User, string[] Roles, string Token, int RecoveryLeft, string? DeviceToken = null);

/// <summary>
/// The password was right and the person has an authenticator. Either no session yet and the code is asked for (<c>StepToken</c> goes into the cookie of the step, AUTH-06, decision 417, nowhere else, and is never logged), or the device is remembered
/// (AUTH-18, decision 419) and the session is made at once (<c>Done</c>, no step).
/// </summary>
public sealed record SignInBegun(string? StepToken, SignedIn? Done = null);

/// <summary>One device the person asked the sign-in to remember (AUTH-18): its handle, its short name, since when and until when. Never the token or its hash.</summary>
public sealed record RememberedDevice(Guid Id, string Label, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

public sealed record SetupStart(string Secret, string Uri, string[] Recovery);

public sealed record TotpStart(string Secret, string Uri);

/// <summary>How the person of a session confirms it is them (AUTH-15): <c>password</c>, <c>totp</c> (a person of the hub with an authenticator here) or <c>hub</c> (a fresh
/// sign-in at the hub). <c>Fresh</c> is true while a confirmation of the last <see cref="AccountService.StepUpWindow"/> stands, until <c>Until</c>. Since decision 418 the page asks nothing of the person but a press, whatever the way; the way only tells the hub's own door whether it may be used.</summary>
public sealed record StepUpState(string Way, bool Fresh, DateTimeOffset? Until);

/// <summary>The ways of <see cref="StepUpState"/>.</summary>
public static class StepUpWays
{
    public const string Password = "password", Totp = "totp", Hub = "hub";
}

public sealed record Invitation(string Token, DateTimeOffset ExpiresAt);

public sealed record PersonCreated(PersonRow Person, Invitation Invite);

public sealed record InviteInfo(string User, string? Role);

/// <summary>
/// One role an app knows: a key (what is stored and what the central sign-in sends), a name for people and, on 1.0, the permissions the role holds (SEC-03: a page and a
/// service name a permission, and the app maps its roles to permissions in one table). The role <c>admin</c> holds every permission and names none. The permissions are the
/// app's own business and are never sent out: they stay out of the JSON the 0.x API and <c>/api/about</c> answer with.
/// </summary>
public sealed record AppRole(string Key, Localized Name, [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? Permissions = null);
