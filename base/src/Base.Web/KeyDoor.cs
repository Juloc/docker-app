using System.Globalization;
using Base.Accounts;
using Base.Data;
using Base.Service;

namespace Base.Web;

/// <summary>
/// The guard of an app's own door for a key of one scope (decision 1088, <see cref="DoorProof.ScopedKey"/>), for example a drive over WebDAV. The app maps the endpoint, lists it in <c>BaseAppOptions.RawDoors</c> and calls <see cref="RunAsync"/>:
/// the request is then one person, by the key, or it is answered here. The session cookie is never read.
/// <para>In this order: a browser (it sends <c>Origin</c> or <c>Sec-Fetch-Site</c>) is 403, so it never asks for a password it would then send by itself; anything but HTTPS is 403, before the key is looked at; no key, a wrong one, one of another scope, ended or of a blocked person is the same 401
/// with <c>WWW-Authenticate</c>; wrong ones are counted per address (429); a right key has <see cref="TokenScope.CallsPerMinute"/> calls a minute (429 with <c>Retry-After</c>);
/// the person must hold the right of the scope (403); a read-only key may only read.</para>
/// </summary>
public static class KeyDoor
{
    private static readonly string[] Reading = ["GET", "HEAD", "OPTIONS", "PROPFIND"];

    public static async Task RunAsync(HttpContext ctx, string scope, Func<RequestScope, Caller, Task> run)
    {
        var sp = ctx.RequestServices;
        if (sp.GetRequiredService<TokenScopes>().Find(scope) is not { } declared) throw new InvalidOperationException($"The door names the token scope '{scope}', which BaseAppOptions.TokenScopes does not declare.");
        Base.Service.SecurityHeaders.Apply(ctx);
        ctx.Response.Headers.CacheControl = "no-store";
        var request = ctx.Request;
        if (request.Headers.ContainsKey("Origin") || request.Headers.ContainsKey("Sec-Fetch-Site") || !request.IsHttps) { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return; }

        var requestScope = sp.GetRequiredService<RequestScope>();
        requestScope.Enter();
        requestScope.SetClient(sp.GetRequiredService<IClientReader>().Read(ctx));
        BearerRead read;
        // the key's "last used" is written on a connection of its own, counted apart from the call (as at the tool door)
        var before = RequestDb.Enter(requestScope.Renewal);
        try { read = await sp.GetRequiredService<TokenCallerReader>().ReadKeyAsync(requestScope.Sql, request.Headers.Authorization.ToString(), scope, requestScope.Client.Address, ctx.RequestAborted); }
        finally { RequestDb.Enter(before); }

        if (read.Outcome == BearerOutcome.Locked)
        {
            ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            ctx.Response.Headers.RetryAfter = Math.Max(1, read.WaitSeconds).ToString(CultureInfo.InvariantCulture);
            return;
        }
        if (read.Caller is not { } caller)
        {
            var realm = new string([.. sp.GetRequiredService<BaseAppOptions>().Name.Where(c => c is >= ' ' and <= '~' and not '"' and not '\\')]);
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.Headers.WWWAuthenticate = $"Basic realm=\"{realm}\", charset=\"UTF-8\"";
            return;
        }
        if (!sp.GetRequiredService<RateLimit>().Allow("key-door", caller.SessionId.ToString("N"), declared.CallsPerMinute, out var retry))
        {
            ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            ctx.Response.Headers.RetryAfter = Math.Max(1, retry).ToString(CultureInfo.InvariantCulture);
            return;
        }
        // the right of the scope, at every call: who loses it is out at once, whatever the app's own code asks
        if (!sp.GetRequiredService<Permissions>().Has(caller.Role, declared.Permission)) { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
        if (caller.ReadOnly && !Reading.Contains(request.Method, StringComparer.OrdinalIgnoreCase)) { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
        requestScope.UseCaller(caller);
        await run(requestScope, caller);
    }
}
