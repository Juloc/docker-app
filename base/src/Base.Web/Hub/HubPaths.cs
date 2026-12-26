namespace Base.Web;

/// <summary>The four public doors of the central sign-in and the hub's door about the AI switches (listed in <see cref="RawDoors.All"/>) and the hub's door about its Google grant (listed in <see cref="RawDoors.Outside"/>).</summary>
public static class HubPaths
{
    public const string Begin = "/api/auth/hub/begin";
    public const string Callback = "/api/auth/hub/callback";
    /// <summary>Where the callback goes on to when a question comes first (join or new): a page of the app's own, so the cookies that are <c>SameSite=Strict</c> come with it.</summary>
    public const string Continue = "/api/auth/hub/continue";
    public const string SignedOut = "/";       // where the hub sends the person back after its sign-out (the address after sign-out, registered at the hub)
    public const string BackChannelLogout = "/api/auth/hub/backchannel-logout";
    /// <summary>The hub asks about its Google grant or ends it (decision 892); only in an app that names an outside provider.</summary>
    public const string GoogleGrant = "/api/auth/hub/google-grant";
    /// <summary>The hub reads and sets a person's two AI switches (decision 1064); in every app, 404 while it has no hub.</summary>
    public const string AiChoice = "/api/auth/hub/ai-choice";
}
