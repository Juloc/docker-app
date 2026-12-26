using Base.Accounts;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web;

/// <summary>
/// The app's own link to the AI (decision 1059). A link to the hub alone is none: the hub gives the AI's address and key only with the right <see cref="Name"/>. While it is missing, <see cref="OutsideMissing"/> says so and the administrator allows it
/// at the hub with the same page and the same way back as Google's client (decision 1054).
/// </summary>
public static class AiLink
{
    /// <summary>The right at the hub, and the name the pages of decision 1054 know this link by. No outside provider may have it.</summary>
    public const string Name = OutsideMissing.Ai;

    /// <summary>What is missing: the right at the hub this app is linked to, or the hub itself.</summary>
    internal static OutsideWay Missing(ConnectionRow? row, HubConnection hub, bool mayAllow, string app) =>
        row is not null && AskRules.HoldsHubKey(row, hub, row.Origin)
            ? new OutsideWay(OutsideWayKind.NeedsHubRight, mayAllow, row.Name, row.Origin) { App = app }
            : new OutsideWay(OutsideWayKind.NoHub, mayAllow, GuidePath: ConnectAskPage.Address) { App = app };

    // only its name and its way back are used: no account is ever connected at it
    private static readonly OutsideProvider Way = new(Name, "https://hub.example.com", "https://hub.example.com", "https://hub.example.com", [Name], AiCard.Address);

    /// <summary>The provider a page of decision 1054 is about: one of the app's, or this link. <paramref name="ai"/>: the app has the AI's pages.</summary>
    internal static OutsideProvider? Find(OutsideRegistry registry, string? name, bool ai) => name == Name ? ai ? Way : null : registry.Find(name);
}
