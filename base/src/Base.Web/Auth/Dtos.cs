namespace Base.Web.Auth;

/// <summary>ok/db/app/version/base are the first answer of the base and stay; status, contract and time are the contract of the family (CONTRACT-01); checks is the list of what was looked at (the platform's contract, decision 782).</summary>
public sealed record Health(bool Ok, bool Db, string App, string Version, string Base, string Status, int Contract, string Time, HealthCheck[] Checks);

/// <summary>One check of the health answer (decision 782): a fixed name, <c>ok</c>, <c>degraded</c> or <c>down</c>, and a fixed sentence that never names an address, a signal or a value.</summary>
public sealed record HealthCheck(string Name, string Status, string Message);
/// <summary>What an app says about itself without a session (CONTRACT-02): fixed fields, nothing private.</summary>
public sealed record About(int Contract, string Id, string Name, Base.Core.Localized Description, string Version, string Base, string Icon, int AccentHue, string Start, Base.Accounts.AppRole[] Roles, EmbedInfo Embed, Base.Web.Desk.WidgetAbout[]? Widgets = null, ConnectInfo? Connect = null, Base.Core.Localized? Names = null);

/// <summary>Whether a hub may show the app in a window of its own (contract: <c>about.embed.hub</c>).</summary>
public sealed record EmbedInfo(bool Hub)
{
    /// <summary>The app's door takes <c>desk_as</c> (decision 1156): a desk with several accounts may open it.</summary>
    public bool DeskAs { get; init; } = true;
}

/// <summary>How the app wants to be connected to a hub (contract: <c>about.connect</c>): the path of its return address (<c>Back</c>, joined with the app's own origin), the roles it sends as <c>signin_roles</c> and the rights it may ask the hub for. Exactly what the app's own connect page sends and shows, nothing more.</summary>
public sealed record ConnectInfo(string Back, string[] Roles, string[] Scopes);
public sealed record HubOffer(string Name);
