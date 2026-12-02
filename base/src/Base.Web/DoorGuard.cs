using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Http.Features;

namespace Base.Web;

/// <summary>
/// An own door under /api that the app protects itself (SEC-07): for a request under a door neither the <c>X-Base</c> header nor an Origin is asked, the session cookie is never read and no
/// identity is set; the door's body limit is applied (declared and while reading), the check is called and the answer is 401 in the usual error shape (or the door's own, <see cref="ApiDoor.Refuse"/>) when it says no (a check that throws says no).
/// The code is that of the guard of 0.x (<c>ApiGuard.PassDoorAsync</c>), moved. It is the ONE place that checks a door for a request under it: a route the app maps itself and a <c>[ServiceEndpoint]</c> of the area Door are both covered, and a Door service takes the mark <see cref="RequestScope.DoorPassed"/> from here (without this middleware its own handler runs the same check of the same <see cref="ApiDoor"/>, so there is no path without it); a page of 1.0 guards itself in the pipeline, so a request outside every door goes on untouched.
/// </summary>
internal sealed class DoorGuard(RequestDelegate next, BaseAppOptions options)
{
    private readonly ApiDoor[] _doors = [.. options.Doors];

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (_doors.Length == 0 || _doors.FirstOrDefault(d => d.Covers(ctx.Request.Path)) is not { } door) { await next(ctx); return; }
        var request = ctx.Request;
        if (request.ContentLength > door.MaxBodyBytes)
        {
            await DoorRefusal.WriteAsync(ctx, door, new Error(ErrorKind.TooLarge, "too_large", "The request is too large."));
            return;
        }
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = door.MaxBodyBytes;
        request.Body = new LimitedBody(request.Body, door.MaxBodyBytes);
        bool pass;
        try { pass = await door.Check(ctx); }
        catch (Exception e) when (e is not OperationCanceledException and not BadHttpRequestException) { pass = false; }   // a check that fails never lets anybody in
        if (!pass) { await DoorRefusal.WriteAsync(ctx, door, Error.Unauthorized()); return; }
        ctx.RequestServices.GetRequiredService<RequestScope>().MarkDoorPassed();      // the service endpoints of the area Door (ServiceEndpoints) see that this check has passed and do not ask it again
        await next(ctx);
    }
}
