using Base.Core;
using Base.Web.Auth;

namespace Base.Web;

/// <summary>A request at one of the hub's order doors that may be looked at (<see cref="Jwt"/>, <see cref="Cfg"/>, <see cref="Meta"/>), or the answer it already has (<see cref="Refused"/>).</summary>
internal readonly record struct HubOrderRequest(IResult? Refused, string? Jwt, HubConfig? Cfg, HubMetadata? Meta);

/// <summary>
/// The front of the hub's order doors (decisions 892 and 1064): a cap per address, never cached, a form with exactly one <c>token</c>, and a hub this app knows. The token itself is checked by <see cref="HubTokens"/> and used once by the door.
/// </summary>
internal static class HubOrderPost
{
    public const int PerWindow = 60;

    /// <param name="bad">The answer to a request without a readable token.</param>
    /// <param name="noHub">The answer while <paramref name="usable"/> says there is no hub.</param>
    public static async Task<HubOrderRequest> ReadAsync(HttpContext ctx, string bucket, RateLimit limit, HubSettingsStore settings, HubDirectory directory, Error bad, Error noHub, Func<HubConfig, bool> usable)
    {
        static HubOrderRequest No(Error error) => new(error.ToHttp(), null, null, null);
        var ct = ctx.RequestAborted;
        ctx.Response.Headers.CacheControl = "no-store";
        if (!limit.Allow(bucket, ctx.ClientIp(), PerWindow, out var wait)) return No(Error.TooMany(wait));
        if (!ctx.Request.HasFormContentType) return No(bad);
        IFormCollection form;
        try { form = await ctx.Request.ReadFormAsync(ct); }
        catch (Exception e) when (e is BadHttpRequestException or InvalidDataException) { return No(bad); }
        if (form["token"].Count != 1 || form["token"][0] is not { Length: > 0 } jwt) return No(bad);
        var cfg = await settings.GetAsync(ct);
        if (!usable(cfg)) return No(noHub);
        var meta = await directory.DiscoverAsync(cfg.Url!, ct);
        if (!meta.Ok) return No(meta.Error!);
        return new(null, jwt, cfg, meta.Value);
    }
}
