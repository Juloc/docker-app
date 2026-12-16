using Base.Core;

namespace Base.Accounts;

/// <summary>
/// The key an app hands to the hub it is install-linked to, made from the app's own code (the AI app gives the hub a key with the scope <c>apps.manage</c>; decision 752). No page, no person: <see cref="MakeAsync"/> makes a granter key, a row of
/// <c>connected_apps</c> for the origin of the hub this app is connected to (the one the install link wrote), through the one write a connect makes (<see cref="ConnectStore.MakeOwnKeyAsync"/>, one transaction, a history line with the origin and the rights,
/// never the key). Only rights the app declares in <see cref="ConnectOptions.Scopes"/>; refused when this app is linked to no hub or holds no address of its own (<c>site.address</c>, which the install link sets). A second call replaces the first key: the old one stops.
/// It has no check of a person's permission: it is for the app's own code only, never to be put behind a page or a tool that a person's input reaches. The key is returned once and is not kept anywhere in clear: the caller gives it to the hub at once.
/// </summary>
public sealed class HubGrantKeys(ConnectStore store, AppConnectionStore connections, PasskeySite site)
{
    /// <summary>The origin of the hub and the key made for it (shown once).</summary>
    public sealed record Made(string HubOrigin, string Key, IReadOnlyList<string> Scopes);

    public async Task<Result<Made>> MakeAsync(IReadOnlyList<string> scopes, CancellationToken ct = default)
    {
        if (await connections.FindHubAsync(ct) is not { } hub) return Error.Conflict("connect.no_hub", "This app is linked to no hub.");
        if (!await connections.HubIsActiveAsync(hub.Origin, ct)) return Error.Conflict("connect.no_hub", "The hub this app is linked to is not switched on.");
        if (site.Where?.Origin is not { } baseUrl) return Error.Conflict("connect.address", "This app has no address of its own set.");
        var key = await store.MakeOwnKeyAsync(hub.Origin, hub.Name, baseUrl, scopes, ct);
        return key.Ok ? new Made(hub.Origin, key.Value, scopes.Distinct(StringComparer.Ordinal).ToArray()) : key.Error!;
    }
}
