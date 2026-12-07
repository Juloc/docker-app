using System.Text.Json;

namespace Base.Accounts;

/// <summary>Where passkeys count: the RP id (only the host name) and the origin (scheme, host, port).</summary>
public sealed record PasskeyWhere(string RpId, string Origin);

/// <summary>
/// The address of the app that passkeys are bound to (AUTH-17), and the ONE place that knows it. A passkey belongs to the RP id, the host name of the app, so both the RP id and the origin come only from the setting
/// <c>site.address</c> of the installation (set on the installation page; the install link of the hub pre-fills it with the origin it was given), never from the <c>Host</c> header of a request: a request can say anything.
/// Without an address there are no passkeys. The value is kept in memory, told when the setting is saved and read at the start, so asking for it costs no trip.
/// <para>
/// A good address is an origin and nothing else: <c>https</c> (<c>http</c> only for <c>localhost</c>), a host NAME (an IP address cannot be an RP id, browsers refuse it), an optional port, and no path, query, fragment or user
/// (a single closing slash is dropped). The check is the same for the setting and for what is read back, so a stored value that does not pass (an old one, or one written around the rule) is no address.
/// </para>
/// <para>If the address is changed, existing passkeys stop working (the browser does not offer a passkey of one name on another): nothing is deleted, they work again if it is changed back, and the password with the code goes on.</para>
/// </summary>
public sealed class PasskeySite
{
    /// <summary>The key of the setting of the installation.</summary>
    public const string SettingKey = "site.address";

    private volatile PasskeyWhere? _where;

    /// <summary>The place passkeys count, or null: there is no (usable) address and so no passkeys.</summary>
    public PasskeyWhere? Where => _where;

    /// <summary>Whether passkeys work at all in this app.</summary>
    public bool Available => _where is not null;

    /// <summary>Takes the stored JSON value of the setting (null: none). A value that does not pass the check is the same as none.</summary>
    public void Apply(string? json)
    {
        string? text = null;
        if (json is not null)
        {
            try { text = JsonSerializer.Deserialize<string>(json); }
            catch (JsonException) { /* not a string: no address */ }
        }
        _where = Parse(text);
    }

    /// <summary>The origin to store for what a person typed, or null when it is no address. The rule of the setting.</summary>
    public static string? Normalize(string? address) => Parse(address)?.Origin;

    /// <summary>The rule of the setting <c>site.address</c> (OPS-03): a JSON string that passes <see cref="Normalize"/>, stored as the origin it names.</summary>
    public static string? NormalizeSetting(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && Normalize(value.GetString()) is { } origin ? JsonSerializer.Serialize(origin) : null;

    private static PasskeyWhere? Parse(string? address)
    {
        if (address is not { Length: > 0 and <= 200 } || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)) return null;
        // an origin and nothing else: no user, path, query or fragment, and a host NAME (an IP address cannot be an RP id)
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath != "/") return null;
        if (uri.HostNameType != UriHostNameType.Dns || uri.Host.EndsWith('.')) return null;
        var host = uri.IdnHost;       // an internationalised name as the browser sends it (punycode); Uri has made it lower case
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && host == "localhost")) return null;
        return new PasskeyWhere(host, $"{uri.Scheme}://{host}{(uri.IsDefaultPort ? "" : ":" + uri.Port)}");
    }
}
