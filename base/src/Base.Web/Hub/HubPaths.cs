namespace Base.Web;

/// <summary>The three public doors of the central sign-in (listed in <see cref="RawDoors.All"/>) and the hub's door about its Google grant (listed in <see cref="RawDoors.Outside"/>).</summary>
public static class HubPaths
{
    public const string Begin = "/api/auth/hub/begin";
    public const string Callback = "/api/auth/hub/callback";
    public const string SignedOut = "/";       // where the hub sends the person back after its sign-out (the address after sign-out, registered at the hub)
    public const string BackChannelLogout = "/api/auth/hub/backchannel-logout";
    /// <summary>The hub asks about its Google grant or ends it (decision 892); only in an app that names an outside provider.</summary>
    public const string GoogleGrant = "/api/auth/hub/google-grant";
}
