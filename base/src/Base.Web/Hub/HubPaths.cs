namespace Base.Web;

/// <summary>The three public doors of the central sign-in (listed in <see cref="RawDoors.All"/>).</summary>
public static class HubPaths
{
    public const string Begin = "/api/auth/hub/begin";
    public const string Callback = "/api/auth/hub/callback";
    public const string SignedOut = "/";       // where the hub sends the person back after its sign-out (the address after sign-out, registered at the hub)
    public const string BackChannelLogout = "/api/auth/hub/backchannel-logout";
    /// <summary>Not public: a signed-in person of the hub asks to confirm it is them with a fresh sign-in there (AUTH-15).</summary>
    public const string Confirm = "/api/auth/hub/confirm";
}
