using Base.Service;

namespace Base.Accounts;

/// <summary>
/// The permissions of the base's own services and pages (SEC-03), named once. The role <c>admin</c> holds every permission; an app may give another role one of these in its table of roles. What every signed-in
/// person may do with their own account asks for no permission of this list but <see cref="Permissions.Session"/>.
/// </summary>
public static class BasePermissions
{
    /// <summary>See the people of the app, invite them, change their role, block and delete them (AUTH-12 keeps the last administrator).</summary>
    public const string People = "base.people";

    /// <summary>Change the settings of the installation (the trusted proxies).</summary>
    public const string Settings = "base.settings";
}

/// <summary>The one place that makes the identity the accounts' logic asks for from the caller of a call, so no service writes it differently.</summary>
internal static class CallerIdentity
{
    /// <summary>
    /// The session of the caller as the logic knows it. The logic takes the person's id, name, role and the id of the session; it never needs the hash of the cookie, which a service does not have (a call ends or
    /// changes a session by its id). <c>HubSid</c> only says whether the person came through the hub.
    /// </summary>
    public static SessionIdentity Of<T>(in Call<T> c) =>
        new(c.UserId, c.Caller.Name, [c.Caller.Role], "", null, c.Caller.SessionId, c.Caller.ViaHub ? "hub" : null);
}
