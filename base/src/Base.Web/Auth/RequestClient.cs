using Base.Accounts;

namespace Base.Web.Auth;

/// <summary>Where a request comes from, for the doors and flows that are no page (the hub's sign-in, the about answer).</summary>
public static class RequestClient
{
    /// <summary>The address of the client as the key for lockouts and rate limits (the forwarded headers already applied by <see cref="ProxyTrust"/>).</summary>
    public static string ClientIp(this HttpContext ctx) => ClientAddress.Key(ctx.Connection.RemoteIpAddress);
}
