using Base.Accounts;

namespace Base.Web;

/// <summary>The four doors of the outside sign-in (listed with their proofs in <see cref="RawDoors.All"/>). The names are the ones the providers' own libraries use, so an administrator can enter them at any provider without a table.</summary>
public static class OidcPaths
{
    /// <summary>The form of the sign-in page's button: starts a flow and moves the browser on to the provider.</summary>
    public const string Begin = "/signin-oidc/begin";

    /// <summary>Where the provider sends the browser back (the redirect address entered at the provider).</summary>
    public const string Callback = "/signin-oidc";

    /// <summary>Where the provider sends the browser back after its own sign-out (<c>post_logout_redirect_uri</c>).</summary>
    public const string SignedOut = "/signout-callback-oidc";

    /// <summary>Where the provider's server tells this app that a person signed out there (OpenID Connect Back-Channel Logout).</summary>
    public const string BackChannelLogout = "/signout-backchannel";
}

/// <summary>
/// The outside sign-in as the environment says it (AUTH-19), read once at the start; empty means off. <see cref="Authority"/> is the public issuer (the address the browser and the tokens know), <see cref="InternalUrl"/> where this server reaches the provider
/// (the same address when none is given), the client id and its secret, and <see cref="Name"/> what the button calls the provider. The names <c>OIDC_*</c> win; when the <c>OIDC_*</c> set is empty the same four under <c>MATIDENTITY_*</c> count (the platform this app also runs in sets those). An app that starts with
/// all of them empty has no outside sign-in and shows nothing of it. A set that is only partly there is off and says so in the log; an address that cannot be one stops the start.
/// </summary>
public sealed record OidcConfig(string? Authority, string? InternalUrl, string? ClientId, string? ClientSecret, string? Name)
{
    public static readonly OidcConfig Off = new(null, null, null, null, null);

    /// <summary>The claim the app role is read from: <c>role</c> (a text), <c>roles</c> or <c>groups</c> (a text or a list of texts); <c>OIDC_ROLE_CLAIM</c>, default <c>role</c>.</summary>
    public string RoleClaimName { get; init; } = "role";

    /// <summary>The names <c>OIDC_ROLE_CLAIM</c> may have.</summary>
    public static readonly IReadOnlyList<string> RoleClaimNames = ["role", "roles", "groups"];

    /// <summary>Authority, client id and secret are all there: the sign-in is offered.</summary>
    public bool Active => Authority is not null && ClientId is not null && ClientSecret is not null;

    /// <summary>Where this server asks the provider: the internal address, else the authority.</summary>
    public string Internal => InternalUrl ?? Authority ?? "";

    /// <summary>What the button says: the name the administrator gave, else the host of the authority.</summary>
    public string DisplayName => Name ?? (Authority is not null && Uri.TryCreate(Authority, UriKind.Absolute, out var u) ? u.Host : "");

    /// <summary>Reads the environment (the app's configuration). Never throws for an empty or partly empty set.</summary>
    public static OidcConfig From(IConfiguration cfg, ILogger? log = null)
    {
        static string? Value(IConfiguration c, string key) => c[key] is { } v && v.Trim() is { Length: > 0 } t ? t : null;
        var own = new OidcConfig(Value(cfg, "OIDC_AUTHORITY"), Value(cfg, "OIDC_INTERNAL_URL"), Value(cfg, "OIDC_CLIENT_ID"), Value(cfg, "OIDC_CLIENT_SECRET"), Value(cfg, "OIDC_NAME"));
        var platform = new OidcConfig(Value(cfg, "MATIDENTITY_AUTHORITY"), Value(cfg, "MATIDENTITY_INTERNAL_URL"), Value(cfg, "MATIDENTITY_CLIENT_ID"), Value(cfg, "MATIDENTITY_CLIENT_SECRET"), null);
        // the OIDC_* set counts when it has anything of the four; only when it is entirely empty the platform's set is read
        var chosen = own is { Authority: null, InternalUrl: null, ClientId: null, ClientSecret: null } ? platform with { Name = own.Name } : own;
        if (chosen is { Authority: null, InternalUrl: null, ClientId: null, ClientSecret: null }) return Off;
        if (!chosen.Active)
        {
            log?.LogWarning("The outside sign-in is off: it needs the authority, the client id and the client secret together.");
            return Off;
        }
        var claim = Value(cfg, "OIDC_ROLE_CLAIM") ?? "role";
        if (!RoleClaimNames.Contains(claim)) throw new InvalidOperationException("The outside sign-in: OIDC_ROLE_CLAIM is 'role', 'roles' or 'groups'.");          // a typo must not silently change who gets which role
        return (chosen with { RoleClaimName = claim }).Checked();
    }

    /// <summary>The same with the addresses in their one form (no trailing slash); an address that is not one stops the start (a typo must not look like "off").</summary>
    private OidcConfig Checked()
    {
        var authority = Address("the authority", Authority!, publicAddress: true);
        var inner = InternalUrl is null ? null : Address("the internal address", InternalUrl, publicAddress: false);
        if (ClientId!.Length > 200 || ClientId.Any(char.IsControl) || ClientSecret!.Length > 500 || ClientSecret.Any(char.IsControl)) throw new InvalidOperationException("The outside sign-in: the client id or the secret is not valid.");
        return this with { Authority = authority, InternalUrl = inner == authority ? null : inner, Name = Name is { Length: > 0 and <= 60 } n && !n.Any(char.IsControl) ? n : null };
    }

    private static string Address(string what, string text, bool publicAddress)
    {
        if (text.Length > 300 || !Uri.TryCreate(text, UriKind.Absolute, out var u) || u.UserInfo.Length > 0 || u.Query.Length > 0 || u.Fragment.Length > 0 || u.Host.Length == 0)
            throw new InvalidOperationException($"The outside sign-in: {what} is not an address (an http or https address without user, query or fragment).");
        // the browser goes to the authority and a secret travels to the provider: https, or http for this machine; the internal address may be http inside the own network (the outbound rules judge what it resolves to)
        var fine = u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && (!publicAddress || HubUrl.IsLocal(u.Host)));
        if (!fine) throw new InvalidOperationException($"The outside sign-in: {what} must be https (http only for this machine).");
        return u.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }
}
